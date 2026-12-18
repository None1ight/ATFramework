# 工程目录与资源分层

本文说明仓库的顶层目录组织、`Assets` 内部的资源分层规则、全部 `.asmdef` 程序集边界，以及新增文件和资源时的放置约定。

## 仓库顶层结构

```text
ATFramework/
├── Assets/                  Unity 工程内容根目录（按 BasePack / Load / unPack 分层）
├── Content/                 策划配置权威源（LuBan Schema 与 12 张 Excel 配置表）
│   └── Battle/
│       ├── Data/            *.xlsx 设计师工作簿
│       ├── Schemas/         battle.xml 表结构定义
│       └── luban.conf       LuBan 导出配置
├── Tests/
│   └── Standalone/          11 个脱离 Unity 运行的纯 C# 独立测试工程（.NET 9）
├── Tools/
│   ├── BattleContent/       LuBan 4.5.0 导表、校验、Actor 写表桥与锁定工具链
│   ├── BattlePerformance/   macOS 原生 GC.Alloc 采集插件源码与构建脚本
│   └── CodeStyle/           基于 Roslyn 的自有 C# 排版与中文注释检查工具（.NET 10）
├── Packages/                Unity UPM 包清单与锁文件
├── ProjectSettings/         Unity 全局项目设置（含 Input、URP、HybridCLR、Build Settings）
├── docs/                    现行架构文档、各模块开发指南与 archive/ 历史归档
├── AGENTS.md                项目代码风格、架构边界与 Git 提交约定
└── README.md                项目入口与文档导航
```

`Library/`、`Temp/`、`Logs/`、`Builds/` 和本地 IDE 配置均已由 `.gitignore` 忽略。

## `Assets/` 内部目录结构

`Assets` 内部按资源的生命周期与加载阶段分为 `BasePack`、`Load`、`unPack` 三层，再保留 QFramework 工具约定的 `QFrameworkData` 目录：

```text
Assets/
├── BasePack/                        基础包资源（启动必需的场景与核心配置）
│   ├── Scene/
│   │   ├── SampleScene.unity        最小应用启动入口场景
│   │   ├── ATBattleDemo.unity       可玩 Demo：森林营地
│   │   ├── ATTownDemo.unity         可玩 Demo：琥珀小镇
│   │   └── ATRuinsDemo.unity        可玩 Demo：回声遗迹
│   └── Configs/
│       ├── Actors/                  ActorPresentations.asset（表现 ID → Prefab 映射）
│       ├── Input/                   InputSystem_Actions.inputactions
│       └── Rendering/               URP 管线资产、Renderer 与全局 Volume Profile
│
├── Load/                            发布资源（后续按关卡/模块打包与按需加载的内容）
│   ├── Characters/PrincessConnect/  9 名 Spine 角色骨骼、图集、动作映射与 Prefab
│   ├── Configs/Battle/              Demo 战斗配置（ATBattleDemo.asset）与共用材质
│   ├── Environments/
│   │   ├── KenneyNature/            森林原型模型、共享空地布景与 3C 渲染配置
│   │   └── Regions/                 森林/小镇/遗迹区域配置、布景 Prefab、光照与景深资产
│   ├── Prefabs/Battle/              BattleDemoPanel.prefab 等战斗 UI 预制体
│   └── Textures/Battle/             战斗 HUD 头像等贴图
│
├── unPack/                          开发期源码、编辑器、测试、预览场景与第三方库
│   ├── Script/                      运行时 C# 代码（按职责分目录与独立 .asmdef）
│   │   ├── Actors/                  纯 C# 通用角色模板、实例与控制租约
│   │   ├── Application/             QF 应用模型/命令，以及 Battle 会话接口、PartyState、RunState
│   │   ├── Battle/                  纯 C# 战斗核心（World、Components、Attributes、Buffs、Effects、Random）
│   │   ├── BattleContent/           C# 样例内容、LuBan 运行库、生成代码/二进制与冻结加载器
│   │   ├── HotUpdate/               独立热更新业务程序集（GameEntry、BattleSessionSystem）
│   │   ├── Presentation/            Animancer + Spine 播放驱动与探索 3C 表现组件
│   │   └── Unity/                   启动入口、导航空间、Actor 宿主、Demo 流程与 UI 面板
│   ├── Editor/                      编辑器扩展（HybridCLR、Actor 工作台、Demo/美术生成器、开发工具）
│   ├── Plugins/                     原生插件产物（如 macOS arm64 分配采集动态库）
│   ├── Scene/                       仅限开发期使用的预览场景（森林预览、角色九宫格预览）
│   ├── Tests/                       Unity EditMode 与 PlayMode 自动化测试程序集
│   └── ThirdParty/                  随仓库管理的第三方源码与许可证（QFramework、Animancer、DOTween、Spine36、SpineURPShaders）
│
└── QFrameworkData/                  QFramework 工具约定目录（CodeGenKit / UIKit 生成配置）
```

