# QFramework 接入指南

## 概述

QFramework 负责本项目的应用组织与 Unity 外围工具。当前接入应用启动、状态、命令、查询和事件；战斗框架后续独立接入。

| 项目 | 当前配置 |
|---|---|
| Unity | `6000.6.6f1`，3D URP，新 Input System |
| 官方仓库 | [liangxiegame/QFramework](https://github.com/liangxiegame/QFramework) |
| 固定版本 | [`v1.0.246-Unity2018Compatible`](https://github.com/liangxiegame/QFramework/tree/v1.0.246-Unity2018Compatible) |
| Commit | `64cb5397c3a4497d99f1c82a5730e7444ba3d992` |
| 安装方式 | 官方 `QFramework.Unity2018+/Assets/QFramework` 源码及原始 `.meta` 随仓库管理 |
| 许可证 | MIT，保留于 `Assets/unPack/ThirdParty/QFramework/LICENSE`，各模块保留原始声明 |

导入 Framework 与 Toolkits，包含 UIKit、ResKit、AudioKit、ActionKit、FSMKit、PoolKit 等。没有展开上游示例和测试 `.unitypackage`，也没有导入上游示例工程的 `QFrameworkData` 配置。本项目的 CodeGenKit / UIKit 生成配置已指向 `unPack/Script/HotUpdate` 和 `Load/Prefabs`；其他 QF 配置按需创建。

## 架构

```mermaid
flowchart TD
    Play[任意场景进入 Play] --> Bootstrap[ApplicationBootstrap\nUnity 生命周期]
    Bootstrap --> Architecture[GameArchitecture\n注册应用模块]
    Bootstrap --> Resources[ResKit.Init\n当前使用内置 Resources]
    Resources --> HotUpdate[HotUpdateEntryPoint\n反射调用 GameEntry.Start]
    HotUpdate --> Command[CompleteApplicationStartupCommand]
    Command --> Model[ApplicationModel.IsReady = true]
    Model --> Event[ApplicationReadyEvent]
    View[后续 Unity 界面] -.查询 / 订阅.-> Architecture
    Architecture -.后续注册.-> Session[战斗会话服务]
    Session -.创建 / 调用.-> Battle[独立 C# BattleRuntime\n后续实现]
```

| 程序集 | 职责与依赖 |
|---|---|
| `ATFramework.Application` | 应用模型、命令、查询、事件；依赖 QF 核心，禁止直接使用 UnityEngine |
| `ATFramework.Unity` | 自动启动、跨场景保留、退出清理；依赖应用层与 ResKit |
| `ATFramework.HotUpdate` | 业务入口，通过反射调用；当前是 Editor / Mono 预接入，见 HybridCLR 指南 |
| QF 官方程序集 | Framework、CoreKit、UIKit、ResKit、AudioKit 与编辑器工具 |
| 后续战斗程序集 | 暂未创建；预期只依赖自己的领域类型，由应用服务持有 |

当前没有为演示而注册空 System。出现实际业务职责后，再在 `GameArchitecture.Init()` 注册对应服务。

## 使用应用入口

### Step 1: 启动

打开 `Assets/BasePack/Scene/SampleScene.unity` 并点击 Play。无需手动挂载组件。

Hierarchy 的 `DontDestroyOnLoad` 场景出现 `ATFramework.Application`；Console 输出：

```text
[ATFramework] QFramework application ready.
```

`BeforeSceneLoad` 创建入口，`Start` 初始化资源模块，通过反射调用已加载的 `GameEntry.Start()`，由业务入口发送应用就绪命令。退出 Play、退出 Player 或销毁入口会清理应用 Architecture。

> `GameArchitecture.Interface` 只保证模块已注册和初始化。当前启动资源是同步的；后续增加外部资源下载或异步加载时，必须在完成后再发送就绪命令。

### Step 2: 查询状态与订阅事件

下面代码放在引用 `ATFramework.Application` 与 `QFramework` 的 MonoBehaviour 程序集中。先订阅，再查当前状态，兼容晚于启动创建的界面。

```csharp
using ATFramework.Application;
using QFramework;
using UnityEngine;

public sealed class ApplicationReadyObserver : MonoBehaviour
{
    private IUnRegister m_Subscription;

    private void OnEnable()
    {
        var app = GameArchitecture.Interface;
        m_Subscription = app.RegisterEvent<ApplicationReadyEvent>(_ => OnReady());
        if (app.SendQuery(new IsApplicationReadyQuery())) OnReady();
    }

    private void OnDisable()
    {
        m_Subscription?.UnRegister();
        m_Subscription = null;
    }

    private void OnReady() => Debug.Log("应用已就绪");
}
```

就绪事件对同一个应用实例只发送一次。命令、查询和事件保留 QF 的同步执行语义。

### Step 3: 使用 ResKit / UIKit

```csharp
// 文件参考：Assets/unPack/Tests/PlayMode/QFrameworkIntegrationTests.cs
var loader = QFramework.ResLoader.Allocate();
try
{
    var prefab = loader.LoadSync<UnityEngine.GameObject>("resources://UIRoot");
    // 在这里使用资源；如果实例化了对象，应在释放 loader 前结束相应实例的使用。
}
finally
{
    loader.Recycle2Cache();
}
```

UIKit 按需创建 `UIKit.Root`，启动时不额外生成游戏界面。当前默认 UIRoot 已使用 `InputSystemUIInputModule`；不要把工程输入切回旧 Input Manager。

新增面板时，让面板继承 `UIPanel` 并实现 `OnClose()`，制作同名 prefab。默认面板加载器由 QF 的 `SupportOldQF` 连接到 ResKit。

```csharp
// 假设已创建 UIHome : UIPanel 和 Assets/.../Resources/UIHome.prefab。
// 调用程序集需引用 UIKit、QFramework.CoreKit、QFramework。
UIKit.OpenPanel<UIHome>(prefabName: "resources://UIHome");
UIKit.ClosePanel<UIHome>();
```

`resources://` 前缀明确选择内置 Resources。按资源名或 AssetBundle 名加载需要先完成 ResKit 的 AB 配置与构建，当前没有这类内容。

## 验证与复查

在 Unity 菜单 `Window > General > Test Runner` 分别运行 EditMode、PlayMode。

| 测试 | 覆盖内容 |
|---|---|
| `ApplicationLifecycleTests` | 就绪状态先于事件更新、命令幂等、清理后重建、事件隔离 |
| `EditorPlaySessionTests` | 同一编辑器连续进入、退出两次 Play；每次启动和清理 |
| `ResourceDirectoryTests` | 空工程缺少可选资源目录时，ResKit 搜索返回空结果 |
| `QFrameworkIntegrationTests` | 自动入口、实际加载 SampleScene 后入口保留、ResKit 加载和释放、UIKit 输入模块、ActionKit 回调 |

命令行示例，从仓库根目录执行；先关闭占用该工程的 Unity Editor：

```sh
UNITY_EDITOR='/Users/wepie/Applications/Unity/Hub/Editor/6000.6.6f1/Unity.app/Contents/MacOS/Unity'
"$UNITY_EDITOR" -batchmode -nographics -projectPath "$PWD" \
  -runTests -testPlatform EditMode \
  -testResults "$PWD/Logs/QFramework-editmode.xml" \
  -logFile "$PWD/Logs/QFramework-editmode.log"

"$UNITY_EDITOR" -batchmode -nographics -projectPath "$PWD" \
  -runTests -testPlatform PlayMode \
  -testResults "$PWD/Logs/QFramework-playmode.xml" \
  -logFile "$PWD/Logs/QFramework-playmode.log"

"$UNITY_EDITOR" -batchmode -nographics -quit -projectPath "$PWD" \
  -executeMethod ATFramework.Tests.IntegrationBuild.BuildMacOS \
  -logFile "$PWD/Logs/QFramework-build.log"
```

测试运行不要加 `-quit`，由 Test Runner 完成后退出。构建输出为 `Builds/QFrameworkSmoke/ATFramework.app`；日志和构建目录已被 Git 忽略。

2026-10-19 本机验证：EditMode 4/4、PlayMode 2/2 通过；macOS Development Player 构建成功，并以无图形模式启动到上述应用就绪日志。该检查没有验证画面效果或真实音频输出。

## 兼容修改与升级速查

| 位置 | 本地修改 |
|---|---|
| `GraphKit/.../IMGUIGraphUtilities.cs` | Unity 6.6 起使用 `AssetCreationEndAction` 和 `EntityId`；保留旧版条件分支 |
| `GraphKit/.../IMGUIGraphWindow.cs` | Unity 6.6 起使用 `EntityIdToObject` 与新资产打开回调参数 |
| `UIKit/Scripts/Resources/UIRoot.prefab` | 用 Input System UI 模块替换旧 StandaloneInputModule；启用时由包自动提供默认 UI Actions |
| `ResKit/.../AssetBundlePathHelper.cs` | 扫描前检查目录存在，允许没有 StreamingAssets 的 Resources 空工程在 Player 启动 |
| `Framework/PackageVersion.json`、`PackageKit/.../PackageData.cs` | 安装与打包路径改为 `Assets/unPack/ThirdParty/QFramework`，匹配工程目录 |
| `ProjectSettings/EditorSettings.asset` | 恢复 Play 时的域重载，避免 QF 各工具的静态池、资源状态和单例跨 Play 残留 |
| `Packages/manifest.json` | 显式依赖 Test Framework `1.8.0`，固定本项目测试入口 |

Unity 6.6 的 API 变更见 [AssetCreationEndAction.Action](https://docs.unity.com/en-us/engine/6000.6/script-reference/unityeditor/projectwindowcallback/assetcreationendaction/action)。QF 仍存在可编译的旧 API 警告，本次只修改阻塞接入的代码。

升级时先替换固定版本的官方源码，再逐项审查上述六处 vendor 文件修改；保留项目 `Assets/unPack/Script`、`Assets/unPack/Editor`、`Assets/unPack/Tests`、本项目配置和 `.meta`，重新跑测试与构建。不要从 QF PackageKit 直接覆盖升级后跳过验证。

## 最佳实践

1. 在 `GameArchitecture.Init()` 组装应用模块，避免在任意场景脚本中分散注册。
2. 在禁用或销毁时注销事件，清理入口使用 `ShutdownIfInitialized()`，避免退出阶段意外初始化。
3. 按应用、地图、战斗、行动划分资源所有权，谁申请 `ResLoader`，谁负责回收。
4. 将 HP、EP、位置、AT 等权威状态保留在后续 BattleRuntime，QF 模型只保存应用状态和显示投影。
5. 让 QF Command 调用战斗会话服务，战斗领域 Command 保持为独立数据，不继承 QF Command。
6. 仅将 ActionKit 的秒级延时用于表现；AT 推进由未来战斗时间轴计算。
7. 保持 Domain Reload 开启；关闭域重载需要单独审计工具集静态状态，当前不支持。

当前验证面向本机 macOS。AudioKit、FSMKit、PoolKit 等已随工具集导入；真实音频播放、外部 AssetBundle、业务面板、移动端与战斗运行时需在对应功能接入时验证。

## 关键文件索引

| 文件 | 用途 |
|---|---|
| `Assets/unPack/Script/Application/GameArchitecture.cs` | 模块注册和应用清理 |
| `Assets/unPack/Script/Application/ApplicationModel.cs` | 当前应用就绪状态 |
| `Assets/unPack/Script/Application/CompleteApplicationStartupCommand.cs` | 就绪命令、查询和事件 |
| `Assets/unPack/Script/Unity/ApplicationBootstrap.cs` | Unity 自动入口与资源初始化 |
| `Assets/unPack/Script/Unity/HotUpdateEntryPoint.cs` | 已加载业务程序集的反射调用入口 |
| `Assets/unPack/Script/HotUpdate/GameEntry.cs` | 当前业务启动与应用就绪命令 |
| `Assets/unPack/Tests/EditMode/IntegrationBuild.cs` | macOS 构建检查入口 |
| `Assets/unPack/ThirdParty/QFramework/Framework/PackageVersion.json` | 上游模块版本声明 |
