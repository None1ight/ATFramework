# 工程目录与加载分层指南

## 概述

`Assets` 就是本游戏的内容根目录。参考捣蛋鹅 `Assets/LocalResources/UntitledGoose` 内的组织方式，以 `BasePack / Load / unPack` 区分基础包内容、按需发布资源和开发内容，再在各层内部按用途归类。

目录约定帮助确定资源归属；实际打包范围与加载时序必须由构建配置和运行代码执行。当前先落实目录及现有启动路径，外部资源下载、AssetBundle 构建和异步加载管线后续接入。

## 架构

```text
ATFramework/                           Unity 工程和 Git 仓库根目录
├── Assets/
│   ├── BasePack/                      启动和基础流程需要的包内资源
│   │   ├── Scene/                     当前入口 SampleScene.unity
│   │   └── Configs/
│   │       ├── Input/                 Input System Actions
│   │       └── Rendering/             URP、Renderer、Volume Profile
│   ├── Load/                          发布资源；已接入 Characters/PrincessConnect
│   ├── unPack/                        开发内容；不作为整目录资源包入口
│   │   ├── Script/
│   │   │   ├── Application/           QF 应用状态、命令、查询、事件
│   │   │   ├── Unity/                 基础包启动与反射入口
│   │   │   ├── HotUpdate/             热更新业务与后续业务流程
│   │   │   └── Presentation/          Spine 角色表现及 URP Shader
│   │   ├── Editor/                    自有编辑器程序集和 HybridCLR 工具
│   │   ├── Tests/                     EditMode、PlayMode 集成检查
│   │   ├── Scene/                     公主连结角色独立预览场景
│   │   └── ThirdParty/
│   │       ├── QFramework/            官方 QF 源码、工具与许可证
│   │       └── UnityTemplate/         官方模板附带说明、图标、样式
│   └── QFrameworkData/                QF 工具约定的自动配置路径
├── Packages/                          UPM 清单与锁文件，包括 HybridCLR
├── ProjectSettings/                   全局设置、构建场景和 HybridCLR 配置
├── docs/                              需求、设计和开发指南
└── README.md                          工程入口和文档导航
```

### 资源归属与代码编译

| 层 | 主要放什么 | 当前实际行为 |
|---|---|---|
| `BasePack` | 启动必需场景、配置；后续可放首屏 UI、加载提示等基础资源 | SampleScene 已在 Build Settings；配置通过项目与场景引用进入 Player |
| `Load` | 按关卡、战斗等需要加载的 Prefab、模型、贴图、音频等发布资源 | 已有 9 名公主连结角色／形态资产，仍未构建按需资源包 |
| `unPack` | 源码、编辑器、测试、外部库，后续可加源表与开发素材 | C# 仍由 `.asmdef` 决定编译与热更新归属 |
| `QFrameworkData` | QF 自动配置 | 遵循工具原有路径，避免改动多个工具的生成约定 |

`unPack` 不是 Unity 的特殊排除目录。被场景直接引用的资产、`Resources` 中的资产仍可能进入 Player；QF 内置 `Resources/UIRoot.prefab` 就属于后者。今后构建 AB 时应明确扫描 `Load` 的发布资源，审计引用依赖，不能仅凭父目录名称判断最终包体。

## 理解加载时序

```mermaid
flowchart TD
    Scene[BasePack/Scene/SampleScene\nPlayer 入口场景] --> Bootstrap[unPack/Script/Unity\nApplicationBootstrap 自动创建]
    Bootstrap --> App[GameArchitecture.InitArchitecture\n注册应用模块]
    App --> Resources[ResKit.Init\n当前同步初始化资源模块]
    Resources --> Entry[HotUpdateEntryPoint.Run\n反射调用已加载的业务程序集]
    Entry --> Game[GameEntry.Start]
    Game --> Ready[CompleteApplicationStartupCommand\n标记就绪并发送事件]
    Ready -.后续.-> Request[请求进入战斗 / 关卡]
    Request -.后续.-> Load[准备 Load 中该模块资源\n异步加载并等待完成]
    Load -.后续.-> Runtime[创建战斗运行时与表现\n进入游戏]
```

Unity 的 `BeforeSceneLoad` 回调会在首场景对象的 `Awake` 之前创建 `ApplicationBootstrap`，其 `Start()` 执行上图初始化流程。当前入口可从任意场景启动；Build Settings 使用 BasePack 内的 SampleScene。

以后如果业务入口本身需要额外资源或热更新 DLL，就在调用 `HotUpdateEntryPoint.Run()` **之前**完成加载；如果只是某场战斗所需资源，则在进入该战斗前加载。全局应用就绪与某场战斗资源就绪应各自表达，避免将所有资源都塞进首屏预加载。

目前 `HotUpdateEntryPoint` 只查找 Editor / Mono 已加载的程序集；没有网络下载、DLL 动态装载或原生 HybridCLR 解释执行。目录调整不改变这一验证边界。

## 放置新增内容

### Step 1: 按阶段放资源

| 内容 | 推荐位置 |
|---|---|
| 启动场景与基础配置 | `Assets/BasePack/Scene`、`Assets/BasePack/Configs` |
| 启动加载页、基础 UI | 首次添加时创建 `Assets/BasePack/Prefabs` 等目录 |
| 按需角色、技能、关卡、音频 | 首次添加时创建 `Assets/Load/Prefabs`、`Models`、`Textures`、`Audio` 等目录，再按模块细分 |
| 美术源文件、编辑器测试场景 | 按实际需要创建 `Assets/unPack/Art`、`Assets/unPack/Scene` |
| 源表、生成工具 | 按实际需要创建 `Assets/unPack/ConfigSource` 等目录 |

