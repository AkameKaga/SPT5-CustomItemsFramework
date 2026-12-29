using System.Text;

namespace CustomItems.Shared.IO;

/// <summary>
/// Shared safe path resolution, asset extension allowlists, and atomic file write helpers
/// used across Server, Client, and Editor to prevent partial writes and directory traversal.
/// </summary>
public static class AtomicFileHelper
{
    public static readonly IReadOnlyDictionary<string, HashSet<string>> AllowedAssetExtensions =
        new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["icons"] = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp" },
            ["audio"] = new(StringComparer.OrdinalIgnoreCase) { ".wav", ".ogg" },
            ["models"] = new(StringComparer.OrdinalIgnoreCase) { ".obj", ".bundle" },
            ["textures"] = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp" }
        };

    public static bool IsAllowedAssetFolder(string? folder) =>
        !string.IsNullOrWhiteSpace(folder) && AllowedAssetExtensions.ContainsKey(folder.Trim());

    public static bool IsAllowedAssetFile(string? folder, string? fileName)
    {
        if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(fileName))
            return false;
        if (!AllowedAssetExtensions.TryGetValue(folder.Trim(), out var exts))
            return false;
        var ext = Path.GetExtension(fileName);
        return !string.IsNullOrWhiteSpace(ext) && exts.Contains(ext);
    }

    /// <summary>
    /// Resolves a relative path safely inside <paramref name="rootDir"/>, enforcing a trailing directory separator
    /// check to prevent sibling-prefix bypasses (e.g. assets_evil/).
    /// </summary>
    public static string? ResolveSafeSubPath(string rootDir, string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(rootDir) || string.IsNullOrWhiteSpace(relativePath))
            return null;
        if (Path.IsPathRooted(relativePath) || relativePath.Contains(':'))
            return null;

        var clean = relativePath.Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrWhiteSpace(clean))
            return null;

        // Reject any ".." path segment
        var segments = clean.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var seg in segments)
        {
            if (seg == ".." || seg == ".")
                return null;
        }

        var fullRoot = Path.GetFullPath(rootDir);
        var rootWithSep = fullRoot.EndsWith(Path.DirectorySeparatorChar)
            ? fullRoot
            : fullRoot + Path.DirectorySeparatorChar;

        var combined = Path.GetFullPath(Path.Combine(fullRoot, clean.Replace('/', Path.DirectorySeparatorChar)));
        return combined.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase) ? combined : null;
    }

    /// <summary>
    /// Atomically writes UTF-8 text via a PID+GUID temporary file in the same directory and File.Move(overwrite: true).
    /// </summary>
    public static void WriteAllTextAtomic(string targetPath, string content)
    {
        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(content);
        WriteAllBytesAtomic(targetPath, bytes);
    }

    /// <summary>
    /// Atomically writes bytes via a unique temporary file in the same directory and File.Move(overwrite: true).
    /// </summary>
    public static void WriteAllBytesAtomic(string targetPath, byte[] bytes)
    {
        var dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var tmpPath = $"{targetPath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmpPath, targetPath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            throw;
        }
    }
}
