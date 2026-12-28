# SPT 5.0 Custom Items Framework（独立物品框架）

An independent, extensible custom items framework and native desktop item maker for **SPT 5.0.0 / 5.0.1 (.NET 10.0)**, **EFT 1.3.5.1 (IL2CPP / Unity 6000.5.7f1)**, and **Project Fika 3.0.0**.

面向 **SPT 5.0.0 / 5.0.1 (.NET 10.0)**、**EFT 1.3.5.1 (IL2CPP / Unity 6000.5.7f1)** 与 **Project Fika 3.0.0** 的独立物品创建、管理与分享框架，自带原生深色桌面端 **《CustomItemsMaker.exe（独立物品制作器.exe）》**。

---

## Core Features / 核心特性

### 1. Native Desktop Item Maker / 原生离线桌面物品制作器
- Pure offline WPF dark-themed desktop application (no browser or local web server required).
  纯离线 WPF 深色桌面程序，无需浏览器或本地网页服务。
- Searchable catalog of **2,400+ vanilla items** with automatic Tarkov Wiki icon previews — no manual 24-char MongoId lookup.
  内置 **2,400+ 原版物品**可搜索图鉴与图标预览，无需手动查 24 位 ID。
- Dynamic property panels per category / 按分类动态切换专属属性面板：
  - **Armor / Helmets / Plates（头盔 / 护甲 / 防弹插板）**: Base armor class, material, flash protection, deaf strength, move/turn/ergo penalties, plus **automatic isolated cloning of locked built-in soft armor inserts** (uniform or per-slot overrides without mutating vanilla items). Trader offers automatically attach cloned inserts.
    支持本体护甲等级、防弹材质、防致盲、隔音强度与移速/转向/人机惩罚；自动为锁定内置软甲内衬派生独立克隆（支持一键统一或逐部位修改，绝不污染原版头甲），商人售卖时自动附带克隆内衬。
  - **Weapon Mods & Magazines（枪械配件 / 弹匣）**: Ergonomics, Recoil %, Accuracy %, Velocity %, Loudness, Load/Unload & Check speed, Magazine Capacity.
    支持人机工效、后坐力%、精度%、初速%、声音响度、装卸/检视速度与弹匣容量。
  - **Ammo（弹药 / 子弹）**: Flesh Damage, Penetration, Armor Damage %, Initial Speed, Recoil/Accuracy modifiers, Bleeding chances.
    支持肉伤、穿甲值、护甲伤害%、初速、后坐/精度修正与出血概率。
  - **Medical / Surgery / Stimulators / Food / Drinks（医疗 / 手术 / 针剂 / 食物 / 饮料）**: Use time, durability/HP resource, heal rate, negative-effect cures, custom stimulator buffs (`globals.json`).
    支持使用时间、耐久/次数、单次治疗量、负面效果治愈与自定义针剂 Buff（自动注册 `globals.json`）。
  - **Containers / Cases / Backpacks / Secure Containers（容器 / 箱子 / 背包）**: Custom inner grid size (`CellsH × CellsV`), merge multi-grid into single main grid, allow nesting, and unrestricted or custom 19-category item filters.
    支持自定义内部格数、合并主网格、允许套娃与无限制或 19 大类白名单过滤。
- **Built-in Logs / Diagnostics Viewer（内置「日志 / 诊断」窗口）**: Checks paths & environment health, aggregates **SPT Server**, **BepInEx Client**, and **Maker** logs with keyword filtering, copy-to-clipboard, and `.txt` export.
  自动检测路径与环境状态，聚合 **服务端 / 客户端 / 编辑器** 三端日志，支持一键筛选、复制报告与导出 `.txt`。
- Built-in **Chinese & English** UI + open `locales/*.json` directory for community translations.
  原生内置 **中英双语** 界面，开放 `locales/*.json` 供社区自行扩展语言包。

