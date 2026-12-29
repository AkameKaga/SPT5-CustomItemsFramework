using System.Text.Json;
using CustomItems.Server.Services;
using CustomItems.Shared.Models;
using Microsoft.AspNetCore.Http;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers.Http;

namespace CustomItems.Server.Web;

/// <summary>
/// Read-only HTTP endpoint for CustomItems.Client &amp; Project Fika co-op asset synchronization
/// (serves /custom-items/api/manifest, /custom-items/api/asset/*, and /custom-items/api/status).
/// Item editing is handled exclusively by the standalone desktop app (独立物品制作器.exe).
/// </summary>
[Injectable]
public sealed class CustomItemsHttpListener : IHttpListener
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly ISptLogger<CustomItemsHttpListener> _logger;
    private readonly ItemRepository _repo;
    private readonly ManifestService _manifestService;
    private readonly CustomItemRegistrar _registrar;

    public CustomItemsHttpListener(
        ISptLogger<CustomItemsHttpListener> logger,
        ItemRepository repo,
        ManifestService manifestService,
        CustomItemRegistrar registrar)
    {
        _logger = logger;
        _repo = repo;
        _manifestService = manifestService;
        _registrar = registrar;
    }

    public bool CanHandle(HttpContext context)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        return path.StartsWith("/custom-items/api/", StringComparison.OrdinalIgnoreCase);
    }

    public async Task HandleAsync(MongoId sessionId, HttpContext context, CancellationToken cancellationToken = default)
    {
        var req = context.Request;
        var res = context.Response;
        var path = (req.Path.Value ?? string.Empty).TrimEnd('/');
        var method = req.Method.ToUpperInvariant();

        try
        {
            if (method != "GET")
            {
                res.StatusCode = StatusCodes.Status405MethodNotAllowed;
                await WriteJsonAsync(res, new { ok = false, error = "仅支持只读资源同步请求 (GET)" }, cancellationToken);
                return;
            }

            // 1. Client & Fika Manifest
            if (path.Equals("/custom-items/api/manifest", StringComparison.OrdinalIgnoreCase))
            {
                var manifest = _manifestService.BuildManifest();
                await WriteJsonAsync(res, manifest, cancellationToken);
                return;
            }

            // 2. Client & Fika Asset Download (icons / audio / models / textures)
            if (path.StartsWith("/custom-items/api/asset/", StringComparison.OrdinalIgnoreCase))
            {
                var rel = Uri.UnescapeDataString(path["/custom-items/api/asset/".Length..]);
                var full = _repo.ResolveSafeAssetPath(rel);
                if (full == null || !File.Exists(full))
                {
                    res.StatusCode = StatusCodes.Status404NotFound;
                    await WriteJsonAsync(res, new { ok = false, error = "资源文件不存在" }, cancellationToken);
                    return;
                }
                res.ContentType = GuessMimeType(full);
                await res.SendFileAsync(full, cancellationToken);
                return;
            }

            // 3. Lightweight Read-Only Status (for diagnostics)
            if (path.Equals("/custom-items/api/status", StringComparison.OrdinalIgnoreCase))
            {
                var all = _repo.LoadAllItems();
                var manifest = _manifestService.BuildManifest(useActiveSnapshot: true);
                await WriteJsonAsync(res, new
                {
                    ok = true,
                    frameworkVersion = SchemaConstants.FrameworkVersion,
                    totalItems = all.Count,
                    enabledItems = all.Count(i => i.Enabled),
                    activeRegisteredIds = _registrar.ActiveRegisteredIds.ToList(),
                    manifestHash = manifest.ManifestHash,
                    pendingDiskChanges = _manifestService.HasPendingDiskChanges(),
                    warnings = _registrar.StartupWarnings
                }, cancellationToken);
                return;
            }

            res.StatusCode = StatusCodes.Status404NotFound;
            await WriteJsonAsync(res, new { ok = false, error = $"未知路由: {method} {path}" }, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.Error($"[CustomItems] HTTP 资源同步请求处理异常 ({path}): {ex.Message}");
            res.StatusCode = StatusCodes.Status500InternalServerError;
            await WriteJsonAsync(res, new { ok = false, error = ex.Message }, cancellationToken);
        }
    }

    private static async Task WriteJsonAsync(HttpResponse res, object payload, CancellationToken ct)
    {
        res.ContentType = "application/json; charset=utf-8";
        await res.WriteAsync(JsonSerializer.Serialize(payload, JsonOpts), ct);
    }

    private static string GuessMimeType(string filePath) => Path.GetExtension(filePath).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".wav" => "audio/wav",
        ".ogg" => "audio/ogg",
        ".mp3" => "audio/mpeg",
        ".obj" or ".mtl" => "text/plain; charset=utf-8",
        ".json" => "application/json",
        _ => "application/octet-stream"
    };
}
