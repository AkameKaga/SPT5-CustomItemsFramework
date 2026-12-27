# Custom Items Framework — SPT 5.0 独立物品框架（兼容 Project Fika 3.0）

**版本**：1.0.0  
**适配环境**：SPT 5.0.0 (.NET 10.0) / EFT 1.3.5.1 (IL2CPP, Unity 6000.5.7f1) / BepInXDX 6 / Project Fika 3.0.0

---

## 一、项目结构与安装说明

### 1. 源码目录（独立存放，不污染游戏目录）
`F:\TaskForce141\SPT5.0\CustomItemsFramework_Dev\`
- `CustomItems.Shared`：共享数据结构、配置版本、校验与哈希模块
- `CustomItems.Server`：SPT 5.0 服务端注册、商人/掉落注入与内置中文 Web 管理控制台
- `CustomItems.Client`：BepInXDX 6 IL2CPP 客户端（图标、多阶段音效、原版动画复用与实例级模型替换）
- `CustomItems.Fika`：Project Fika 3.0 独立联机兼容插件（单人模式无需安装即可独立运行）
- `Samples\`：3 个内置示例独立物品、PNG 图标、WAV 音效与 3D OBJ 注射器模型
- `deploy.ps1`：一键编译并部署脚本（保留用户已创建的 `items/` 与 `assets/` 数据）

### 2. 已部署的 Mod 安装路径
- **服务端 Mod**：`F:\TaskForce141\SPT5.0\SPT_Runtime\user\mods\CustomItemsFramework\`
  - `CustomItems.Server.dll` / `CustomItems.Shared.dll`
  - `wwwroot\index.html`（内置中文 Web 管理控制台）
  - `config\categories.json`（可扩展物品分类）
  - `items\<分类>\<24位ID>.json`（每个独立物品单独保存）
  - `assets\icons\`、`assets\audio\`、`assets\models\`、`assets\textures\`
  - `backups\`（修改/删除自动备份）
- **客户端插件**：`F:\TaskForce141\SPT5.0\BepInEx\plugins\CustomItemsFramework\`
  - `CustomItems.Client.dll` / `CustomItems.Shared.dll`
  - `CustomItems.Fika.dll`（仅安装 Fika 时自动加载；纯单人可删可留）

---

## 二、中文使用说明

1. 启动 SPT 5.0 服务端（`SPT_Runtime\SPT.Server.exe`），确认控制台输出：
   `[CustomItems] Custom Items Framework 已加载：成功注册 3/3 个独立物品。管理界面：https://localhost:6969/custom-items/`
2. 在浏览器打开 **`https://localhost:6969/custom-items/`**（如提示自签名证书，点击“高级 → 继续访问”即可）。
3. 首次安装已自带 **3 个开箱即用的示例独立物品**（均可在 Therapist 1 级商人处购买测试）：
   - **战地高级手术包 (示例)**：克隆原版 CMS，6 次使用、10 秒手术、独立图标、复用原版手术动画。
   - **特勤战术肾上腺素注射器 (示例)**：克隆原版吗啡，复用原版扎针动画 + **自定义 3D `.obj` 注射器模型** + **自定义两阶段 WAV 音效** + **自定义回血/体力 Buff** + 独立图标。
   - **特勤高能补给饮品 (示例)**：克隆原版水瓶，同时恢复能量与水分，独立图标。
4. 在 Web 控制台新增、编辑或删除物品后，点击 **保存配置**，然后 **重启 SPT 服务端** 并进入游戏即可生效。

---

## 三、物品创建教程

1. 打开 `https://localhost:6969/custom-items/`，点击左上角 **+ 新建物品**。
2. **A. 基础信息**：
   - 点击 **生成 ID** 获得唯一 24 位 MongoId；
   - 点击 **搜索原版** 选择克隆源（如手术包选 `CMS`，注射器选 `Morphine`，急救包选 `AFAK`，饮料选 `Water`）；
   - 填写中英文名称、简称、描述，并可上传自定义 PNG/JPG 图标。
