using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CustomItems.Shared.Models;

namespace CustomItems.Shared.Validation;

public sealed class ValidationIssue
{
    public string Severity { get; set; } = "Error"; // Error | Warning
    public string Field { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}

public static partial class ItemValidator
{
    [GeneratedRegex("^[0-9a-fA-F]{24}$")]
    private static partial Regex MongoIdRegex();

    public static bool IsValidMongoId(string? id) =>
        !string.IsNullOrWhiteSpace(id) && MongoIdRegex().IsMatch(id.Trim());

    public static string GenerateMongoId()
    {
        Span<byte> bytes = stackalloc byte[12];
        RandomNumberGenerator.Fill(bytes);
        // Prefix with timestamp-like bytes for readability & uniqueness
        var unix = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        bytes[0] = (byte)((unix >> 24) & 0xFF);
        bytes[1] = (byte)((unix >> 16) & 0xFF);
        bytes[2] = (byte)((unix >> 8) & 0xFF);
        bytes[3] = (byte)(unix & 0xFF);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static List<ValidationIssue> Validate(
        CustomItemDefinition item,
        Func<string, bool>? assetExists = null,
        ISet<string>? existingIds = null)
    {
        var issues = new List<ValidationIssue>();

        if (!IsValidMongoId(item.Id))
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = nameof(item.Id),
                Message = "物品 ID 必须是 24 位十六进制字符串（MongoId 格式）。"
            });
        }
        else if (existingIds != null && existingIds.Contains(item.Id.Trim().ToLowerInvariant()))
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = nameof(item.Id),
                Message = $"物品 ID '{item.Id}' 已存在冲突。"
            });
        }

        if (!IsValidMongoId(item.CloneFromTpl))
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = nameof(item.CloneFromTpl),
                Message = "克隆源原版物品模板 ID 无效（必须为 24 位十六进制 MongoId）。"
            });
        }

        var hasName = item.Locales.Values.Any(l => !string.IsNullOrWhiteSpace(l.Name));
        if (!hasName)
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Locales",
                Message = "请至少填写一种语言的物品显示名称。"
            });
        }

        if (item.Properties.Width < 1 || item.Properties.Height < 1)
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Properties.Width/Height",
                Message = "格子尺寸宽度和高度必须 >= 1。"
            });
        }

        if (item.Properties.Weight < 0)
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Properties.Weight",
                Message = "物品重量不能为负数。"
            });
        }

        if (item.Properties.StackMaxSize < 1)
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Properties.StackMaxSize",
                Message = "堆叠数量必须 >= 1。"
            });
        }

        if (assetExists != null)
        {
            if (!string.IsNullOrWhiteSpace(item.CustomIconPath) && !assetExists($"icons/{item.CustomIconPath.TrimStart('/')}"))
            {
                issues.Add(new ValidationIssue
                {
                    Severity = "Warning",
                    Field = nameof(item.CustomIconPath),
                    Message = $"找不到自定义图标文件: assets/icons/{item.CustomIconPath}"
                });
            }

            CheckModelSlot(item.Models.StashModel, "Models.StashModel", assetExists, issues);
            CheckModelSlot(item.Models.FirstPersonModel, "Models.FirstPersonModel", assetExists, issues);
            CheckModelSlot(item.Models.ThirdPersonModel, "Models.ThirdPersonModel", assetExists, issues);
            CheckModelSlot(item.Models.DroppedModel, "Models.DroppedModel", assetExists, issues);

            if (string.Equals(item.Audio.Mode, "Custom", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var clip in item.Audio.Clips)
                {
                    if (!string.IsNullOrWhiteSpace(clip.AudioPath) && !assetExists($"audio/{clip.AudioPath.TrimStart('/')}"))
                    {
                        issues.Add(new ValidationIssue
                        {
                            Severity = "Warning",
                            Field = "Audio.Clips",
                            Message = $"找不到音效文件: assets/audio/{clip.AudioPath}"
                        });
                    }
                }
            }
        }

        return issues;
    }

    private static void CheckModelSlot(ModelSlotConfig slot, string fieldPrefix, Func<string, bool> assetExists, List<ValidationIssue> issues)
    {
        if (string.Equals(slot.SourceType, "None", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(slot.SourceType))
            return;

        if (string.IsNullOrWhiteSpace(slot.ModelPath))
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Warning",
                Field = $"{fieldPrefix}.ModelPath",
                Message = $"{fieldPrefix} 已启用 {slot.SourceType} 但未指定模型文件路径。"
            });
            return;
        }

        if (!assetExists($"models/{slot.ModelPath.TrimStart('/')}"))
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Warning",
                Field = $"{fieldPrefix}.ModelPath",
                Message = $"找不到模型文件: assets/models/{slot.ModelPath}"
            });
        }

        if (!string.IsNullOrWhiteSpace(slot.TexturePath) && !assetExists($"textures/{slot.TexturePath.TrimStart('/')}"))
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Warning",
                Field = $"{fieldPrefix}.TexturePath",
                Message = $"找不到贴图文件: assets/textures/{slot.TexturePath}"
            });
        }
    }

    public static string ComputeSha256Hex(string input)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string ComputeSha256Hex(byte[] bytes)
    {
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
