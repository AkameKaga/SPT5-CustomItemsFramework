using System.Collections.Concurrent;
using BepInEx.Logging;
using CustomItems.Shared.Models;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;
using UnityEngine.Networking;

namespace CustomItems.Client.Services;

/// <summary>
/// Manages custom multi-stage item audio (Start / Action / End),
/// WAV PCM decoding + OGG loading, cancellation on interrupt/death,
/// and 3D spatial playback for remote Fika players.
/// </summary>
public sealed class AudioManager
{
    private readonly AssetSyncManager _sync;
    private readonly ManualLogSource _log;
    private readonly ConcurrentDictionary<string, AudioClip?> _clipCache = new(StringComparer.OrdinalIgnoreCase);

    private CustomItemsAudioRunner? _runner;

    /// <summary>Raised when the local player triggers a custom item audio stage (consumed by CustomItems.Fika).</summary>
    public event Action<string, string>? LocalStageTriggered;

    /// <summary>Raised when the local player cancels/stops a custom item audio session (consumed by CustomItems.Fika).</summary>
    public event Action<string>? LocalSessionStopped;

    public AudioManager(AssetSyncManager sync, ManualLogSource log)
    {
        _sync = sync;
        _log = log;
    }

    public void EnsureRunner()
    {
        if (_runner != null) return;
        try
        {
            if (!ClassInjector.IsTypeRegisteredInIl2Cpp<CustomItemsAudioRunner>())
                ClassInjector.RegisterTypeInIl2Cpp<CustomItemsAudioRunner>();

            var go = new GameObject("CustomItemsFramework_AudioRunner");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _runner = go.AddComponent<CustomItemsAudioRunner>();
            _runner.Init(this, _log);
        }
        catch (Exception ex)
        {
            _log.LogError($"[CustomItems] 初始化 AudioRunner 失败: {ex.Message}");
        }
    }

