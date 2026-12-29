using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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
        var unix = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        bytes[0] = (byte)((unix >> 24) & 0xFF);
        bytes[1] = (byte)((unix >> 16) & 0xFF);
        bytes[2] = (byte)((unix >> 8) & 0xFF);
        bytes[3] = (byte)(unix & 0xFF);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static string GenerateUniqueMongoId(ISet<string>? avoidIds)
    {
        for (int attempt = 0; attempt < 64; attempt++)
        {
            var id = GenerateMongoId();
            if (avoidIds == null || !avoidIds.Contains(id))
                return id;
        }
        return GenerateMongoId();
    }

    public static string ComputeDerivedInsertId(string parentItemId, string slotName) =>
        ComputeSha256Hex($"{parentItemId.Trim().ToLowerInvariant()}_insert_{slotName}")[..24];

    public static string ComputeGameplaySignature(
        CustomItemDefinition def,
        IEnumerable<(string SlotName, string PlateTplId)>? armorChildren = null)
    {
        var p = def.Properties;
        var payload = new
        {
            Id = def.Id.Trim().ToLowerInvariant(),
            def.CloneFromTpl,
            def.ParentId,
            def.Models.VisualModelReferenceTpl,
            p.Weight,
            p.Width,
            p.Height,
            p.StackMaxSize,
            p.ProjectileCount,
            p.MagazineCapacity,
            p.DurabilityBurnModificator,
            p.HeatFactor,
            p.CoolFactor,
            ExtraCompat = (p.ExtraCompatibleTpls ?? new()).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(),
            p.ContainerCellsH,
            p.ContainerCellsV,
            p.ContainerMergeSingleGrid,
            p.ContainerFilterMode,
            Allowed = (p.ContainerAllowedParents ?? new()).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(),
            p.ContainerAllowNesting,
            p.ArmorClass,
            p.ArmorMaterial,
            p.MaxDurability,
            p.BluntThroughput,
            ArmorColliders = (p.ArmorColliders ?? new()).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(),
            p.InsertUniformArmorClass,
            p.InsertUniformMaxDurability,
            p.InsertUniformMaterial,
            Inserts = (p.ArmorInserts ?? new()).OrderBy(x => x.SlotName, StringComparer.OrdinalIgnoreCase).ToList(),
            Children = (armorChildren ?? Enumerable.Empty<(string, string)>())
                .OrderBy(x => x.SlotName, StringComparer.OrdinalIgnoreCase)
                .Select(x => $"{x.SlotName}:{x.PlateTplId}")
                .ToList()
        };
        return ComputeSha256Hex(JsonSerializer.Serialize(payload));
    }

    public static List<ValidationIssue> Validate(
        CustomItemDefinition item,
        Func<string, bool>? assetExists = null,
        ISet<string>? existingIds = null,
        ISet<string>? reservedIds = null)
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
        else
        {
            var normId = item.Id.Trim().ToLowerInvariant();
            if (normId.Equals(SchemaConstants.AkameKagaTraderId, StringComparison.OrdinalIgnoreCase))
            {
                issues.Add(new ValidationIssue
                {
                    Severity = "Error",
                    Field = nameof(item.Id),
                    Message = $"物品 ID '{item.Id}' 与内置商人 AkameKaga 的保留 ID 冲突。"
                });
            }
            else if (reservedIds != null && reservedIds.Contains(normId))
            {
                issues.Add(new ValidationIssue
                {
                    Severity = "Error",
                    Field = nameof(item.Id),
                    Message = $"物品 ID '{item.Id}' 与原版物品或系统保留模板 ID 冲突，服务端将拒绝注册。"
                });
            }
            else if (existingIds != null && existingIds.Contains(normId))
            {
                issues.Add(new ValidationIssue
                {
                    Severity = "Error",
                    Field = nameof(item.Id),
                    Message = $"物品 ID '{item.Id}' 与已有自定义物品冲突。"
                });
            }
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

        if (!string.IsNullOrWhiteSpace(item.ParentId) && !IsValidMongoId(item.ParentId))
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = nameof(item.ParentId),
                Message = "自定义基类 ParentId 格式无效（留空或填写 24 位十六进制 MongoId）。"
            });
        }

        if (!string.IsNullOrWhiteSpace(item.HandbookParentId) && !IsValidMongoId(item.HandbookParentId))
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = nameof(item.HandbookParentId),
                Message = "手册分类 HandbookParentId 格式无效（留空或填写 24 位十六进制 MongoId）。"
            });
        }

        if (!string.IsNullOrWhiteSpace(item.Models.VisualModelReferenceTpl) && !IsValidMongoId(item.Models.VisualModelReferenceTpl))
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Models.VisualModelReferenceTpl",
                Message = "原版外观模型参考模板 ID 格式无效（留空或填写 24 位十六进制 MongoId）。"
            });
        }

        if (!string.IsNullOrWhiteSpace(item.Models.AnimationReferenceTpl) && !IsValidMongoId(item.Models.AnimationReferenceTpl))
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Models.AnimationReferenceTpl",
                Message = "动画参考模板 ID 格式无效（留空或填写 24 位十六进制 MongoId）。"
            });
        }

        if (item.Properties.ExtraCompatibleTpls != null)
        {
            for (int i = 0; i < item.Properties.ExtraCompatibleTpls.Count; i++)
            {
                var ex = item.Properties.ExtraCompatibleTpls[i];
                if (!IsValidMongoId(ex))
                {
                    issues.Add(new ValidationIssue
                    {
                        Severity = "Error",
                        Field = $"Properties.ExtraCompatibleTpls[{i}]",
                        Message = $"第 {i + 1} 条额外兼容参考模板 ID '{ex}' 格式无效（必须为 24 位十六进制 MongoId）。"
                    });
                }
            }
        }

        var hasName = item.Locales != null && item.Locales.Values.Any(l => !string.IsNullOrWhiteSpace(l.Name));
        if (!hasName)
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Locales",
                Message = "请至少填写一种语言的物品显示名称。"
            });
        }

        var props = item.Properties;
        if (props.Width < 1 || props.Height < 1)
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Properties.Width/Height",
                Message = "格子尺寸宽度和高度必须 >= 1。"
            });
        }

        if (props.Weight < 0)
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Properties.Weight",
                Message = "物品重量不能为负数。"
            });
        }

        if (props.StackMaxSize < 1)
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Properties.StackMaxSize",
                Message = "堆叠数量必须 >= 1。"
            });
        }
        else if (IsAmmoItem(item) && props.StackMaxSize > SchemaConstants.MaxAmmoStackSize)
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Properties.StackMaxSize",
                Message = $"子弹堆叠数量不能超过 {SchemaConstants.MaxAmmoStackSize}（允许范围：1 ~ {SchemaConstants.MaxAmmoStackSize}）。"
            });
        }

        if (props.ProjectileCount.HasValue &&
            (props.ProjectileCount.Value < 1 || props.ProjectileCount.Value > SchemaConstants.MaxProjectileCount))
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Properties.ProjectileCount",
                Message = $"单发弹丸数量必须在 1 到 {SchemaConstants.MaxProjectileCount} 之间。"
            });
        }

        if (props.DurabilityBurnModificator.HasValue && props.DurabilityBurnModificator.Value < 0)
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Properties.DurabilityBurnModificator",
                Message = "耐久损耗倍率 (DurabilityBurnModificator) 不能为负数。"
            });
        }

        if (props.HeatFactor.HasValue && props.HeatFactor.Value < 0)
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Properties.HeatFactor",
                Message = "发热系数 (HeatFactor) 不能为负数。"
            });
        }

        if (props.CoolFactor.HasValue && props.CoolFactor.Value < 0)
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Properties.CoolFactor",
                Message = "冷却系数 (CoolFactor) 不能为负数。"
            });
        }

        if (props.ContainerCellsH.HasValue && props.ContainerCellsH.Value < 1)
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Properties.ContainerCellsH",
                Message = "容器内部宽度 CellsH 必须 >= 1。"
            });
        }

        if (props.ContainerCellsV.HasValue && props.ContainerCellsV.Value < 1)
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Properties.ContainerCellsV",
                Message = "容器内部高度 CellsV 必须 >= 1。"
            });
        }

        if (string.Equals(props.ContainerFilterMode, "Custom", StringComparison.OrdinalIgnoreCase) &&
            (props.ContainerAllowedParents == null || props.ContainerAllowedParents.Count == 0) &&
            !props.ContainerAllowNesting)
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Warning",
                Field = "Properties.ContainerAllowedParents",
                Message = "容器过滤模式为 Custom 但未勾选任何允许类别（服务端将自动回退沿用原版过滤规则）。"
            });
        }

        if (props.ArmorClass.HasValue && (props.ArmorClass.Value < 0 || props.ArmorClass.Value > 10))
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Properties.ArmorClass",
                Message = "护甲等级必须在 0 到 10 之间。"
            });
        }

        if (props.BlindnessProtection.HasValue && (props.BlindnessProtection.Value < 0 || props.BlindnessProtection.Value > 1))
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Properties.BlindnessProtection",
                Message = "防致盲保护值必须在 0.0 到 1.0 之间。"
            });
        }

        if (props.BluntThroughput.HasValue && (props.BluntThroughput.Value < 0 || props.BluntThroughput.Value > 1))
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Properties.BluntThroughput",
                Message = "钝伤穿透系数必须在 0.0 到 1.0 之间。"
            });
        }

        if (props.InsertUniformArmorClass.HasValue && (props.InsertUniformArmorClass.Value < 0 || props.InsertUniformArmorClass.Value > 10))
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Properties.InsertUniformArmorClass",
                Message = "统一内衬护甲等级必须在 0 到 10 之间。"
            });
        }

        if (props.InsertUniformMaxDurability.HasValue && props.InsertUniformMaxDurability.Value <= 0)
        {
            issues.Add(new ValidationIssue
            {
                Severity = "Error",
                Field = "Properties.InsertUniformMaxDurability",
                Message = "统一内衬最大耐久必须 > 0。"
            });
        }

        foreach (var ins in props.ArmorInserts ?? new List<ArmorInsertOverride>())
        {
            if (ins.ArmorClass.HasValue && (ins.ArmorClass.Value < 0 || ins.ArmorClass.Value > 10))
            {
                issues.Add(new ValidationIssue
                {
                    Severity = "Error",
                    Field = $"Properties.ArmorInserts[{ins.SlotName}]",
                    Message = $"部位内衬 '{ins.SlotName}' 的护甲等级必须在 0 到 10 之间。"
                });
            }
            if (ins.MaxDurability.HasValue && ins.MaxDurability.Value <= 0)
            {
                issues.Add(new ValidationIssue
                {
                    Severity = "Error",
                    Field = $"Properties.ArmorInserts[{ins.SlotName}]",
                    Message = $"部位内衬 '{ins.SlotName}' 的最大耐久必须 > 0。"
                });
            }
        }

        // Validate CustomBuffs
        for (int i = 0; i < (item.Effects.CustomBuffs?.Count ?? 0); i++)
        {
            var b = item.Effects.CustomBuffs![i];
            if (string.IsNullOrWhiteSpace(b.BuffType))
            {
                issues.Add(new ValidationIssue
                {
                    Severity = "Error",
                    Field = $"Effects.CustomBuffs[{i}].BuffType",
                    Message = $"第 {i + 1} 条自定义 Buff 缺少 BuffType。"
                });
            }
            if (string.Equals(b.BuffType, "SkillRate", StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrWhiteSpace(b.SkillName))
            {
                issues.Add(new ValidationIssue
                {
                    Severity = "Error",
                    Field = $"Effects.CustomBuffs[{i}].SkillName",
                    Message = $"第 {i + 1} 条 SkillRate Buff 必须指定目标技能名（SkillName）。"
                });
            }
            if (b.Duration < 0 || b.Delay < 0)
            {
                issues.Add(new ValidationIssue
                {
                    Severity = "Error",
                    Field = $"Effects.CustomBuffs[{i}]",
                    Message = $"第 {i + 1} 条自定义 Buff 的持续时间与延迟不能为负数。"
                });
            }
            if (b.Chance < 0 || b.Chance > 1)
            {
                issues.Add(new ValidationIssue
                {
                    Severity = "Warning",
                    Field = $"Effects.CustomBuffs[{i}].Chance",
                    Message = $"第 {i + 1} 条自定义 Buff 的触发概率 Chance 建议在 0.0 ~ 1.0 之间。"
                });
            }
        }

        // Validate TraderOffers
        for (int i = 0; i < (item.Acquisition.TraderOffers?.Count ?? 0); i++)
        {
            var o = item.Acquisition.TraderOffers![i];
            if (!o.Enabled) continue;

            if (!IsValidMongoId(o.TraderId))
            {
                issues.Add(new ValidationIssue
                {
                    Severity = "Error",
                    Field = $"Acquisition.TraderOffers[{i}].TraderId",
                    Message = $"第 {i + 1} 条商人出售配置的商人 ID '{o.TraderId}' 不是有效的 24 位 MongoId。"
                });
            }
            if (!IsValidMongoId(o.CurrencyTpl))
            {
                issues.Add(new ValidationIssue
                {
                    Severity = "Error",
                    Field = $"Acquisition.TraderOffers[{i}].CurrencyTpl",
                    Message = $"第 {i + 1} 条商人出售配置的货币模板 ID 无效。"
                });
            }
            if (o.Price <= 0)
            {
                issues.Add(new ValidationIssue
                {
                    Severity = "Error",
                    Field = $"Acquisition.TraderOffers[{i}].Price",
                    Message = $"第 {i + 1} 条商人出售价格必须 > 0。"
                });
            }
            if (o.LoyaltyLevel < 1 || o.LoyaltyLevel > 4)
            {
                issues.Add(new ValidationIssue
                {
                    Severity = "Warning",
                    Field = $"Acquisition.TraderOffers[{i}].LoyaltyLevel",
                    Message = $"第 {i + 1} 条商人忠诚等级超出 1-4，服务端将自动钳制到 [1, 4]。"
                });
            }
            if (!string.IsNullOrWhiteSpace(o.UnlockQuestId) && !IsValidMongoId(o.UnlockQuestId))
            {
                issues.Add(new ValidationIssue
                {
                    Severity = "Error",
                    Field = $"Acquisition.TraderOffers[{i}].UnlockQuestId",
                    Message = $"第 {i + 1} 条商人解锁任务 ID '{o.UnlockQuestId}' 不是有效的 24 位 MongoId。"
                });
            }
        }

        // Validate Audio clips
        if (string.Equals(item.Audio.Mode, "Custom", StringComparison.OrdinalIgnoreCase))
        {
            for (int i = 0; i < (item.Audio.Clips?.Count ?? 0); i++)
            {
                var clip = item.Audio.Clips![i];
                if (clip.DelaySeconds < 0)
                {
                    issues.Add(new ValidationIssue
                    {
                        Severity = "Error",
                        Field = $"Audio.Clips[{i}].DelaySeconds",
                        Message = $"第 {i + 1} 条音效触发延迟不能为负数。"
                    });
                }
                if (clip.Volume < 0 || clip.Volume > 2.0f)
                {
                    issues.Add(new ValidationIssue
                    {
                        Severity = "Warning",
                        Field = $"Audio.Clips[{i}].Volume",
                        Message = $"第 {i + 1} 条音效音量建议设置在 0.0 ~ 2.0 之间。"
                    });
                }
            }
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
                foreach (var clip in item.Audio.Clips ?? new List<AudioStageClip>())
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

    public static bool IsAmmoItem(CustomItemDefinition item)
    {
        var p = item.Properties;
        return string.Equals(item.Category, "ammo", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(item.ParentId, "5485a8684bdc2da71d8b4567", StringComparison.OrdinalIgnoreCase) ||
               p.ProjectileCount.HasValue ||
               p.AmmoDamage.HasValue ||
               p.PenetrationPower.HasValue;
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
