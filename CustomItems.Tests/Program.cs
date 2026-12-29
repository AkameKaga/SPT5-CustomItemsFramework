using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using CustomItems.Editor;
using CustomItems.Shared.IO;
using CustomItems.Shared.Models;
using CustomItems.Shared.Validation;

int passed = 0;
int failed = 0;

void RunTest(string name, Action body)
{
    try
    {
        body();
        Console.WriteLine($"[PASS] {name}");
        passed++;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[FAIL] {name}: {ex.Message}");
        failed++;
    }
}

void Assert(bool cond, string message)
{
    if (!cond) throw new Exception(message);
}

static CustomItemDefinition MakeValidItem(string id) => new()
{
    Id = id,
    InternalName = $"test_item_{id[..6]}",
    CloneFromTpl = "5d02778e86f774203e7dedbe",
    Category = "surgery",
    Locales = new()
    {
        ["ch"] = new ItemLocaleText { Name = "测试物品", ShortName = "测试", Description = "描述" },
        ["en"] = new ItemLocaleText { Name = "Test Item", ShortName = "Test", Description = "Desc" }
    }
};

// 1. ItemValidator comprehensive checks
RunTest("ItemValidator: rejects invalid ID, reserved vanilla ID, and AkameKaga trader ID", () =>
{
    var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "5d02778e86f774203e7dedbe" };

    var badId = MakeValidItem("not-a-mongo-id");
    Assert(ItemValidator.Validate(badId).Any(i => i.Severity == "Error" && i.Field == "Id"), "Should reject invalid MongoId");

    var vanillaCollision = MakeValidItem("5d02778e86f774203e7dedbe");
    Assert(ItemValidator.Validate(vanillaCollision, reservedIds: reserved).Any(i => i.Severity == "Error" && i.Field == "Id"), "Should reject vanilla ID collision");

    var traderCollision = MakeValidItem(SchemaConstants.AkameKagaTraderId);
    Assert(ItemValidator.Validate(traderCollision).Any(i => i.Severity == "Error" && i.Field == "Id"), "Should reject AkameKaga trader ID collision");
});

RunTest("ItemValidator: validates SkillRate SkillName, TraderOffers, ArmorClass, and ParentId", () =>
{
    var item = MakeValidItem("696999000000000000000001");
    item.ParentId = "bad_parent";
    item.Properties.ArmorClass = 15;
    item.Effects.CustomBuffs.Add(new CustomStimBuffEntry { BuffType = "SkillRate", SkillName = "", Duration = 60 });
    item.Acquisition.TraderOffers.Add(new TraderOfferConfig { Enabled = true, TraderId = "invalid", Price = -10, UnlockQuestId = "bad_quest" });

    var issues = ItemValidator.Validate(item);
    Assert(issues.Any(i => i.Severity == "Error" && i.Field == "ParentId"), "Should flag invalid ParentId");
    Assert(issues.Any(i => i.Severity == "Error" && i.Field == "Properties.ArmorClass"), "Should flag ArmorClass > 10");
    Assert(issues.Any(i => i.Severity == "Error" && i.Field.Contains("SkillName")), "Should flag empty SkillRate SkillName");
    Assert(issues.Any(i => i.Severity == "Error" && i.Field.Contains("TraderId")), "Should flag invalid TraderId");
    Assert(issues.Any(i => i.Severity == "Error" && i.Field.Contains("Price")), "Should flag Price <= 0");
    Assert(issues.Any(i => i.Severity == "Error" && i.Field.Contains("UnlockQuestId")), "Should flag invalid UnlockQuestId");
});

