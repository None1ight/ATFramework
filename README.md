# ATFramework

一个面向 Unity 的**连续空间 + 抽象时间线（默认 AT 制，可扩展大回合 / 阵营 / 同步制）**回合制战术战斗框架，附带可运行的三图探索与原地 2v2 战斗 Demo。

项目的核心思路很直接：**战斗规则与表现彻底解耦**。整套战斗内核（`ATFramework.Battle.Core`）是纯 C# 实现，不依赖 Unity、QFramework 或任何渲染/动画组件，可以直接用 `dotnet` 跑单元测试；Unity 侧只负责输入、导航查询、Spine 动画播放和 UI 展示。

## 目前已经做了什么

- **纯 C# 战斗核心**：支持连续坐标走位、可插拔的抽象时间线调度（内置 `AtSchedulePolicy` 与 `RoundSchedulePolicy`，覆盖单人轮动、阵营连续行动与同步盲选三种窗口模式及双轨寿命）、宿主参数化的纯行为 Effect 管线、精确属性计算（整数定点数 + 依赖图）、统一 Buff 生命周期与叠层、条件倍率（ContextRule）、事件反应链（ReactionRule）、确定性随机流（PCG32）以及副本事务回滚。
- **跨战斗 Run 与队伍管理**：通过 `RunState` 管理一轮游戏中的遗物成长、多场遭遇与失败重试，通过 `PartyState` 维护跨战斗的队伍 HP/EP 并在胜利时做单次校验写回。
- **LuBan v2 配置管线**：11 张 Excel 配置表覆盖角色档案、技能、Buff、属性修改器、条件/反应规则、遗物和遭遇（数值参数归属宿主、支持内联属性修饰），由 LuBan 4.5.0 跨平台（macOS/Linux `export.sh` 与 Windows `export.ps1`）导出 C# 与二进制字节，启动时校验 SHA-256 内容摘要并冻结为只读目录。
- **统一 Actor 系统与工作台**：用同一套模板和实例注册表描述玩家、NPC、敌人与 Boss，支持控制权租约交接，提供 Unity 编辑器可视化工作台直接读写 Excel 并预览 Prefab。
- **可玩连通 Demo**：包含森林营地、琥珀小镇、回声遗迹三张连通地图，支持 WASD/Shift 探索、队伍跟随、调查、原野先制攻击、原地展开 2v2 战斗、自由试走与范围预览、正负面 Buff 技能演示以及跨图保留队伍与清敌进度。
- **表现与基础设施**：Animancer 7.3 驱动 9 名 Spine 3.6 角色、URP 3D 受光/投影与 Bokeh 景深、QFramework 应用入口、HybridCLR 预接入（Editor/Mono）、开发期 Hot Reload，以及配套的代码规范检查和性能分析工具。

## 架构速览

整个代码库按依赖方向从内到外分成五层（更细的调用链和模块拆分见 [系统架构说明](docs/architecture.md)）：

```text
Excel / Schema (Content/Battle/)
        │  Tools/BattleContent/export.sh | export.ps1 (LuBan 4.5.0)
        ▼
内容冻结层 (ATFramework.Battle.Content.Luban*)
        │  产出不可变的 BattleFrozenContent / ActorCatalog
        ▼
纯 C# 领域层 (ATFramework.Battle.Core / ATFramework.Actors.Core)
        │  BattleRuntime → BattleWorld (6 组件 + IBattleSchedulePolicy) + BattleWorldData (Fork 事务)
        ▼
应用与会话层 (ATFramework.Application / ATFramework.HotUpdate)
        │  BattleSessionSystem (播放门禁与 Pump 推进) / RunState / PartyState
        ▼
Unity 表现与 Demo 层 (ATFramework.Presentation / ATFramework.Unity)
        │  UnityBattleSpace (NavMesh) / SpineCharacterView (Animancer) / BattleDemo*
```

## 快速开始

### 环境要求

- **Unity**：`6000.6.6f1`（Unity 6.6，3D URP 模板）
- **.NET**：纯 C# 独立测试支持 .NET 6 / 8 / 9 / 10 SDK（自动适配 TFM）；LuBan 导表需 Python 3.9+ 与 .NET 8 运行时；代码风格检查工具需 .NET 8+ / 10 SDK

### 运行 Demo

