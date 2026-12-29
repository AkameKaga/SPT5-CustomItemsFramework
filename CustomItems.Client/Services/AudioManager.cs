using System.Collections.Concurrent;
using BepInEx.Logging;
using CustomItems.Shared.Models;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;
using UnityEngine.Networking;

namespace CustomItems.Client.Services;

/// <summary>
/// Manages custom multi-stage item audio (Start / Action / End),
/// WAV PCM decoding + non-blocking OGG loading, cancellation on interrupt/death,
/// volume scaling (0.0 - 2.0 via PlayOneShot), and 3D moving-target spatial playback for Fika.
/// </summary>
public sealed class AudioManager
{
    private readonly AssetSyncManager _sync;
    private readonly ManualLogSource _log;
    private readonly ConcurrentDictionary<string, AudioClip> _clipCache = new(StringComparer.OrdinalIgnoreCase);

    private CustomItemsAudioRunner? _runner;
    private ushort _localSeqCounter;
    private readonly ConcurrentDictionary<long, ushort> _sessionSeqMap = new();

    /// <summary>When true (in active Fika multiplayer raid), non-local audio is driven exclusively by CustomItemAudioPacket to prevent duplicate playback.</summary>
    public bool ExternalRemoteAudioSyncActive { get; set; }

    /// <summary>Raised when the local player triggers a custom item audio stage (legacy signature).</summary>
    public event Action<string, string>? LocalStageTriggered;

    /// <summary>Raised with monotonic sequence ID so Fika remote players isolate back-to-back sessions.</summary>
    public event Action<string, string, ushort>? LocalStageTriggeredWithSeq;

    /// <summary>Raised when the local player cancels/stops a custom item audio session (legacy signature).</summary>
    public event Action<string>? LocalSessionStopped;

    /// <summary>Raised with sequence ID when the local player cancels/stops an audio session.</summary>
    public event Action<string, ushort>? LocalSessionStoppedWithSeq;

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

