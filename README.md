# SPT 5.0 Custom Items Framework

**English** | [简体中文](README_CN.md)

An independent, extensible custom items framework and native desktop item maker for **SPT 5.0.0 / 5.0.1 (.NET 10.0)**, **EFT 1.3.5.1 (IL2CPP / Unity 6000.5.7f1)**, and **Project Fika 3.0.0**.

---

## Core Features

### 1. Native Desktop Item Maker (`CustomItemsMaker.exe`)
- Pure offline WPF dark-themed desktop application (no browser or local web server required).
- Searchable catalog of **2,400+ vanilla items** with automatic Tarkov Wiki icon previews — no manual 24-char MongoId lookup.
- Dynamic property panels per category:
  - **Armor / Helmets / Plates**: Base armor class, material, flash protection, deaf strength, move/turn/ergo penalties, plus **automatic isolated cloning of locked built-in soft armor inserts** (uniform or per-slot overrides without mutating vanilla items). Trader offers automatically attach cloned inserts.
  - **Weapon Mods & Magazines**: Ergonomics, Recoil %, Accuracy %, Velocity %, Loudness, Load/Unload & Check speed, Magazine Capacity.
  - **Ammo**: Flesh Damage, Penetration, Armor Damage %, Initial Speed, Recoil/Accuracy modifiers, Bleeding chances.
  - **Medical / Surgery / Stimulators / Food / Drinks**: Use time, durability/HP resource, heal rate, negative-effect cures, custom stimulator buffs (`globals.json`).
  - **Containers / Cases / Backpacks / Secure Containers**: Custom inner grid size (`CellsH × CellsV`), merge multi-grid into single main grid, allow nesting, and unrestricted or custom 19-category item filters.
- **Built-in Logs / Diagnostics Viewer**: Checks paths & environment health, aggregates **SPT Server**, **BepInEx Client**, and **Maker** logs with keyword filtering, copy-to-clipboard, and `.txt` export.
- Built-in **English & Chinese** UI + open `locales/*.json` directory for community translations.

### 2. Built-in Independent Trader (`AkameKaga`) + Flea & Raid Loot
- Standalone custom trader **AkameKaga** (ID: `696900000000000000000001`): starts directly at **Crown (LL4)** from level 1 (no spending or reputation grind required), buys all non-currency items at **80%** handbook value.
- Full support for vanilla traders, Flea Market, and per-map raid container loot spawning (`1.0 = vanilla rate`).

### 3. Multi-Stage Custom Audio & 3D Model Swap
- Custom **WAV (PCM) / OGG** multi-stage audio (`Start` / `Inject` / `End`) with built-in preview playback and optional vanilla sound muting.
- Non-destructive visual swap using external **.OBJ** models (live 3D preview in editor) or **Unity 6 AssetBundles** across Stash / First-Person / Third-Person / Dropped slots while preserving vanilla hand animations.

### 4. One-Click `.zip` Sharing & Project Fika 3.0.0 Co-op
- Export and import `.zip` item packages (automatically bundling/extracting item JSONs, custom audio, and 3D models).
- Dedicated `CustomItems.Fika.dll` plugin checks manifest hash consistency at raid start and syncs custom item audio across players. Clients automatically fetch custom assets from the server via HTTP.

---

## Project Modules

- `CustomItems.Shared` — Shared item schemas, validator, and SHA-256 manifest hashing
- `CustomItems.Server` — SPT 5.0 server registration (items, containers, armor/insert cloning, `AkameKaga` trader, HTTP asset sync)
- `CustomItems.Client` — BepInEx 6 IL2CPP client plugin (multi-stage audio, instance-level 3D model swap, asset sync)
- `CustomItems.Fika` — Project Fika 3.0.0 co-op compatibility plugin
- `CustomItems.Editor` — Native offline desktop GUI with built-in Logs / Diagnostics viewer (`CustomItemsMaker.exe`)
- `Samples/` — 6 clean open-source samples covering every major category (Beast Injector, Tactical CMS Kit, Tactical Energy Drink, Tactical Custom Foregrip, Tactical Custom Case, Tactical Heavy Helmet) + `AkameKaga` avatar
- `deploy.ps1` — One-click build & deploy script for SPT 5.0

## Documentation

- Chinese documentation & installation guide: [README_CN.md](README_CN.md) (detailed guide: [Docs/README_CN.md](Docs/README_CN.md))

## License

Licensed under **[MITNC-1.0 (MIT + No Claude License)](LICENSE)** — permissive MIT terms for everyone, excluding Anthropic / Claude.

---

![Footer](Docs/footer_art.jpg)
