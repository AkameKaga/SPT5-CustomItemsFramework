using System.Net;
using System.Text.Json;
using CustomItems.Server.Services;
using CustomItems.Shared.Models;
using CustomItems.Shared.Validation;
using Microsoft.AspNetCore.Http;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers.Http;

namespace CustomItems.Server.Web;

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
    private readonly VanillaCatalogService _catalog;
    private readonly CustomItemRegistrar _registrar;

    public CustomItemsHttpListener(
        ISptLogger<CustomItemsHttpListener> logger,
        ItemRepository repo,
        ManifestService manifestService,
        VanillaCatalogService catalog,
        CustomItemRegistrar registrar)
    {
        _logger = logger;
        _repo = repo;
        _manifestService = manifestService;
        _catalog = catalog;
        _registrar = registrar;
    }

    public bool CanHandle(HttpContext context)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        return path.StartsWith("/custom-items", StringComparison.OrdinalIgnoreCase);
    }

    public async Task HandleAsync(MongoId sessionId, HttpContext context, CancellationToken cancellationToken = default)
    {
        var req = context.Request;
        var res = context.Response;
        var path = (req.Path.Value ?? string.Empty).TrimEnd('/');
        var method = req.Method.ToUpperInvariant();

        try
        {
            // 1. Web UI root
            if ((path.Equals("/custom-items", StringComparison.OrdinalIgnoreCase) ||
                 path.Equals("/custom-items/index.html", StringComparison.OrdinalIgnoreCase)) && method == "GET")
            {
                var indexPath = Path.Combine(_repo.WwwRootDir, "index.html");
                if (!File.Exists(indexPath))
                {
                    res.StatusCode = 404;
                    await res.WriteAsync("Custom Items Framework Web UI (wwwroot/index.html) 未找到。", cancellationToken);
                    return;
                }
                res.ContentType = "text/html; charset=utf-8";
                await res.SendFileAsync(indexPath, cancellationToken);
                return;
            }

            // 2. Client Manifest & Asset Download (used by CustomItems.Client & Web UI previews)
            if (path.Equals("/custom-items/api/manifest", StringComparison.OrdinalIgnoreCase) && method == "GET")
            {
                var manifest = _manifestService.BuildManifest();
                await WriteJsonAsync(res, manifest, cancellationToken);
                return;
            }

            if (path.StartsWith("/custom-items/api/asset/", StringComparison.OrdinalIgnoreCase) && method == "GET")
            {
                var rel = Uri.UnescapeDataString(path["/custom-items/api/asset/".Length..]);
                var full = _repo.ResolveSafeAssetPath(rel);
                if (full == null || !File.Exists(full))
                {
                    res.StatusCode = 404;
                    await WriteJsonAsync(res, new { ok = false, error = "资源文件不存在" }, cancellationToken);
                    return;
                }
                res.ContentType = GuessMimeType(full);
                await res.SendFileAsync(full, cancellationToken);
                return;
            }

            // 3. Status & Warnings
            if (path.Equals("/custom-items/api/status", StringComparison.OrdinalIgnoreCase) && method == "GET")
            {
                var all = _repo.LoadAllItems();
                var manifest = _manifestService.BuildManifest();
                await WriteJsonAsync(res, new
                {
                    ok = true,
                    frameworkVersion = "1.1.2",
                    totalItems = all.Count,
                    enabledItems = all.Count(i => i.Enabled),
                    activeRegisteredIds = _registrar.ActiveRegisteredIds.ToList(),
                    manifestHash = manifest.ManifestHash,
                    warnings = _registrar.StartupWarnings,
                    modRootPath = _repo.ModRootPath
                }, cancellationToken);
                return;
            }

            // 4. Generate new MongoId
            if (path.Equals("/custom-items/api/generate-id", StringComparison.OrdinalIgnoreCase) && method == "GET")
            {
                await WriteJsonAsync(res, new { ok = true, id = ItemValidator.GenerateMongoId() }, cancellationToken);
                return;
            }

            // 5. Categories
            if (path.Equals("/custom-items/api/categories", StringComparison.OrdinalIgnoreCase))
            {
                if (method == "GET")
                {
                    await WriteJsonAsync(res, new { ok = true, categories = _repo.LoadCategories() }, cancellationToken);
                    return;
                }
                if (method == "POST")
                {
                    if (!IsLocalRequest(context)) { res.StatusCode = 403; await WriteJsonAsync(res, new { ok = false, error = "管理写操作仅允许本机访问" }, cancellationToken); return; }
                    var cats = await JsonSerializer.DeserializeAsync<List<CategoryDefinition>>(req.Body, JsonOpts, cancellationToken);
                    if (cats != null) _repo.SaveCategories(cats);
                    await WriteJsonAsync(res, new { ok = true, categories = _repo.LoadCategories() }, cancellationToken);
                    return;
                }
            }

            // 6. Items CRUD
            if (path.Equals("/custom-items/api/items", StringComparison.OrdinalIgnoreCase))
            {
                if (method == "GET")
                {
                    var items = _repo.LoadAllItems();
                    await WriteJsonAsync(res, new
                    {
                        ok = true,
                        items,
                        activeRegisteredIds = _registrar.ActiveRegisteredIds.ToList()
                    }, cancellationToken);
                    return;
                }
                if (method == "POST")
                {
                    if (!IsLocalRequest(context)) { res.StatusCode = 403; await WriteJsonAsync(res, new { ok = false, error = "管理写操作仅允许本机访问" }, cancellationToken); return; }
                    var def = await JsonSerializer.DeserializeAsync<CustomItemDefinition>(req.Body, JsonOpts, cancellationToken);
                    if (def == null)
                    {
                        res.StatusCode = 400;
                        await WriteJsonAsync(res, new { ok = false, error = "无效的物品 JSON 数据" }, cancellationToken);
                        return;
                    }
                    var isNew = req.Query["mode"].ToString().Equals("create", StringComparison.OrdinalIgnoreCase);
                    var (success, issues, saved) = _repo.SaveItem(def, isNew);
                    res.StatusCode = success ? 200 : 400;
                    await WriteJsonAsync(res, new { ok = success, item = saved, issues }, cancellationToken);
                    return;
                }
            }

            if (path.StartsWith("/custom-items/api/items/", StringComparison.OrdinalIgnoreCase))
            {
                var id = Uri.UnescapeDataString(path["/custom-items/api/items/".Length..]);
                if (!ItemValidator.IsValidMongoId(id))
                {
                    res.StatusCode = 400;
                    await WriteJsonAsync(res, new { ok = false, error = "无效的 24 位物品 ID" }, cancellationToken);
                    return;
                }
                if (method == "GET")
                {
                    var item = _repo.GetItemById(id);
                    if (item == null) { res.StatusCode = 404; await WriteJsonAsync(res, new { ok = false, error = "未找到物品" }, cancellationToken); return; }
                    await WriteJsonAsync(res, new { ok = true, item }, cancellationToken);
                    return;
                }
                if (method == "DELETE")
                {
                    if (!IsLocalRequest(context)) { res.StatusCode = 403; await WriteJsonAsync(res, new { ok = false, error = "管理写操作仅允许本机访问" }, cancellationToken); return; }
                    var deleted = _repo.DeleteItem(id);
                    await WriteJsonAsync(res, new { ok = deleted }, cancellationToken);
                    return;
                }
            }

            // 7. Import / Export
            if (path.Equals("/custom-items/api/export", StringComparison.OrdinalIgnoreCase) && method == "GET")
            {
                var id = req.Query["id"].ToString();
                if (!string.IsNullOrWhiteSpace(id))
                {
                    var single = _repo.GetItemById(id);
                    if (single == null) { res.StatusCode = 404; await WriteJsonAsync(res, new { ok = false, error = "未找到物品" }, cancellationToken); return; }
                    await WriteJsonAsync(res, single, cancellationToken);
                }
                else
                {
                    await WriteJsonAsync(res, _repo.LoadAllItems(), cancellationToken);
                }
                return;
            }

            if (path.Equals("/custom-items/api/import", StringComparison.OrdinalIgnoreCase) && method == "POST")
            {
                if (!IsLocalRequest(context)) { res.StatusCode = 403; await WriteJsonAsync(res, new { ok = false, error = "管理写操作仅允许本机访问" }, cancellationToken); return; }
                using var reader = new StreamReader(req.Body);
                var raw = await reader.ReadToEndAsync(cancellationToken);
                var imported = new List<CustomItemDefinition>();
                var allIssues = new List<object>();

                if (raw.TrimStart().StartsWith('['))
                {
                    var list = JsonSerializer.Deserialize<List<CustomItemDefinition>>(raw, JsonOpts) ?? new();
                    foreach (var it in list)
                    {
                        var (ok, issues, saved) = _repo.SaveItem(it, isNew: false);
                        if (ok && saved != null) imported.Add(saved);
                        else allIssues.Add(new { it.Id, issues });
                    }
                }
                else
                {
                    var single = JsonSerializer.Deserialize<CustomItemDefinition>(raw, JsonOpts);
                    if (single != null)
                    {
                        var (ok, issues, saved) = _repo.SaveItem(single, isNew: false);
                        if (ok && saved != null) imported.Add(saved);
                        else allIssues.Add(new { single.Id, issues });
                    }
                }

                await WriteJsonAsync(res, new { ok = imported.Count > 0, importedCount = imported.Count, errors = allIssues }, cancellationToken);
                return;
            }

            // 8. Assets listing & upload (base64 JSON or raw binary with ?folder=&filename=)
            if (path.Equals("/custom-items/api/assets", StringComparison.OrdinalIgnoreCase) && method == "GET")
            {
                await WriteJsonAsync(res, new
                {
                    ok = true,
                    icons = _repo.ListAssets("icons"),
                    audio = _repo.ListAssets("audio"),
                    models = _repo.ListAssets("models"),
                    textures = _repo.ListAssets("textures")
                }, cancellationToken);
                return;
            }

            if (path.Equals("/custom-items/api/assets/upload", StringComparison.OrdinalIgnoreCase) && method == "POST")
            {
                if (!IsLocalRequest(context)) { res.StatusCode = 403; await WriteJsonAsync(res, new { ok = false, error = "管理写操作仅允许本机访问" }, cancellationToken); return; }
                var folder = req.Query["folder"].ToString();
                var fileName = req.Query["filename"].ToString();
                if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(fileName))
                {
                    res.StatusCode = 400;
                    await WriteJsonAsync(res, new { ok = false, error = "缺少 folder 或 filename 参数" }, cancellationToken);
                    return;
                }
                using var ms = new MemoryStream();
                await req.Body.CopyToAsync(ms, cancellationToken);
                var savedName = _repo.SaveUploadedAsset(folder, fileName, ms.ToArray());
                await WriteJsonAsync(res, new { ok = true, folder, fileName = savedName, size = ms.Length }, cancellationToken);
                return;
            }

            // 9. Vanilla catalog (items, traders, stimulator buffs)
            if (path.Equals("/custom-items/api/vanilla/items", StringComparison.OrdinalIgnoreCase) && method == "GET")
            {
                var q = req.Query["q"].ToString();
                var usableOnly = req.Query["usableOnly"].ToString().Equals("true", StringComparison.OrdinalIgnoreCase);
                await WriteJsonAsync(res, new { ok = true, items = _catalog.SearchItems(q, usableOnly, 80) }, cancellationToken);
                return;
            }

            if (path.Equals("/custom-items/api/vanilla/meta", StringComparison.OrdinalIgnoreCase) && method == "GET")
            {
                await WriteJsonAsync(res, new
                {
                    ok = true,
                    traders = _catalog.GetTraders(),
                    stimulatorBuffs = _catalog.GetStimulatorBuffGroups()
                }, cancellationToken);
                return;
            }

            res.StatusCode = 404;
            await WriteJsonAsync(res, new { ok = false, error = $"未知路由: {method} {path}" }, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.Error($"[CustomItems] HTTP 请求处理异常 ({path}): {ex.Message}");
            res.StatusCode = 500;
            await WriteJsonAsync(res, new { ok = false, error = ex.Message }, cancellationToken);
        }
    }

    private static bool IsLocalRequest(HttpContext ctx)
    {
        var ip = ctx.Connection.RemoteIpAddress;
        if (ip == null) return true;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        return IPAddress.IsLoopback(ip);
    }

    private static async Task WriteJsonAsync(HttpResponse res, object payload, CancellationToken ct)
    {
        res.ContentType = "application/json; charset=utf-8";
        var json = JsonSerializer.Serialize(payload, JsonOpts);
        await res.WriteAsync(json, ct);
    }

    private static string GuessMimeType(string filePath) => Path.GetExtension(filePath).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".wav" => "audio/wav",
        ".ogg" => "audio/ogg",
        ".mp3" => "audio/mpeg",
        ".obj" => "text/plain; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        _ => "application/octet-stream"
    };
}