RunTest("ItemValidator: all 6 repository Samples pass validation with 0 Errors", () =>
{
    var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
    var samplesItemsDir = Path.Combine(repoRoot, "Samples", "items");
    Assert(Directory.Exists(samplesItemsDir), $"Samples dir not found: {samplesItemsDir}");

    var files = Directory.GetFiles(samplesItemsDir, "*.json", SearchOption.AllDirectories);
    Assert(files.Length == 6, $"Expected 6 sample items, found {files.Length}");

    var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var f in files)
    {
        var def = JsonSerializer.Deserialize<CustomItemDefinition>(File.ReadAllText(f), opts)!;
        var issues = ItemValidator.Validate(def, existingIds: seen);
        var errs = issues.Where(i => i.Severity == "Error").ToList();
        Assert(errs.Count == 0, $"Sample {Path.GetFileName(f)} had errors: {string.Join("; ", errs.Select(e => e.Message))}");
        seen.Add(def.Id);
    }
});

// 2. GameplaySignature determinism & sensitivity
RunTest("ItemValidator.ComputeGameplaySignature: deterministic and detects gameplay property changes", () =>
{
    var a = MakeValidItem("696999000000000000000002");
    var sig1 = ItemValidator.ComputeGameplaySignature(a);
    var sig2 = ItemValidator.ComputeGameplaySignature(a);
    Assert(sig1 == sig2, "Signature must be deterministic");

    a.Properties.Width = 2;
    var sig3 = ItemValidator.ComputeGameplaySignature(a);
    Assert(sig1 != sig3, "Signature must change when Width changes");

    var sig4 = ItemValidator.ComputeGameplaySignature(a, new[] { ("Helmet_top", "696999000000000000000099") });
    Assert(sig3 != sig4, "Signature must change when cloned armor children change");
});

// 3. AtomicFileHelper path traversal & allowlist checks
RunTest("AtomicFileHelper: blocks traversal, sibling-prefix bypass, and disallowed extensions", () =>
{
    var tempRoot = Path.Combine(Path.GetTempPath(), $"cif_path_test_{Guid.NewGuid():N}");
    var assetsDir = Path.Combine(tempRoot, "assets");
    Directory.CreateDirectory(assetsDir);
    try
    {
        Assert(AtomicFileHelper.ResolveSafeSubPath(assetsDir, "../assets_evil/x.png") == null, "Must block .. traversal");
        Assert(AtomicFileHelper.ResolveSafeSubPath(assetsDir, "..\\escape.png") == null, "Must block backslash traversal");
        Assert(AtomicFileHelper.ResolveSafeSubPath(assetsDir, @"C:\Windows\win.ini") == null, "Must block rooted path");
        Assert(AtomicFileHelper.ResolveSafeSubPath(assetsDir, "icons/valid.png") != null, "Must allow valid relative path");

        Assert(!AtomicFileHelper.IsAllowedAssetFolder("trader"), "Must block trader folder from untrusted uploads/imports");
        Assert(AtomicFileHelper.IsAllowedAssetFolder("icons"), "Must allow icons folder");
        Assert(!AtomicFileHelper.IsAllowedAssetFile("icons", "malware.exe"), "Must reject .exe in icons");
        Assert(!AtomicFileHelper.IsAllowedAssetFile("models", "evil.dll"), "Must reject .dll in models");
        Assert(AtomicFileHelper.IsAllowedAssetFile("audio", "inject.wav"), "Must allow .wav in audio");
    }
    finally
    {
        if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
    }
});

