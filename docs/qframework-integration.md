# QFramework 接入说明

QFramework 承担本项目的应用容器（`Architecture`）、命令/查询/事件分发以及 Unity 侧外围工具（ResKit、UIKit、AudioKit、ActionKit 等）。战斗规则本身保持纯 C#，通过注册在 QFramework 中的 `IBattleSessionSystem` 与应用层衔接。

## 版本与来源

| 项 | 配置 |
|---|---|
| 上游仓库 | [liangxiegame/QFramework](https://github.com/liangxiegame/QFramework) |
| 固定版本 | `v1.0.246-Unity2018Compatible`（Commit `64cb3397c3a4497d99f1c82a5730e7444ba3d992`） |
| 源码位置 | `Assets/unPack/ThirdParty/QFramework/`（含 MIT 许可证，未展开上游示例包） |
| 生成路径配置 | `Assets/QFrameworkData/`（CodeGenKit / UIKit 脚本指向 `unPack/Script/HotUpdate`，Prefab 指向 `Load/Prefabs`） |

## 应用启动与架构接线

任意场景进入 Play 时，`ApplicationBootstrap` 都会通过 `BeforeSceneLoad` 自动创建 `DontDestroyOnLoad` 对象，无需在场景里手动挂组件：

```mermaid
flowchart TD
    Play["进入 Play"] --> Boot["ApplicationBootstrap (ATFramework.Unity)"]
    Boot --> Arch["GameArchitecture.InitArchitecture()<br/>注册 IApplicationModel"]
    Boot --> Res["ResKit.Init()"]
    Res --> Reflect["HotUpdateEntryPoint.Run()<br/>反射调用 GameEntry.Start()"]
    Reflect --> Sys["GameEntry (ATFramework.HotUpdate)<br/>注册 IBattleSessionSystem"]
    Sys --> Cmd["SendCommand(CompleteApplicationStartupCommand)"]
    Cmd --> Evt["设置 IsReady = true 并发布 ApplicationReadyEvent"]
```

- 最小启动验证：打开 `Assets/BasePack/Scene/SampleScene.unity` 进入 Play，Console 会依次输出 `[ATFramework] Hot-update entry ready.` 与 `[ATFramework] QFramework application ready.`。
- 退出 Play、退出 Player 或对象销毁时，通过 `GameArchitecture.ShutdownIfInitialized()` 清理容器（注意不要直接访问 `Interface`，否则会在退出阶段触发惰性重建）。
- 项目设置中**保持 Domain Reload 开启**，避免 QFramework 各工具内部的静态池和单例状态跨 Play 残留。

## 常用开发模式

### 1. 监听应用就绪

晚于启动创建的场景组件，应采用“先订阅、再查询”的写法，避免错过已发出的 `ApplicationReadyEvent`：

```csharp
using ATFramework.Application;
using QFramework;
using UnityEngine;

public sealed class ApplicationReadyObserver : MonoBehaviour
{
    private IUnRegister subscription;

    private void OnEnable()
    {
        var app = GameArchitecture.Interface;
        subscription = app.RegisterEvent<ApplicationReadyEvent>(_ => OnReady());
        if (app.SendQuery(new IsApplicationReadyQuery()))
        {
            OnReady();
        }
    }

    private void OnDisable()
    {
        subscription?.UnRegister();
        subscription = null;
    }

    private void OnReady()
    {
        // 应用与 IBattleSessionSystem 均已就绪
    }
}
```

### 2. 使用 ResKit 与 UIKit

谁申请 `ResLoader`，谁负责在对应实例停止使用后回收：

```csharp
var loader = QFramework.ResLoader.Allocate();
try
{
    var prefab = loader.LoadSync<GameObject>("resources://UIRoot");
    // 使用资源
}
finally
{
    loader.Recycle2Cache();
}
```

- `resources://` 前缀用于加载内置 `Resources`；按 AssetBundle 名加载需在后续接入 AB 构建与下载管线后使用。
- UIKit 的默认 `UIRoot.prefab` 已替换为新 Input System 的 `InputSystemUIInputModule`，不要把项目输入系统切回旧 Input Manager。
- 新增面板继承 `UIPanel` 并实现 `OnClose()`，例如战斗 Demo 面板 `BattleDemoPanel` 配合专用的 `BattleDemoPanelLoader` 通过 `UIKit.OpenPanel<BattleDemoPanel>` 打开。

### 3. 与战斗框架的职责边界

- `ATFramework.Application` 中的 QF 模型、命令和事件不直接引用 `UnityEngine`。
- 战斗核心的 HP、EP、位置和 AT 留在 `BattleRuntime`，不在 QFramework 里为每个角色或技能单独注册 Model/System。
- `ActionKit` 仅用于表现层的秒级延时，不参与逻辑 AT 推进。

## Unity 6.6 本地兼容修改（升级 QFramework 时需保留）

| 文件 | 修改内容 |
|---|---|
| `GraphKit/.../IMGUIGraphUtilities.cs` | Unity 6.6 起适配 `AssetCreationEndAction` 与 `EntityId`（保留旧版条件分支） |
| `GraphKit/.../IMGUIGraphWindow.cs` | Unity 6.6 起改用 `EntityIdToObject` 与新资产回调签名 |
| `UIKit/Scripts/Resources/UIRoot.prefab` | 替换旧 `StandaloneInputModule` 为 `InputSystemUIInputModule` |
| `ResKit/.../AssetBundlePathHelper.cs` | 扫描前检查目录存在，允许无 `StreamingAssets` 的工程正常启动 |
| `Framework/PackageVersion.json`、`PackageKit/.../PackageData.cs` | 安装与导出路径调整为 `Assets/unPack/ThirdParty/QFramework` |

升级上游 QFramework 时，先覆盖源码再逐项核对上述五处补丁，并重新跑完测试，不要直接用 PackageKit 覆盖后跳过验证。

## 测试入口

Unity Test Runner 中运行：

- EditMode：`ApplicationLifecycleTests`、`EditorPlaySessionTests`、`ResourceDirectoryTests`
- PlayMode：`QFrameworkIntegrationTests`（覆盖自动启动、反射入口、ResKit 加载释放、UIKit 输入模块和 ActionKit 回调）
- 独立构建检查入口：`ATFramework.Tests.IntegrationBuild.BuildMacOS`

## 关键文件索引

| 文件 | 说明 |
|---|---|
| `Assets/unPack/Script/Application/GameArchitecture.cs` | 容器组装与安全反初始化 |
| `Assets/unPack/Script/Application/ApplicationModel.cs` | 应用就绪状态模型 |
| `Assets/unPack/Script/Application/CompleteApplicationStartupCommand.cs` | 就绪命令、查询与事件 |
| `Assets/unPack/Script/Unity/ApplicationBootstrap.cs` | Unity 自动入口与 `ResKit` 初始化 |
| `Assets/unPack/Script/Unity/HotUpdateEntryPoint.cs` | 反射调用热更新程序集入口 |
| `Assets/unPack/Script/HotUpdate/GameEntry.cs` | 注册 `IBattleSessionSystem` 并标记应用就绪 |