3. **B. 物品属性**：按物品类型填写重量、尺寸、价格、使用时间、最大耐久/使用次数等（留空字段自动沿用克隆源默认值）。
4. **C. 使用效果**：
   - 勾选 **覆盖克隆源效果** 后可自由配置能量/水分增减与 8 种负面状态治疗；
   - 注射器可直接下拉选择原版 `StimulatorBuffs` 组，或点击 **+ 添加自定义 Buff** 动态创建专属 Buff 组。
5. **D. 动画与模型**：选择原版动画参考物品，按需配置四槽位自定义模型（详见第四节）。
6. **E. 独立音效**：选择 `Vanilla` / `Custom` / `Silent`，上传 `.wav`/`.ogg` 音频并绑定到 `Start` / `Action` / `End` 阶段，可在界面直接试听。
7. **F. 商人及获取**：添加原版商人出售条目（忠诚等级、价格、货币、库存、限购、解锁任务）、跳蚤市场权限与战局容器生成权重。
8. 点击 **保存配置**（系统会自动校验 ID 冲突与缺失资源，并自动备份旧配置），重启服务端即可在游戏内购买并使用。

---

## 四、自定义模型制作及导入教程（原版动画复用方案）

本框架核心设计为：**完整保留 EFT 原版手部动作、使用动画与动画事件，仅在运行时以实例级方式替换物体视觉模型，绝不污染原版物品。**

### 1. 支持的模型格式
- **方式 A（推荐，最简单）：Wavefront `.obj` + `.png` 贴图**
  - 客户端内置纯 C# OBJ 解析器，自动绑定 EFT Unity 6 存活的标准 PBR Shader（避免紫红材质），支持 Web 控制台实时 3D 预览。
  - **Blender 导出规范**：
    1. 单位设为米（Meters），例如注射器总长度约 `0.14m`；
    2. 物体原点（Origin）置于握持中心；
    3. 导出 `.obj` 时勾选 **Triangulate Faces（三角化面）**、**Write Normals**、**Write UVs**；
    4. 若源文件为 `.fbx`，请在 Blender 中导入 `.fbx` 后再导出为 `.obj` 与 `.png` 贴图（EFT IL2CPP 运行时不支持直接加载专有二进制 `.fbx`）。
- **方式 B（高级）：Unity 6 (`6000.5.7f1`) AssetBundle (`.bundle`)**
  - 在 Unity 6000.5.7f1 中将模型制作成 Prefab 并打包为 Windows x64 AssetBundle，上传至 `assets/models/`，来源选择 `AssetBundle`。

### 2. 四槽位独立替换与挂点说明
- **第一人称手持模型 (`FirstPersonModel`)**：角色使用物品时（`Player.MedsController`）替换手中所持物体，手部与手臂网格自动保留，自定义模型挂载至原版物体动画骨骼并随原版动画移动。
- **第三人称手持模型 (`ThirdPersonModel`)**：留空时自动复用第一人称模型。
- **仓库预览模型 (`StashModel`)**：在仓库/商人检视窗口（`WeaponPreview`）中显示的 3D 模型。
- **地面掉落模型 (`DroppedModel`)**：丢弃到地面或战局刷出（`LootItem`）时显示的模型，留空时自动复用仓库模型。
- **位置/旋转/缩放微调**：若模型在手中方向或大小略有偏差，直接在 Web 控制台调整 `PositionOffset`、`RotationOffset`、`Scale`（或指定 `AttachBoneName` 挂点骨骼名），保存后重启客户端即可看到效果。

---

## 五、音效制作及导入教程

- **支持格式**：
  - **`.wav`（强烈推荐）**：PCM 16-bit / 24-bit / 32-bit 或 32-bit Float，44100 Hz，单声道或立体声（客户端内置纯 C# 解码器，Unity 6 IL2CPP 下 100% 稳定）。
  - **`.ogg`**：Ogg Vorbis 编码（通过 UnityWebRequestMultimedia 加载）。
- **多阶段触发时机**：
  - `Start`：开始拿出并使用物品时触发（`MedsController.Spawn`）。
  - `Action`：执行注射/治疗核心动作时触发（`IEventsConsumerOnThirdAction`）。
  - `End`：动作完成收起物品时触发（`OnOutUse`）。