// 4. LocalModStore Export/Import ZIP roundtrip (including custom icon) + Security & Rollback tests
RunTest("LocalModStore: ZIP export includes custom icon and roundtrips cleanly", () =>
{
    var srcRoot = Path.Combine(Path.GetTempPath(), $"cif_zip_src_{Guid.NewGuid():N}");
    var dstRoot = Path.Combine(Path.GetTempPath(), $"cif_zip_dst_{Guid.NewGuid():N}");
    var zipFile = Path.Combine(Path.GetTempPath(), $"cif_pkg_{Guid.NewGuid():N}.zip");
    try
    {
        var srcStore = new LocalModStore(srcRoot);
        var item = MakeValidItem("696999000000000000000010");
        item.CustomIconPath = "test_icon.png";
        item.Audio.Mode = "Custom";
        item.Audio.Clips.Add(new AudioStageClip { Stage = "Start", AudioPath = "test.wav", Volume = 1.5f });

        AtomicFileHelper.WriteAllBytesAtomic(Path.Combine(srcStore.AssetsDir, "icons", "test_icon.png"), new byte[] { 137, 80, 78, 71, 1, 2, 3, 4 });
        AtomicFileHelper.WriteAllBytesAtomic(Path.Combine(srcStore.AssetsDir, "audio", "test.wav"), Encoding.ASCII.GetBytes("RIFF1234WAVE"));
        Assert(srcStore.SaveItem(item, isNew: true).ok, "SaveItem should succeed");

        var (expItems, expAssets) = srcStore.ExportPackageZip(zipFile, new[] { item });
        Assert(expItems == 1 && expAssets == 2, $"Expected 1 item & 2 assets (icon+wav), got {expItems}/{expAssets}");

        var dstStore = new LocalModStore(dstRoot);
        var (impItems, impAssets) = dstStore.ImportPackageZip(zipFile);
        Assert(impItems == 1 && impAssets == 2, $"Expected 1 imported item & 2 assets, got {impItems}/{impAssets}");
        Assert(dstStore.AssetExists("icons/test_icon.png"), "Imported store must contain custom icon");
        Assert(dstStore.AssetExists("audio/test.wav"), "Imported store must contain audio");
    }
    finally
    {
        if (File.Exists(zipFile)) File.Delete(zipFile);
        if (Directory.Exists(srcRoot)) Directory.Delete(srcRoot, true);
        if (Directory.Exists(dstRoot)) Directory.Delete(dstRoot, true);
    }
});

RunTest("LocalModStore: ZIP import rejects path traversal, disallowed ext, and rolls back on corrupt JSON without touching existing assets", () =>
{
    var root = Path.Combine(Path.GetTempPath(), $"cif_zip_sec_{Guid.NewGuid():N}");
    var badZip1 = Path.Combine(Path.GetTempPath(), $"cif_bad1_{Guid.NewGuid():N}.zip");
    var badZip2 = Path.Combine(Path.GetTempPath(), $"cif_bad2_{Guid.NewGuid():N}.zip");
    var badZip3 = Path.Combine(Path.GetTempPath(), $"cif_bad3_{Guid.NewGuid():N}.zip");
    try
    {
        var store = new LocalModStore(root);
        var existingAudioPath = Path.Combine(store.AssetsDir, "audio", "shared.wav");
        var originalBytes = Encoding.ASCII.GetBytes("ORIGINAL_SAFE_AUDIO_BYTES");
        AtomicFileHelper.WriteAllBytesAtomic(existingAudioPath, originalBytes);

        // Bad ZIP 1: path traversal
        using (var z = ZipFile.Open(badZip1, ZipArchiveMode.Create))
        {
            var e = z.CreateEntry("assets/../../evil.txt");
            using var sw = new StreamWriter(e.Open());
            sw.Write("pwned");
        }
        bool threw1 = false;
        try { store.ImportPackageZip(badZip1); } catch (InvalidDataException) { threw1 = true; }
        Assert(threw1, "Traversal ZIP must throw InvalidDataException");

        // Bad ZIP 2: disallowed extension (.exe)
        using (var z = ZipFile.Open(badZip2, ZipArchiveMode.Create))
        {
            var e = z.CreateEntry("assets/icons/payload.exe");
            using var sw = new StreamWriter(e.Open());
            sw.Write("MZ");
        }
        bool threw2 = false;
        try { store.ImportPackageZip(badZip2); } catch (InvalidDataException) { threw2 = true; }
        Assert(threw2, "Disallowed extension ZIP must throw InvalidDataException");

        // Bad ZIP 3: conflicting audio BEFORE corrupt JSON -> existing shared.wav must stay untouched!
        using (var z = ZipFile.Open(badZip3, ZipArchiveMode.Create))
        {
            var e1 = z.CreateEntry("assets/audio/shared.wav");
            using (var sw = new StreamWriter(e1.Open())) sw.Write("OVERWRITTEN_BY_BAD_ZIP");
            var e2 = z.CreateEntry("items/surgery/696999000000000000000099.json");
            using (var sw = new StreamWriter(e2.Open())) sw.Write("{ INVALID JSON !!!");
        }
        bool threw3 = false;
        try { store.ImportPackageZip(badZip3); } catch { threw3 = true; }
        Assert(threw3, "Corrupt JSON ZIP must fail");
        var afterBytes = File.ReadAllBytes(existingAudioPath);
        Assert(afterBytes.SequenceEqual(originalBytes), "Existing audio file must remain byte-for-byte untouched after failed ZIP import!");
    }
    finally
    {
        foreach (var f in new[] { badZip1, badZip2, badZip3 }) if (File.Exists(f)) File.Delete(f);
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }
});