1. 在 Unity Hub 中以磁盘项目打开仓库根目录，等待包解析与资源导入完成。
2. 打开 `Assets/BasePack/Scene/ATBattleDemo.unity` 并点击 Play。
3. Console 输出 `[ATFramework] Battle Demo gameplay ready.` 且界面出现后即可游玩：
   - **探索**：`WASD` 移动、`Shift` 跑步、`E` 调查路牌、`J` 原野先制、`F` 在出口切换地图（森林 ↔ 小镇 ↔ 遗迹）。
   - **战斗**：`WASD` 在回合范围内自由试走，`Tab` 切换目标，`J / Enter` 普攻，`G` 打开技能列表（含火球与多种 Buff/Debuff 技能），`Q` 防御、`R` 待机，`F1` 开关事件日志，`F5` 重开。

如果只是验证最小启动流程，可以打开 `Assets/BasePack/Scene/SampleScene.unity` 进入 Play，观察 Console 输出 `[ATFramework] Hot-update entry ready.` 与 `[ATFramework] QFramework application ready.`。注意项目要求开启 Play 时的 Domain Reload（已在项目设置中默认开启）。

### 运行纯 C# 独立测试

无需启动 Unity，在仓库根目录直接运行核心或集成测试：

```bash
dotnet run --configuration Release --project Tests/Standalone/Battle.Core.Tests/Battle.Core.Tests.csproj
dotnet run --configuration Release --project Tests/Standalone/Battle.Session.Tests/Battle.Session.Tests.csproj
dotnet run --configuration Release --project Tests/Standalone/Battle.Integration.Tests/Battle.Integration.Tests.csproj
```

`Tests/Standalone/` 下共有 11 个独立测试工程，分别覆盖数值精度、事务候选、Buff、外部扩展、LuBan 内容、Run、会话与性能基准。

## 文档导航

### 核心架构与目录

- [系统架构说明](docs/architecture.md)：从启动流程、程序集边界到战斗核心、内容管线和表现层的完整逻辑梳理
- [工程目录与资源分层](docs/project-structure.md)：仓库顶层目录、`BasePack / Load / unPack` 划分、程序集清单与新增文件规范

### 战斗框架与内容系统

- [AT 战斗框架指南](docs/battle-framework.md)：`BattleWorld` 六组件、抽象时间线策略、事务模型、会话门禁、空间查询与测试入口
- [技能、效果与后处理扩展](docs/battle-extension-guide.md)：新增技能、宿主参数化纯行为 Effect Spec/Processor、效果后处理器、事件载荷与 AI 替换
- [Buff、属性、反应与 Run 指南](docs/battle-buff-guide.md)：属性修改器与内联修饰、Buff 双轨生命周期、条件倍率与反应规则、`RunState` 跨战交接及 Demo Buff 技能表
- [Actor 系统与配置工作台](docs/actor-system-guide.md)：统一角色模板、实例与控制租约、可视化编辑工作台与 Prefab 绑定
- [LuBan 导表工具说明](Tools/BattleContent/README.md)：11 张 Excel 配置表 v2 结构、跨平台导表命令、内容哈希校验与排查方式

### 可玩 Demo、动画与美术表现

- [连通 Demo 与地图说明](docs/demo-regions.md)：森林/小镇/遗迹操作方式、切图交接、Demo 配置调校与场景生成菜单
- [Animancer + Spine 动画指南](docs/animancer-spine-animation.md)：自定义 Animancer 桥接驱动 Spine 3.6 的用法、回调与限制
- [探索 3C 与视觉调校](docs/exploration-3c.md)：低斜视镜头、移动避障、角色受光/投影和 Bokeh 景深参数
- [原型森林素材说明](docs/forest-environment-integration.md)：Kenney Nature Kit 模型导入、碰撞规则与共用布景
- [Spine 角色素材说明](docs/princess-connect-integration.md)：9 名 Spine 角色资产目录、动作映射与九宫格预览场景

### 基础设施与开发规范

- [QFramework 接入说明](docs/qframework-integration.md)：应用架构、ResKit/UIKit 用法与 Unity 6.6 兼容补丁
- [HybridCLR 预接入说明](docs/hybridclr-integration.md)：热更新程序集边界、DLL 编译方式及原生 IL2CPP 尚未启用的原因
- [开发期 Hot Reload 说明](docs/hot-reload-development.md)：Play 中热改方法体的操作方式、边界与批处理开关
- [开发工具汇总](docs/development-tools.md)：资源引用/依赖检查、DOTween、ProBuilder、Memory Profiler、Unity MCP 等工具入口
- [自有 C# 代码规范](docs/csharp-code-style.md)：排版、中文注释、命名规范与 [自动检查工具](Tools/CodeStyle/README.md)
- [历史设计稿与阶段归档](docs/archive/README.md)：早期 v0.1 设计稿、策划案以及历史重构/CR 记录