    public void TriggerStage(long sessionId, string tplId, string stage, Vector3? worldPos, bool isLocalPlayer, Transform? followTarget = null)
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
            _runner.Schedule(sessionId, clipCfg, worldPos, isLocalPlayer, followTarget);
        }

        if (isLocalPlayer)
        {
            var seq = _sessionSeqMap.GetOrAdd(sessionId, _ => unchecked(++_localSeqCounter));
            LocalStageTriggered?.Invoke(tplId, stage);
            LocalStageTriggeredWithSeq?.Invoke(tplId, stage, seq);
        }
    }

    public void StopSession(long sessionId, string? tplId, bool isLocalPlayer, bool preserveEndStage = false)
    {
        _runner?.CancelSession(sessionId, preserveEndStage);
        _sessionSeqMap.TryRemove(sessionId, out var seq);
        if (isLocalPlayer && !preserveEndStage && !string.IsNullOrWhiteSpace(tplId))
        {
            LocalSessionStopped?.Invoke(tplId);
            LocalSessionStoppedWithSeq?.Invoke(tplId, seq);
        }
    }

    public void ClearCache()
    {
        foreach (var clip in _clipCache.Values)
            try { if (clip != null) UnityEngine.Object.Destroy(clip); } catch { }
        _clipCache.Clear();
    }

    public bool TryGetCachedClip(string audioRelPath, out AudioClip? clip)
    {
        if (_clipCache.TryGetValue(audioRelPath, out var existing) && existing != null)
        {
            clip = existing;
            return true;
        }
        clip = null;
        return false;
    }

    public AudioClip StoreLoadedClip(string audioRelPath, AudioClip clip)
    {
        if (_clipCache.TryGetValue(audioRelPath, out var existing) && existing != null)
        {
            if (existing != clip)
                try { UnityEngine.Object.Destroy(clip); } catch { }
            return existing;
        }
        clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
        _clipCache[audioRelPath] = clip;
        return clip;
    }

    public AudioClip? GetOrLoadClip(string audioRelPath, out bool pendingAsyncOgg)
    {
        pendingAsyncOgg = false;
        if (string.IsNullOrWhiteSpace(audioRelPath)) return null;

        if (_clipCache.TryGetValue(audioRelPath, out var cached) && cached != null)
            return cached;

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
            {
                var decoded = DecodeWavToAudioClip(fullPath);
                if (decoded != null)
                    _clipCache[audioRelPath] = decoded;
                return decoded;
            }

            if (ext == ".ogg")
            {
                pendingAsyncOgg = true;
                return null;
            }

            _log.LogWarning($"[CustomItems] 不支持的音频格式 '{ext}'，请使用 .wav 或 .ogg: {audioRelPath}");
            return null;
        }
        catch (Exception ex)
        {
            _log.LogError($"[CustomItems] 加载音频失败 ({audioRelPath}): {ex.Message}");
            return null;
        }
    }

    public string? ResolveAudioFullPath(string audioRelPath) =>
        _sync.GetCachedAssetPath($"audio/{audioRelPath.TrimStart('/')}");

    /// <summary>Pure C# PCM WAV (16/24/32-bit + 32-bit float) decoder for 100% reliable IL2CPP Unity 6 playback.</summary>
    private AudioClip? DecodeWavToAudioClip(string fullPath)
    {
        using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var br = new BinaryReader(fs);

        var riff = new string(br.ReadChars(4));
        if (riff != "RIFF") return null;
        br.ReadInt32();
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
            if (chunkSize < 0) break;

            if (chunkId == "fmt ")
            {
                audioFormat = br.ReadInt16();
                channels = br.ReadInt16();
                sampleRate = br.ReadInt32();
                br.ReadInt32();
                br.ReadInt16();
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

        if (dataBytes == null || channels <= 0 || sampleRate <= 0 || bitsPerSample <= 0) return null;

        int bytesPerSample = bitsPerSample / 8;
        if (bytesPerSample <= 0) return null;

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
        if (framesPerChannel <= 0) return null;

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
        public long SessionId;
        public AudioStageClip ClipConfig = null!;
        public Vector3? WorldPos;
        public Transform? FollowTarget;
        public bool IsLocal;
        public float TriggerAt;
    }

    private sealed class PendingOggLoad
    {
        public PendingPlay Play = null!;
        public UnityWebRequest Request = null!;
        public UnityWebRequestAsyncOperation Op = null!;
        public float Deadline;
    }

    private sealed class ActiveSource
    {
        public long SessionId;
        public string Stage = string.Empty;
        public GameObject Host = null!;
        public AudioSource Source = null!;
        public Transform? FollowTarget;
        public float ExpireAt;
    }

    private AudioManager? _manager;
    private ManualLogSource? _log;
    private readonly List<PendingPlay> _pending = new();
    private readonly List<PendingOggLoad> _oggLoads = new();
    private readonly List<ActiveSource> _active = new();

    public CustomItemsAudioRunner(IntPtr pointer) : base(pointer) { }

    public void Init(AudioManager manager, ManualLogSource log)
    {
        _manager = manager;
        _log = log;
    }

    public void Schedule(long sessionId, AudioStageClip cfg, Vector3? worldPos, bool isLocal, Transform? followTarget = null)
    {
        _pending.Add(new PendingPlay
        {
            SessionId = sessionId,
            ClipConfig = cfg,
            WorldPos = worldPos,
            FollowTarget = followTarget,
            IsLocal = isLocal,
            TriggerAt = Time.unscaledTime + Math.Max(0f, cfg.DelaySeconds)
        });
    }

    public void CancelSession(long sessionId, bool preserveEndStage = false)
    {
        _pending.RemoveAll(p =>
            p.SessionId == sessionId &&
            (!preserveEndStage || !string.Equals(p.ClipConfig.Stage, "End", StringComparison.OrdinalIgnoreCase)));

        for (int i = _oggLoads.Count - 1; i >= 0; i--)
        {
            var ol = _oggLoads[i];
            if (ol.Play.SessionId == sessionId &&
                (!preserveEndStage || !string.Equals(ol.Play.ClipConfig.Stage, "End", StringComparison.OrdinalIgnoreCase)))
            {
                try { ol.Request.Dispose(); } catch { }
                _oggLoads.RemoveAt(i);
            }
        }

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

        // 1. Trigger due scheduled clips
        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            if (now >= _pending[i].TriggerAt)
            {
                var item = _pending[i];
                _pending.RemoveAt(i);
                PlayOrStartOggLoad(item);
            }
        }

        // 2. Poll non-blocking OGG UnityWebRequest completions (zero Thread.Sleep, SPT 5.0.0 & 5.0.1 safe)
        for (int i = _oggLoads.Count - 1; i >= 0; i--)
        {
            var ol = _oggLoads[i];
            if (!ol.Op.isDone && now < ol.Deadline) continue;

            _oggLoads.RemoveAt(i);
            try
            {
                if (ol.Op.isDone && ol.Request.result == UnityWebRequest.Result.Success)
                {
                    var clip = DownloadHandlerAudioClip.GetContent(ol.Request);
                    if (clip != null)
                    {
                        var finalClip = _manager != null ? _manager.StoreLoadedClip(ol.Play.ClipConfig.AudioPath, clip) : clip;
                        PlayClipNow(ol.Play, finalClip);
                    }
                }
                else
                {
                    _log?.LogError($"[CustomItems] OGG 异步加载失败 ({ol.Play.ClipConfig.AudioPath}): {ol.Request.error ?? "timeout"}");
                }
            }
            catch (Exception ex)
            {
                _log?.LogError($"[CustomItems] OGG 回调异常: {ex.Message}");
            }
            finally
            {
                try { ol.Request.Dispose(); } catch { }
            }
        }

        // 3. Track moving remote players & clean up finished AudioSources
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            var a = _active[i];
            if (a.Source == null || !a.Source.isPlaying || now >= a.ExpireAt)
            {
                CleanupActive(a);
                _active.RemoveAt(i);
                continue;
            }

            if (a.FollowTarget != null && a.Host != null)
            {
                try { a.Host.transform.position = a.FollowTarget.position; } catch { }
            }
        }
    }

    private void PlayOrStartOggLoad(PendingPlay item)
    {
        if (_manager == null) return;
        var clip = _manager.GetOrLoadClip(item.ClipConfig.AudioPath, out bool pendingOgg);
        if (clip != null)
        {
            PlayClipNow(item, clip);
            return;
        }

        if (!pendingOgg) return;

        var fullPath = _manager.ResolveAudioFullPath(item.ClipConfig.AudioPath);
        if (fullPath == null || !File.Exists(fullPath)) return;

        try
        {
            var uri = new Uri(fullPath).AbsoluteUri;
            var req = UnityWebRequestMultimedia.GetAudioClip(uri, AudioType.OGGVORBIS);
            var op = req.SendWebRequest();
            _oggLoads.Add(new PendingOggLoad
            {
                Play = item,
                Request = req,
                Op = op,
                Deadline = Time.unscaledTime + 6f
            });
        }
        catch (Exception ex)
        {
            _log?.LogError($"[CustomItems] 启动 OGG 异步加载失败 ({item.ClipConfig.AudioPath}): {ex.Message}");
        }
    }

    private void PlayClipNow(PendingPlay item, AudioClip clip)
    {
        try
        {
            var host = new GameObject($"CIF_Audio_{item.SessionId}");
            if (item.FollowTarget != null)
                host.transform.position = item.FollowTarget.position;
            else if (item.WorldPos.HasValue)
                host.transform.position = item.WorldPos.Value;

            var src = host.AddComponent<AudioSource>();
            src.volume = 1f;
            src.spatialBlend = item.IsLocal ? 0f : 1f;
            src.minDistance = 1.5f;
            src.maxDistance = Math.Max(3f, item.ClipConfig.MaxDistance);
            src.rolloffMode = AudioRolloffMode.Linear;

            // PlayOneShot natively supports volumeScale in [0.0, 2.0] and stops cleanly on src.Stop()
            float vol = Mathf.Clamp(item.ClipConfig.Volume, 0f, 2f);
            src.PlayOneShot(clip, vol);

            _log?.LogInfo($"[CustomItems] 播放自定义音效: {item.ClipConfig.AudioPath} (Stage={item.ClipConfig.Stage}, 时长={clip.length:F2}s, Vol={vol:F2}, Local={item.IsLocal})");

            _active.Add(new ActiveSource
            {
                SessionId = item.SessionId,
                Stage = item.ClipConfig.Stage ?? string.Empty,
                Host = host,
                Source = src,
                FollowTarget = item.FollowTarget,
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