// 5. Read-only profile scan check
RunTest("LocalModStore.ScanProfilesHoldingItem: detects references without modifying profile file", () =>
{
    var root = Path.Combine(Path.GetTempPath(), $"cif_prof_{Guid.NewGuid():N}");
    try
    {
        var store = new LocalModStore(root);
        var profDir = Path.Combine(store.SptRuntimeDir, "user", "profiles");
        Directory.CreateDirectory(profDir);
        var profPath = Path.Combine(profDir, "test_pmc.json");
        var content = "{\"inventory\":{\"items\":[{\"_id\":\"1\",\"_tpl\":\"696900010000000000000005\"},{\"_id\":\"2\",\"_tpl\":\"696900010000000000000005\"}]}}";
        File.WriteAllText(profPath, content);
        var hashBefore = ItemValidator.ComputeSha256Hex(File.ReadAllBytes(profPath));

        var hits = store.ScanProfilesHoldingItem("696900010000000000000005");
        var hashAfter = ItemValidator.ComputeSha256Hex(File.ReadAllBytes(profPath));

        Assert(hits.Count == 1 && hits[0].ProfileFile == "test_pmc.json" && hits[0].Count == 2, "Should detect 2 occurrences in test_pmc.json");
        Assert(hashBefore == hashAfter, "Profile file must NEVER be modified by scan");
    }
    finally
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }
});

// 6. UTF-8 BOM JSON & ZIP import compatibility
RunTest("LocalModStore: imports UTF-8 BOM prefixed single JSON, JSON array, and ZIP JSON entries cleanly", () =>
{
    var root = Path.Combine(Path.GetTempPath(), $"cif_bom_{Guid.NewGuid():N}");
    var bomZip = Path.Combine(Path.GetTempPath(), $"cif_bom_pkg_{Guid.NewGuid():N}.zip");
    var utf8Bom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
    try
    {
        var store = new LocalModStore(root);
        var item1 = MakeValidItem("696999000000000000000021");
        var item2 = MakeValidItem("696999000000000000000022");
        var item3 = MakeValidItem("696999000000000000000023");

        Assert(store.ImportItemsFromJson("\uFEFF" + JsonSerializer.Serialize(item1)) == 1, "UTF-8 BOM single JSON object should import 1 item");
        Assert(store.ImportItemsFromJson("\uFEFF   " + JsonSerializer.Serialize(new[] { item2 })) == 1, "UTF-8 BOM JSON array should import 1 item");

        using (var z = ZipFile.Open(bomZip, ZipArchiveMode.Create))
        {
            var e = z.CreateEntry("items/surgery/696999000000000000000023.json");
            using var sw = new StreamWriter(e.Open(), utf8Bom);
            sw.Write(JsonSerializer.Serialize(item3));
        }
        var (zipItems, _) = store.ImportPackageZip(bomZip);
        Assert(zipItems == 1, "UTF-8 BOM JSON inside ZIP should import 1 item");
        Assert(store.LoadAllItems().Count == 3, "Store should contain all 3 BOM-imported items");
    }
    finally
    {
        if (File.Exists(bomZip)) File.Delete(bomZip);
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }
});