    public bool ShouldMuteVanilla(string tplId)
    {
        if (!_sync.TryGetItem(tplId, out var entry)) return false;
        if (string.Equals(entry.Audio.Mode, "Silent", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(entry.Audio.Mode, "Custom", StringComparison.OrdinalIgnoreCase) && entry.Audio.MuteVanillaUseSound) return true;
        return false;
    }

    public void TriggerStage(int sessionId, string tplId, string stage, Vector3? worldPos, bool isLocalPlayer)
    {
        if (!_sync.TryGetItem(tplId, out var entry)) return;
        if (!string.Equals(entry.Audio.Mode, "Custom", StringComparison.OrdinalIgnoreCase)) return;

        EnsureRunner();
        if (_runner == null) return;

        var matching = entry.Audio.Clips
            .Where(c => string.Equals(c.Stage, stage, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(c.AudioPath))
            .ToList();

        if (matching.Count == 0) return;

        foreach (var clipCfg in matching)
        {
            _runner.Schedule(sessionId, clipCfg, worldPos, isLocalPlayer);
        }

        if (isLocalPlayer)
        {
            LocalStageTriggered?.Invoke(tplId, stage);
        }
    }

    public void StopSession(int sessionId, string? tplId, bool isLocalPlayer, bool preserveEndStage = false)
    {
        _runner?.CancelSession(sessionId, preserveEndStage);
        if (isLocalPlayer && !preserveEndStage && !string.IsNullOrWhiteSpace(tplId))
        {
            LocalSessionStopped?.Invoke(tplId);
        }
    }

    public AudioClip? GetOrLoadClip(string audioRelPath)
    {
        if (string.IsNullOrWhiteSpace(audioRelPath)) return null;
        return _clipCache.GetOrAdd(audioRelPath, LoadClipSync);
    }

    private AudioClip? LoadClipSync(string audioRelPath)
    {
        try
        {
            var fullPath = _sync.GetCachedAssetPath($"audio/{audioRelPath.TrimStart('/')}");
            if (fullPath == null || !File.Exists(fullPath))
            {
                _log.LogWarning($"[CustomItems] 找不到缓存音频文件: {audioRelPath}");
                return null;
            }

            var ext = Path.GetExtension(fullPath).ToLowerInvariant();
            if (ext == ".wav")
                return DecodeWavToAudioClip(fullPath);

            if (ext == ".ogg")
                return LoadOggSync(fullPath);

            _log.LogWarning($"[CustomItems] 不支持的音频格式 '{ext}'，请使用 .wav 或 .ogg: {audioRelPath}");
            return null;
        }
        catch (Exception ex)
        {
            _log.LogError($"[CustomItems] 加载音频失败 ({audioRelPath}): {ex.Message}");
            return null;
        }
    }

    private AudioClip? LoadOggSync(string fullPath)
    {
        var uri = new Uri(fullPath).AbsoluteUri;
        using var req = UnityWebRequestMultimedia.GetAudioClip(uri, AudioType.OGGVORBIS);
        var op = req.SendWebRequest();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!op.isDone && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(5);
        }
        if (req.result != UnityWebRequest.Result.Success)
        {
            _log.LogError($"[CustomItems] OGG 加载失败 ({fullPath}): {req.error}");
            return null;
        }
        var clip = DownloadHandlerAudioClip.GetContent(req);
        if (clip != null) clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return clip;
    }

    /// <summary>Pure C# PCM WAV (16/24/32-bit + 32-bit float) decoder for 100% reliable IL2CPP Unity 6 playback.</summary>
    private AudioClip? DecodeWavToAudioClip(string fullPath)
    {
        using var fs = File.OpenRead(fullPath);
        using var br = new BinaryReader(fs);

        var riff = new string(br.ReadChars(4));
        if (riff != "RIFF") return null;
        br.ReadInt32(); // file size
        var wave = new string(br.ReadChars(4));
        if (wave != "WAVE") return null;

        short audioFormat = 1;
        short channels = 1;
        int sampleRate = 44100;
        short bitsPerSample = 16;
        byte[]? dataBytes = null;

        while (fs.Position < fs.Length - 8)
        {
            var chunkId = new string(br.ReadChars(4));
            int chunkSize = br.ReadInt32();
            if (chunkId == "fmt ")
            {
                audioFormat = br.ReadInt16();
                channels = br.ReadInt16();
                sampleRate = br.ReadInt32();
                br.ReadInt32(); // byteRate
                br.ReadInt16(); // blockAlign
                bitsPerSample = br.ReadInt16();
                if (chunkSize > 16) fs.Seek((chunkSize - 16) + (chunkSize & 1), SeekOrigin.Current);
            }
            else if (chunkId == "data")
            {
                dataBytes = br.ReadBytes(chunkSize);
                break;
            }
            else
            {
                fs.Seek(chunkSize + (chunkSize & 1), SeekOrigin.Current);
            }
        }

        if (dataBytes == null || channels <= 0 || sampleRate <= 0) return null;

        int bytesPerSample = bitsPerSample / 8;
        int totalSamples = dataBytes.Length / bytesPerSample;
        var floatData = new float[totalSamples];

        if (audioFormat == 3 && bitsPerSample == 32)
        {
            Buffer.BlockCopy(dataBytes, 0, floatData, 0, totalSamples * 4);
        }
        else if (bitsPerSample == 16)
        {
            for (int i = 0; i < totalSamples; i++)
                floatData[i] = BitConverter.ToInt16(dataBytes, i * 2) / 32768f;
        }
        else if (bitsPerSample == 24)
        {
            for (int i = 0; i < totalSamples; i++)
            {
                int o = i * 3;
                int v = dataBytes[o] | (dataBytes[o + 1] << 8) | (dataBytes[o + 2] << 16);
                if ((v & 0x800000) != 0) v |= unchecked((int)0xFF000000);
                floatData[i] = v / 8388608f;
            }
        }
        else if (bitsPerSample == 32)
        {
            for (int i = 0; i < totalSamples; i++)
                floatData[i] = BitConverter.ToInt32(dataBytes, i * 4) / 2147483648f;
        }
        else
        {
            _log.LogWarning($"[CustomItems] 不支持的 WAV 位深 ({bitsPerSample}-bit): {fullPath}");
            return null;
        }

        int framesPerChannel = totalSamples / channels;
        var clip = AudioClip.Create(Path.GetFileNameWithoutExtension(fullPath), framesPerChannel, channels, sampleRate, false);
        clip.SetData(floatData, 0);
        clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return clip;
    }
}

public sealed class CustomItemsAudioRunner : MonoBehaviour
{
    private sealed class PendingPlay
    {
        public int SessionId;
        public AudioStageClip ClipConfig = null!;
        public Vector3? WorldPos;
        public bool IsLocal;
        public float TriggerAt;
    }

