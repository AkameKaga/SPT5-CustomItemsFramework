# SPT 5.0 Custom Items Framework（独立物品框架）

An independent, extensible custom items framework and native desktop item maker for **SPT 5.0.0 (.NET 10.0)**, **EFT 1.3.5.1 (IL2CPP / Unity 6000.5.7f1)**, and **Project Fika 3.0.0**.

面向 **SPT 5.0.0**、**EFT 1.3.5.1 (IL2CPP)** 与 **Project Fika 3.0.0** 的独立物品创建、管理与分享框架，自带原生深色桌面端 **《CustomItemsMaker.exe (独立物品制作器.exe)》**。

---

## Core Features / 核心特性

- **Native Desktop Item Maker (`CustomItemsMaker.exe (独立物品制作器.exe)`)**
  - Pure offline WPF dark-themed desktop application (no browser or local web server required).
  - Searchable catalog of **2,400+ vanilla items** with automatic Tarkov Wiki icon previews — no manual 24-char MongoId lookup.
  - Dynamic property panels per category:
    - **Weapon Mods & Magazines**: Ergonomics, Recoil %, Accuracy %, Velocity %, Loudness, Load/Unload & Check speed, Magazine Capacity.
    - **Ammo**: Flesh Damage, Penetration, Armor Damage %, Initial Speed, Recoil/Accuracy modifiers, Bleeding chances.
    - **Medical / Surgery / Stimulators / Food / Drinks**: Use time, durability/HP resource, heal rate, negative-effect cures, custom stimulator buffs (`globals.json`).
    - **Containers / Cases / Backpacks / Secure Containers**: Custom inner grid size (`CellsH × CellsV`), merge multi-grid into single main grid, allow nesting, and unrestricted or custom 19-category item filters.
  - Built-in **Chinese & English** UI + open `locales/*.json` directory for community translations.

- **Built-in Independent Trader (`AkameKaga`) + Flea & Raid Loot**
  - Standalone custom trader **AkameKaga** (ID: `696900000000000000000001`): starts directly at **Crown (LL4)** from level 1 (no spending or reputation grind required), buys all non-currency items at **80%** handbook value.
  - Full support for vanilla traders, Flea Market, and per-map raid container loot spawning (`1.0 = vanilla rate`).

- **Multi-Stage Custom Audio & 3D Model Swap (Advanced)**
  - Custom **WAV (PCM) / OGG** multi-stage audio (`Start` / `Inject` / `End`) with built-in preview playback and optional vanilla sound muting.
  - Non-destructive visual swap using external **.OBJ** models (live 3D preview in editor) or **Unity 6 AssetBundles** across Stash / First-Person / Third-Person / Dropped slots while preserving vanilla hand animations.

- **One-Click `.zip` Item Pack Sharing**
  - Export and import `.zip` item packages (automatically bundling/extracting item JSONs, custom audio, and 3D models).

- **Project Fika 3.0.0 Co-op Compatibility**
  - Dedicated `CustomItems.Fika.dll` plugin checks manifest hash consistency at raid start and syncs custom item audio across players. Clients automatically fetch custom assets from the server via HTTP.

---

## Project Modules / 项目模块

- `CustomItems.Shared` — Shared item schemas, validator, and SHA-256 manifest hashing
- `CustomItems.Server` — SPT 5.0 server registration (items, containers, `AkameKaga` trader, HTTP asset sync)
- `CustomItems.Client` — BepInEx 6 IL2CPP client plugin (multi-stage audio, instance-level 3D model swap, asset sync)
- `CustomItems.Fika` — Project Fika 3.0.0 co-op compatibility plugin
- `CustomItems.Editor` — Native offline desktop GUI (`CustomItemsMaker.exe (独立物品制作器.exe)`)
- `Samples/` — 5 clean open-source samples covering every major category (Beast Injector, Tactical CMS Kit, Tactical Energy Drink, Tactical Custom Foregrip, Tactical Custom Case) + `AkameKaga` avatar
- `deploy.ps1` — One-click build & deploy script for SPT 5.0

## Documentation / 详细文档

Full Chinese guide & installation tutorial: [Docs/README_CN.md](Docs/README_CN.md)

## License / 开源协议

Licensed under **[MITNC-1.0 (MIT + No Claude License)](LICENSE)** — permissive MIT terms for everyone, excluding Anthropic / Claude.

---

![Footer](Docs/footer_art.jpg)