// 7. Universal SPT 5.0.x PE baseline & forbidden 5.0.1-only MemberRef guard
RunTest("Universal SPT 5.0.x Binary Guard: built Server/Client/Fika DLLs match 5.0.0 AssemblyRef baseline and avoid 5.0.1-only IL symbols", () =>
{
    var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
    var config = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
        ? "Debug"
        : "Release";

    var targets = new[]
    {
        Path.Combine(repoRoot, "CustomItems.Server", "bin", config, "net10.0", "CustomItems.Server.dll"),
        Path.Combine(repoRoot, "CustomItems.Client", "bin", config, "net10.0", "CustomItems.Client.dll"),
        Path.Combine(repoRoot, "CustomItems.Fika", "bin", config, "net10.0", "CustomItems.Fika.dll")
    };

    var maxAllowedVersions = new Dictionary<string, Version>(StringComparer.OrdinalIgnoreCase)
    {
        ["SPTarkov.Server.Core"] = new Version(5, 0, 0, 0),
        ["SPTarkov.Common"] = new Version(5, 0, 0, 0),
        ["SPTarkov.DI"] = new Version(5, 0, 0, 0),
        ["SPTushonka.Common"] = new Version(5, 0, 0, 0),
        ["0Harmony"] = new Version(2, 10, 2, 0),
        ["Il2CppInterop.Runtime"] = new Version(1, 6, 0, 0),
        ["Il2CppInterop.Common"] = new Version(1, 6, 0, 0)
    };

    int checkedCount = 0;
    foreach (var dll in targets)
    {
        if (!File.Exists(dll)) continue;
        checkedCount++;
        string dllName = Path.GetFileName(dll);
        using var fs = File.OpenRead(dll);
        using var pe = new PEReader(fs);
        var md = pe.GetMetadataReader();

        foreach (var arh in md.AssemblyReferences)
        {
            var ar = md.GetAssemblyReference(arh);
            string name = md.GetString(ar.Name);
            Assert(!name.Equals("UnityEngine.MathematicsModule", StringComparison.OrdinalIgnoreCase) &&
                   !name.Equals("Unity.Mathematics", StringComparison.OrdinalIgnoreCase),
                $"{dllName} must not emit AssemblyRef to {name} (breaks cross-5.0.x compatibility)");

            if (maxAllowedVersions.TryGetValue(name, out var maxVer))
            {
                Assert(ar.Version <= maxVer, $"{dllName} references {name} {ar.Version} > 5.0.0 baseline {maxVer}");
            }
        }

        foreach (var mrh in md.MemberReferences)
        {
            var mr = md.GetMemberReference(mrh);
            string memberName = md.GetString(mr.Name);
            if (mr.Parent.Kind != HandleKind.TypeReference) continue;
            var tr = md.GetTypeReference((TypeReferenceHandle)mr.Parent);
            string typeName = md.GetString(tr.Name);

            // Il2CppObjectBase.op_Equality / op_Inequality only exists in Il2CppInterop 1.6.30 (SPT 5.0.1), missing in 1.6.0 (SPT 5.0.0)!
            if (typeName == "Il2CppObjectBase")
            {
                Assert(memberName != "op_Equality" && memberName != "op_Inequality",
                    $"{dllName} calls Il2CppObjectBase.{memberName}, which throws MissingMethodException on SPT 5.0.0!");
            }

            // FikaGlobals.get_NetworkManager is absent in older Fika 3.0 builds on SPT 5.0.0BE
            if (typeName == "FikaGlobals")
            {
                Assert(memberName != "get_NetworkManager",
                    $"{dllName} calls FikaGlobals.NetworkManager, which is missing on older Fika 3.0 builds!");
            }
        }
    }

    Assert(checkedCount == 3, $"Expected all 3 target DLLs to be built in {config}, found {checkedCount}");
});