> 注意：`unPack` 只是人工约定目录，不是 Unity 的内置排除目录。凡是被 Build Settings 场景直接引用的资源，或位于任意 `Resources/` 子目录内的资产（例如 `BattleContent/Generated/Resources/BattleContent/` 和 QF 内置的 `Resources/UIRoot.prefab`），依然会被打进 Player。后续接入 AssetBundle 时，应以显式扫描和依赖审计为准，不能仅靠父目录名判断包体内容。

## 程序集清单

代码编译边界由 `.asmdef` 控制，与资源目录分层相互独立。

### 运行时程序集

| 程序集 | 目录 | 职责与核心约束 |
|---|---|---|
| `ATFramework.Battle.Core` | `unPack/Script/Battle` | 纯 C# 战斗核心，零外部依赖 |
| `ATFramework.Actors.Core` | `unPack/Script/Actors` | 纯 C# Actor 模板、实例注册与控制租约，零外部依赖 |
| `ATFramework.Battle.Content` | `unPack/Script/BattleContent` | C# 编写的 Demo 固定定义、F 局面和扩展样例，仅依赖 `Battle.Core` |
| `ATFramework.Battle.Content.LubanRuntime` | `unPack/Script/BattleContent/LubanRuntime` | 与 LuBan 4.5.0 匹配的 `ByteBuf` / `BeanBase`（启用 `unsafe`） |
| `ATFramework.Battle.Content.LubanGenerated` | `unPack/Script/BattleContent/Generated` | LuBan 自动生成的表结构、Bean 与坐标常量，禁止手改 |
| `ATFramework.Battle.Content.Luban` | `unPack/Script/BattleContent/Luban` | 加载二进制、校验哈希并冻结为 `BattleFrozenContent` 与 `ActorCatalog` |
| `ATFramework.Application` | `unPack/Script/Application` | QF 应用模型/命令/事件、会话接口、`PartyState`、`RunState`；不直接引用 `UnityEngine` |
| `ATFramework.HotUpdate` | `unPack/Script/HotUpdate` | 独立业务热更程序集（`autoReferenced=false`），含 `GameEntry` 与 `BattleSessionSystem` |
| `ATFramework.Presentation` | `unPack/Script/Presentation` | Animancer + Spine 驱动、角色受光/景深与探索 3C；不依赖战斗核心和 QF |
| `ATFramework.Unity` | `unPack/Script/Unity` | 自动启动、反射入口、NavMesh 空间适配、Actor 宿主、Demo 控制器与 UI |

### 编辑器程序集

| 程序集 | 目录 | 职责 |
|---|---|---|
| `ATFramework.Editor` | `unPack/Editor` | Hot Reload 编辑器适配、HybridCLR 预接入菜单 |
| `ATFramework.Actors.Editor` | `unPack/Editor/Actors` | Actor 可视化配置工作台与 Prefab 隔离预览 |
| `ATFramework.BattleDemo.Editor` | `unPack/Editor/Battle` | Demo 场景/面板/区域生成器与独立 Player 构建入口 |
| `ATFramework.DevelopmentTools.Editor` | `unPack/Editor/DevelopmentTools` | 资源引用查看器、目录外部依赖检查、DOTween 导入配置 |
| `ATFramework.EnvironmentImport.Editor` | `unPack/Editor/Environment` | Kenney 森林素材与共享林地布景生成器 |
| `ATFramework.CharacterImport.Editor` | `unPack/Editor/PrincessConnect` | Spine 角色资产生成与动作验证图采集 |

## 新增内容放置约定

- **启动必需场景、首屏配置、全局渲染/输入资产**：放在 `Assets/BasePack/`。
- **角色、场景、技能特效、UI Prefab、音频等发布内容**：放在 `Assets/Load/` 下对应模块子目录。
- **配置表源数据**：放在 `Content/Battle/Data/`，修改后通过 `Tools/BattleContent/export.sh` 导出，不要直接编辑 `Generated/` 下的生成物。
- **开发期预览场景、临时测试素材、编辑器工具、自动测试**：放在 `Assets/unPack/` 对应目录。
- **跨基础包与热更层的公共契约**：放在 `ATFramework.Application` 或 `ATFramework.Battle.Core`，禁止让 `ATFramework.Unity` 直接引用 `ATFramework.HotUpdate`。
- **移动或重命名 Unity 资产**：始终连同 `.meta` 一起移动以保持 GUID，并同步排查编辑器生成器中的路径引用。

QFramework 的 CodeGenKit 和 UIKit 输出路径已预设为脚本输出到 `Assets/unPack/Script/HotUpdate/View`（或 `UI`），Prefab 输出到 `Assets/Load/Prefabs`（或 `UI`）。