- **中断保护**：当玩家取消使用、切枪或死亡时，尚未播放的延迟音效会立即取消，正在播放的音频会立即停止，绝不残留。

---

## 六、Project Fika 3.0 联机安装与兼容说明

### 1. 安装要求
- **SPT 服务端**：安装 `user/mods/CustomItemsFramework/`。
- **主机（Host / Headless）与所有联机客户端**：安装 `BepInEx/plugins/CustomItemsFramework/`（含 `CustomItems.Client.dll`、`CustomItems.Shared.dll`、`CustomItems.Fika.dll`）。
- **资源同步**：无需手动给每位玩家拷贝图片、音频和模型文件！所有连接到同一 SPT 服务器的客户端启动时会自动通过 `/custom-items/api/manifest` 按 SHA-256 增量下载最新资源到本地 `cache/`。

### 2. 联机职责划分与安全保证
| 职责 | 权威方 | 说明 |
|---|---|---|
| 物品模板、治疗/恢复/Buff 效果、耐久扣除、拾取/丢弃/转移、战局结算存档 | **SPT 服务端 + FikaServer（原生权威）** | 复用 EFT 原生 `InventoryController.Execute` 与 `HealthController`，杜绝重复治疗、重复扣耐久或物品复制。 |
| 图标渲染、第一/第三人称与掉落模型替换 | **各客户端本地** | 根据同步的 `ClientManifest` 与缓存资源按 `TemplateId` 执行，Headless 端自动跳过音频渲染。 |
| 自定义多阶段音效联机传播 | **CustomItems.Fika (`CustomItemAudioPacket`)** | 通过 `INetSerializable` + `broadcast: true` 同步至其他玩家，在对应 `FikaPlayer` 坐标播放 3D 空间音效，取消时同步停止。 |
| 配置一致性校验 | **CustomItems.Fika (`ManifestHashPacket`)** | 进入战局时校验客户端与主机的 `ManifestHash`，若配置不一致立即在日志告警提示。 |

---

## 七、已知限制清单（如实说明）

1. **新增/删除物品模板需重启 SPT 服务端**：SPT 5.0 在启动期构建物品数据库与商人列表，Web 控制台保存后会立即写入 JSON 并自动备份，但新增/删除模板或修改服务端属性需重启服务端后生效。
2. **原生 `.fbx` 不可运行时直接解析**：Unity 6 IL2CPP 客户端无法直接加载 `.fbx`，需先在 Blender 中导出为 `.obj`+`.png` 或打包为 Unity 6 AssetBundle。
3. **复杂骨骼蒙皮动画（如自定义开合盖子动画）**：`.obj` 为静态刚体网格，挂载到原版物体主骨骼后可完整跟随原版手部移动/扎针/晃动，但若需要物体自身多部件相对运动（例如自定义盒盖独立翻开），需制作匹配原版骨骼层级的 Unity 6 AssetBundle Prefab。
4. **Fika 远端玩家模型替换覆盖范围**：本版本已挂接 `Player.MedsController`（含本地第一人称与基于 `Player` 的第三人称控制器）、`LootItem` 与 `WeaponPreview`；若 Fika 对远端玩家使用独立的 `ObservedPlayerMedsController` 视觉路径，可在后续版本中进一步针对 `ObservedPlayerMedsController` 补充独立视觉挂点测试。
5. **删除已有存档中存在的物品**：删除前 Web 界面会弹出明确警告；若存档仍持有已删除的物品 ID，可能导致存档加载异常，建议优先使用“禁用”开关或在游戏内先出售/丢弃。
6. **实机联机运行验证**：本项目所有 4 个模块（Shared / Server / Client / Fika）已针对本机 SPT 5.0.0 + EFT 1.3.5.1 IL2CPP + Fika 3.0.0 真实程序集完成 0 错误 0 警告编译并部署，但尚未启动游戏进程进行实战进图与 Fika 多人实测——请按上述步骤启动服务端与客户端进行首次实机验收。