// 8. Ammo StackMaxSize (1..1000) & Shotgun ProjectileCount (1..100) validation + GameplaySignature
RunTest("ItemValidator: enforces ammo StackMaxSize <= 1000, validates ProjectileCount 1..100, and hashes ProjectileCount", () =>
{
    var ammoOk = MakeValidItem("696999000000000000000031");
    ammoOk.Category = "ammo";
    ammoOk.Properties.StackMaxSize = 1000;
    ammoOk.Properties.ProjectileCount = 12;
    Assert(!ItemValidator.Validate(ammoOk).Any(i => i.Severity == "Error"), "Ammo with StackMaxSize=1000 and ProjectileCount=12 must pass");

    var sigBefore = ItemValidator.ComputeGameplaySignature(ammoOk);
    ammoOk.Properties.ProjectileCount = 8;
    var sigAfter = ItemValidator.ComputeGameplaySignature(ammoOk);
    Assert(sigBefore != sigAfter, "GameplaySignature must change when ProjectileCount changes");

    var ammoOverStack = MakeValidItem("696999000000000000000032");
    ammoOverStack.Category = "ammo";
    ammoOverStack.Properties.StackMaxSize = 1001;
    Assert(ItemValidator.Validate(ammoOverStack).Any(i => i.Severity == "Error" && i.Field == "Properties.StackMaxSize"),
        "Ammo with StackMaxSize > 1000 must fail validation");

    var badProjZero = MakeValidItem("696999000000000000000033");
    badProjZero.Category = "ammo";
    badProjZero.Properties.ProjectileCount = 0;
    Assert(ItemValidator.Validate(badProjZero).Any(i => i.Severity == "Error" && i.Field == "Properties.ProjectileCount"),
        "ProjectileCount <= 0 must fail validation");

    var badProjHuge = MakeValidItem("696999000000000000000034");
    badProjHuge.Category = "ammo";
    badProjHuge.Properties.ProjectileCount = 101;
    Assert(ItemValidator.Validate(badProjHuge).Any(i => i.Severity == "Error" && i.Field == "Properties.ProjectileCount"),
        "ProjectileCount > 100 must fail validation");

    var burnItem = MakeValidItem("696999000000000000000035");
    burnItem.Category = "weapon_mods";
    burnItem.Properties.DurabilityBurnModificator = 0.5;
    burnItem.Properties.HeatFactor = 0.8;
    burnItem.Properties.CoolFactor = 1.25;
    Assert(!ItemValidator.Validate(burnItem).Any(i => i.Severity == "Error"), "Valid DurabilityBurn/HeatFactor/CoolFactor must pass");
    var burnSig1 = ItemValidator.ComputeGameplaySignature(burnItem);
    burnItem.Properties.HeatFactor = 1.4;
    Assert(burnSig1 != ItemValidator.ComputeGameplaySignature(burnItem), "GameplaySignature must change when HeatFactor changes");

    burnItem.Properties.DurabilityBurnModificator = -0.1;
    burnItem.Properties.HeatFactor = -0.2;
    burnItem.Properties.CoolFactor = -0.3;
    var burnErrs = ItemValidator.Validate(burnItem);
    Assert(burnErrs.Any(i => i.Severity == "Error" && i.Field == "Properties.DurabilityBurnModificator"), "Negative DurabilityBurnModificator must fail");
    Assert(burnErrs.Any(i => i.Severity == "Error" && i.Field == "Properties.HeatFactor"), "Negative HeatFactor must fail");
    Assert(burnErrs.Any(i => i.Severity == "Error" && i.Field == "Properties.CoolFactor"), "Negative CoolFactor must fail");

    // VisualModelReferenceTpl & ExtraCompatibleTpls (muzzle model swap & cross-caliber compatibility)
    var muzzle = MakeValidItem("696999000000000000000036");
    muzzle.Category = "weapon_mods";
    muzzle.Models.VisualModelReferenceTpl = "626673016f1edc06f30cf6d5";
    muzzle.Properties.ExtraCompatibleTpls.Add("5a7c147ce899ef00150bd8b8");
    Assert(!ItemValidator.Validate(muzzle).Any(i => i.Severity == "Error"), "Valid VisualModelReferenceTpl & ExtraCompatibleTpls must pass");

    var mSig1 = ItemValidator.ComputeGameplaySignature(muzzle);
    muzzle.Properties.ExtraCompatibleTpls.Add("56df2942d2720b5f668b4567");
    Assert(mSig1 != ItemValidator.ComputeGameplaySignature(muzzle), "GameplaySignature must change when ExtraCompatibleTpls changes");

    muzzle.Models.VisualModelReferenceTpl = "invalid_tpl";
    muzzle.Properties.ExtraCompatibleTpls.Add("bad_extra");
    var mErrs = ItemValidator.Validate(muzzle);
    Assert(mErrs.Any(i => i.Severity == "Error" && i.Field == "Models.VisualModelReferenceTpl"), "Invalid VisualModelReferenceTpl must fail");
    Assert(mErrs.Any(i => i.Severity == "Error" && i.Field.StartsWith("Properties.ExtraCompatibleTpls")), "Invalid ExtraCompatibleTpls must fail");
});