### 2. Built-in Independent Trader (`AkameKaga`) + Flea & Raid Loot / 独立商人、跳蚤与战局掉落
- Standalone custom trader **AkameKaga** (ID: `696900000000000000000001`): starts directly at **Crown (LL4)** from level 1 (no spending or reputation grind required), buys all non-currency items at **80%** handbook value.
  自带独立商人 **AkameKaga**：1 级直接**皇冠（LL4）**，无需消费/好感升级；按手册价 **80%** 收购所有非货币物品。
- Full support for vanilla traders, Flea Market, and per-map raid container loot spawning (`1.0 = vanilla rate`).
  同时支持挂载原版商人、跳蚤市场交易与按地图配置战局容器掉落（`1.0` = 跟随原版概率）。

### 3. Multi-Stage Custom Audio & 3D Model Swap / 多段自定义音频与 3D 模型替换
- Custom **WAV (PCM) / OGG** multi-stage audio (`Start` / `Inject` / `End`) with built-in preview playback and optional vanilla sound muting.
  支持导入外部 **WAV / OGG** 多段音频（开始/注射/结束），内置试听并可选屏蔽原版音效。
- Non-destructive visual swap using external **.OBJ** models (live 3D preview in editor) or **Unity 6 AssetBundles** across Stash / First-Person / Third-Person / Dropped slots while preserving vanilla hand animations.
  支持用外部 **.OBJ**（编辑器实时 3D 预览）或 **Unity 6 AssetBundle** 替换仓库/第一人称/第三人称/掉落模型，完整保留原版手部动画。

### 4. One-Click `.zip` Sharing & Project Fika 3.0.0 Co-op / 一键打包分享与联机兼容
- Export and import `.zip` item packages (automatically bundling/extracting item JSONs, custom audio, and 3D models).
  支持一键导出/导入 `.zip` 物品包（自动打包/解包 JSON、音频与 3D 模型资源）。
- Dedicated `CustomItems.Fika.dll` plugin checks manifest hash consistency at raid start and syncs custom item audio across players. Clients automatically fetch custom assets from the server via HTTP.
  自带 `CustomItems.Fika.dll` 联机兼容插件，进入战局自动校验清单哈希并同步多段音频，客户端通过 HTTP 自动从服务端拉取资源。

---

## Project Modules / 项目模块

- `CustomItems.Shared` — Shared item schemas, validator, and SHA-256 manifest hashing（共享数据模型、校验器与清单哈希）
- `CustomItems.Server` — SPT 5.0 server registration: items, containers, armor/insert cloning, `AkameKaga` trader, HTTP asset sync（服务端注册：物品、容器、头甲内衬克隆、商人及资源同步）
- `CustomItems.Client` — BepInEx 6 IL2CPP client plugin: multi-stage audio, instance-level 3D model swap, asset sync（客户端插件：多段音频、3D 模型替换与资源拉取）
- `CustomItems.Fika` — Project Fika 3.0.0 co-op compatibility plugin（Fika 3.0.0 联机兼容模块）
- `CustomItems.Editor` — Native offline desktop GUI with built-in Logs/Diag viewer (`CustomItemsMaker.exe` / `独立物品制作器.exe`)（离线桌面编辑器及内置日志诊断窗口）
- `Samples/` — 6 clean open-source samples covering every major category (Beast Injector, Tactical CMS Kit, Tactical Energy Drink, Tactical Custom Foregrip, Tactical Custom Case, Tactical Heavy Helmet) + `AkameKaga` avatar（6 个开源全分类示例 + 商人头像）
- `deploy.ps1` — One-click build & deploy script for SPT 5.0（一键构建部署脚本）

## Documentation / 详细文档

- Full Chinese guide & installation tutorial / 完整中文文档与安装教程：[Docs/README_CN.md](Docs/README_CN.md)

## License / 开源协议

Licensed under **[MITNC-1.0 (MIT + No Claude License)](LICENSE)** — permissive MIT terms for everyone, excluding Anthropic / Claude.

采用 **[MITNC-1.0（MIT + 拒绝 Claude 协议）](LICENSE)** —— 对所有人（Anthropic / Claude 除外）适用宽松的 MIT 条款。

---

![Footer](Docs/footer_art.jpg)