发布配置放 BasePack 还是 Load，取决于使用阶段；配表源文件和生成后的运行时配置应分别管理。目录内部命名不直接决定 AB 粒度。

### Step 2: 按程序集边界放代码

| 内容 | 放置位置 | 约束 |
|---|---|---|
| 应用状态和公共应用契约 | `Assets/unPack/Script/Application` | 当前禁止直接引用 UnityEngine |
| Unity 启动与基础包适配 | `Assets/unPack/Script/Unity` | 通过反射调用热更新业务，保持编译依赖方向 |
| 业务流程与后续战斗会话接入 | `Assets/unPack/Script/HotUpdate` | 按业务建子目录，沿用独立热更新程序集 |
| 编辑器菜单与导出工具 | `Assets/unPack/Editor` | 仅在 Editor 编译 |
| 自动测试 | `Assets/unPack/Tests/EditMode`、`PlayMode` | 测试程序集与运行时隔离 |
| 源码外部依赖 | `Assets/unPack/ThirdParty` | 保留许可证和本地兼容修改记录 |

战斗核心接入时再创建 `Assets/unPack/Script/Battle` 和独立程序集。领域逻辑保持为纯 C#，由应用服务持有；是否随业务热更新再按需求配置。

### Step 3: 使用工具生成目录

QF 多个工具在源码中约定 `Assets/QFrameworkData`，因此保留该路径。QF 源码移动后，其 PackageKit 安装和导出路径已同步指向 `Assets/unPack/ThirdParty/QFramework`。

项目已保存 CodeGenKit 和 UIKit 生成配置：脚本分别输出到 `unPack/Script/HotUpdate/View`、`unPack/Script/HotUpdate/UI`，Prefab 输出到 `Load/Prefabs`、`Load/Prefabs/UI`。首次实际生成 UI 代码前，需为业务程序集添加 UIKit 等代码所用模块的引用；启动加载页若归属 BasePack，应按该面板修改生成目标。

HybridCLR 的本机输出继续使用包约定路径，现有 `.gitignore` 对 `Library/HybridCLR`、`Assets/HybridCLR`、热更新输出和构建产物的规则继续生效。UPM 依赖在 `Packages` 管理。

## 本次迁移速查

| 原位置 | 当前位置 |
|---|---|
| `Assets/ATFramework/Application` | `Assets/unPack/Script/Application` |
| `Assets/ATFramework/Unity` | `Assets/unPack/Script/Unity` |
| `Assets/ATFramework/HotUpdate` | `Assets/unPack/Script/HotUpdate` |
| `Assets/ATFramework/Editor` | `Assets/unPack/Editor` |
| `Assets/Tests` | `Assets/unPack/Tests` |
| `Assets/Scenes` | `Assets/BasePack/Scene` |
| `Assets/Settings` | `Assets/BasePack/Configs/Rendering` |
| `Assets/InputSystem_Actions.inputactions` | `Assets/BasePack/Configs/Input/InputSystem_Actions.inputactions` |
| `Assets/QFramework` | `Assets/unPack/ThirdParty/QFramework` |
| `Assets/TutorialInfo`、`Assets/Readme.asset` | `Assets/unPack/ThirdParty/UnityTemplate` |

资源与原 `.meta` 一起移动以保持 GUID；同步更新 Build Settings、默认场景、构建入口、QF 安装路径、模板清理路径和现有开发指南。程序集名称、引用关系和 HybridCLR 配置保持一致。

2026-10-19 验证：原有 2,379 个资产文件均保留，原 `.meta` 内容未变化。迁移内容的独立副本通过 EditMode 5/5、PlayMode 3/3 检查，macOS Mono Player 构建成功，启动后输出热更新业务入口和应用就绪日志，无异常。副本使用本次任务开始时的包清单，排除了并行接入中的 Hot Reload 包及临时验证代码；此结果不验证 Hot Reload。

## 最佳实践

1. 先判断内容的加载阶段，再在该层按用途分类；在真实内容出现后创建子目录。
2. 用代码或状态机控制加载、失败、重试和取消，并在资源就绪后推进流程。
3. 移动资产时同时移动 `.meta`，检索字符串路径和构建设置。
4. 将资源分层与程序集编译边界分别管理，不能用 `unPack` 替代 `.asmdef` 或打包规则。
5. 以实际 Player、AB 内容和加载验证判断首包与延迟加载是否生效。

## 文档导航

| 文档 | 用途 |
|---|---|
| [QFramework 接入指南](qframework-integration.md) | 应用入口、资源/UI 工具和兼容修改 |
| [HybridCLR 接入指南](hybridclr-integration.md) | 预接入流程、程序集边界与原生运行条件 |
| [动画开发指南](animancer-spine-animation.md) | Animancer + Spine 播放、暂停、回调、来源与兼容范围 |
| [角色素材接入指南](princess-connect-integration.md) | Spine 角色、动作配置、URP 与预览验证 |
| [原型森林素材接入指南](forest-environment-integration.md) | Kenney CC0 模型、URP 材质、原型地图与角色比例预览 |
| [探索 3C 调校指南](exploration-3c.md) | 单角色试走、避障、角色姿态、固定低斜视镜头与验证 |
| [Demo 需求](demo-requirements-v0.1.md) | 首版玩法与验收范围 |
| [Actor 系统开发指南](actor-system-guide.md) | 统一角色模板、可视化配置、Prefab 装配和控制切换 |
| [初版框架设计](continuous-space-at-battle-framework-design-v0.1.md) | 战斗框架设计参考 |