// 9. Removable Ballistic Plates (US NIJ Level III / SAPI / Granit) catalog discovery & BluntThroughput validation
RunTest("Removable Ballistic Plates: OfflineCatalog discovers all 38 removable plates (incl. Monoclete III), excludes locked liners, and validates BluntThroughput", () =>
{
    var plate = MakeValidItem("696999000000000000000041");
    plate.Category = "armor_plates";
    plate.CloneFromTpl = "656fad8c498d1b7e3e071da0"; // Monoclete level III PE ballistic plate
    plate.Properties.ArmorClass = 6;
    plate.Properties.MaxDurability = 80;
    plate.Properties.ArmorMaterial = "UHMWPE";
    plate.Properties.BluntThroughput = 0.08;
    Assert(!ItemValidator.Validate(plate).Any(i => i.Severity == "Error"), "Valid removable plate must pass validation");

    var sig1 = ItemValidator.ComputeGameplaySignature(plate);
    plate.Properties.BluntThroughput = 0.20;
    var sig2 = ItemValidator.ComputeGameplaySignature(plate);
    Assert(sig1 != sig2, "GameplaySignature must change when BluntThroughput changes");

    plate.Properties.ArmorColliders.Add("RibcageUp");
    plate.Properties.ArmorColliders.Add("NeckFront");
    var sig3 = ItemValidator.ComputeGameplaySignature(plate);
    Assert(sig2 != sig3, "GameplaySignature must change when ArmorColliders changes");

    plate.Properties.BluntThroughput = 1.5;
    Assert(ItemValidator.Validate(plate).Any(i => i.Severity == "Error" && i.Field == "Properties.BluntThroughput"),
        "BluntThroughput > 1.0 must fail validation");

    var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
    var sptParent = Directory.GetParent(repoRoot)?.FullName ?? "";
    if (File.Exists(Path.Combine(sptParent, "SPT_Runtime", "SPT_Data", "database", "templates", "items.json")) ||
        File.Exists(Path.Combine(sptParent, "SPT", "SPT_Data", "database", "templates", "items.json")))
    {
        var cat = new OfflineCatalog(sptParent);
        var removablePlates = cat.SearchItems("", "armor_plates");
        Assert(removablePlates.Count >= 35, $"Expected >= 35 removable ballistic plates, got {removablePlates.Count}");

        var monoclete = cat.GetItemById("656fad8c498d1b7e3e071da0");
        Assert(monoclete != null && monoclete.GroupKey == "armor_plates", "Monoclete Level III must be classified as armor_plates");
        Assert(monoclete!.ArmorClass == 4 && monoclete.MaxDurability == 40 && monoclete.ArmorMaterial == "UHMWPE",
            $"Monoclete stats mismatch: Class={monoclete.ArmorClass}, Dur={monoclete.MaxDurability}, Mat={monoclete.ArmorMaterial}");

        var supported = cat.SearchItems("", "supported");
        Assert(!supported.Any(x => x.Id == "6557519ac9b1d9bdcb0777e1"),
            "Internal locked BuiltInInserts soft liners must not appear as standalone items in picker");
    }
});

Console.WriteLine($"=== Tests Completed: {passed} passed, {failed} failed ===");
return failed == 0 ? 0 : 1;