    private sealed class ActiveSource
    {
        public int SessionId;
        public string Stage = string.Empty;
        public GameObject Host = null!;
        public AudioSource Source = null!;
        public float ExpireAt;
    }

    private AudioManager? _manager;
    private ManualLogSource? _log;
    private readonly List<PendingPlay> _pending = new();
    private readonly List<ActiveSource> _active = new();

    public CustomItemsAudioRunner(IntPtr pointer) : base(pointer) { }

    public void Init(AudioManager manager, ManualLogSource log)
    {
        _manager = manager;
        _log = log;
    }

    public void Schedule(int sessionId, AudioStageClip cfg, Vector3? worldPos, bool isLocal)
    {
        _pending.Add(new PendingPlay
        {
            SessionId = sessionId,
            ClipConfig = cfg,
            WorldPos = worldPos,
            IsLocal = isLocal,
            TriggerAt = Time.unscaledTime + Math.Max(0f, cfg.DelaySeconds)
        });
    }

    public void CancelSession(int sessionId, bool preserveEndStage = false)
    {
        _pending.RemoveAll(p =>
            p.SessionId == sessionId &&
            (!preserveEndStage || !string.Equals(p.ClipConfig.Stage, "End", StringComparison.OrdinalIgnoreCase)));
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            if (_active[i].SessionId == sessionId)
            {
                if (preserveEndStage && string.Equals(_active[i].Stage, "End", StringComparison.OrdinalIgnoreCase))
                    continue;
                CleanupActive(_active[i]);
                _active.RemoveAt(i);
            }
        }
    }

    private void Update()
    {
        float now = Time.unscaledTime;

        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            if (now >= _pending[i].TriggerAt)
            {
                var item = _pending[i];
                _pending.RemoveAt(i);
                PlayNow(item);
            }
        }

        for (int i = _active.Count - 1; i >= 0; i--)
        {
            var a = _active[i];
            if (a.Source == null || !a.Source.isPlaying || now >= a.ExpireAt)
            {
                CleanupActive(a);
                _active.RemoveAt(i);
            }
        }
    }

    private void PlayNow(PendingPlay item)
    {
        if (_manager == null) return;
        var clip = _manager.GetOrLoadClip(item.ClipConfig.AudioPath);
        if (clip == null) return;

        try
        {
            var host = new GameObject($"CIF_Audio_{item.SessionId}");
            if (item.WorldPos.HasValue)
                host.transform.position = item.WorldPos.Value;

            var src = host.AddComponent<AudioSource>();
            src.clip = clip;
            src.volume = Mathf.Clamp01(item.ClipConfig.Volume);
            src.spatialBlend = item.IsLocal ? 0f : 1f;
            src.minDistance = 1.5f;
            src.maxDistance = Math.Max(3f, item.ClipConfig.MaxDistance);
            src.rolloffMode = AudioRolloffMode.Linear;
            src.Play();
            _log?.LogInfo($"[CustomItems] 播放自定义音效: {item.ClipConfig.AudioPath} (Stage={item.ClipConfig.Stage}, 时长={clip.length:F2}s, Local={item.IsLocal})");

            _active.Add(new ActiveSource
            {
                SessionId = item.SessionId,
                Stage = item.ClipConfig.Stage ?? string.Empty,
                Host = host,
                Source = src,
                ExpireAt = Time.unscaledTime + clip.length + 0.25f
            });
        }
        catch (Exception ex)
        {
            _log?.LogError($"[CustomItems] 播放音频异常: {ex.Message}");
        }
    }

    private static void CleanupActive(ActiveSource a)
    {
        try
        {
            if (a.Source != null) a.Source.Stop();
            if (a.Host != null) UnityEngine.Object.Destroy(a.Host);
        }
        catch { }
    }
}
