# HybridCLR 接入指南

## 概述

当前完成 **Editor / Mono 预接入**：安装官方包、配置独立业务程序集、通过反射进入业务逻辑、独立编译热更新 DLL。原生 HybridCLR 尚未启用，不能把 Editor 或 Mono 执行成功视为 IL2CPP 热更新成功。

| 项目 | 当前配置 |
|---|---|
| Unity | `6000.6.6f1`，保持现有版本 |
| 包 | `com.code-philosophy.hybridclr`，官方 `v9.0.3` |
| 固定 Commit | `6cadd24d101f4cbd00cd80190106f6621132d24d` |
| 安装方式 | Git UPM 依赖；manifest 和 packages-lock 固定同一 Commit |
| 原生开关 | `ProjectSettings/HybridCLRSettings.asset`：`enable: 0`，`useGlobalIl2cpp: 0` |
| 热更新程序集 | `ATFramework.HotUpdate` |

**阻塞原生运行时的条件：** 该版本安装清单只列出 Unity `2022.3.x`、`2022.3.x-tuanjie`、`6000.0.x`、`6000.3.x`。安装器按 Unity 主、次版本精确匹配，`6000.6.6f1` 会触发 `No compatible version found`。不能直接套用 6000.3 的 libil2cpp。

证据：[v9.0.3 版本清单](https://github.com/focus-creative-games/hybridclr_unity/blob/v9.0.3/Data~/hybridclr_version.json)、[安装器匹配逻辑](https://github.com/focus-creative-games/hybridclr_unity/blob/v9.0.3/Editor/Installer/InstallerController.cs)、[官方安装说明](https://www.hybridclr.cn/docs/basic/install)。本机另缺完整 Xcode，Unity 6.6 也尚未安装 Mac IL2CPP 模块；这些条件未满足前不启用原生构建。

## 架构

```mermaid
flowchart TD
    Boot[ApplicationBootstrap\n随基础包编译] --> QF[GameArchitecture + ResKit]
    QF --> Invoke[HotUpdateEntryPoint.Run\n查找已加载程序集 + 反射]
    Invoke --> Hot[ATFramework.HotUpdate\nGameEntry.Start]
    Hot --> Command[QF CompleteApplicationStartupCommand]
    Command --> Ready[ApplicationReadyEvent\n应用就绪]
    Native[后续：兼容的 IL2CPP + HybridCLR] -.补充 AOT 元数据 / 加载 DLL.-> Invoke
```

```text
允许的编译依赖：
ATFramework.HotUpdate → ATFramework.Application → QFramework
ATFramework.Unity    → ATFramework.Application / QF 工具集

ATFramework.Unity 通过程序集名调用 HotUpdate，不直接引用它。
```

| 层 | 当前内容 |
|---|---|
| 基础包 / 后续 AOT | QFramework、Application 状态与命令、Unity 启动和反射入口 |
| 独立业务程序集 | `GameEntry.Start()`，后续可放业务流程和战斗会话接入逻辑 |
| 后续战斗框架 | 尚未实现，保持领域逻辑独立；是否随业务热更新再按实际需求划分 |

Editor 和当前 Mono Player 均由 Unity 加载包内程序集。`HotUpdateEntryPoint` 只调用已加载程序集，不下载 DLL、不执行 `Assembly.Load(byte[])`，也不补充 AOT 元数据。

## 开发与编译

### Step 1: 运行预接入入口

打开 SampleScene 并点击 Play，顺序看到：

```text
[ATFramework] Hot-update entry ready.
[ATFramework] QFramework application ready.
```

当前入口在 `Assets/unPack/Script/HotUpdate/GameEntry.cs`。修改该程序集内代码后，按 Unity 的正常编辑器工作流编译运行。

```csharp
// 文件：Assets/unPack/Script/HotUpdate/GameEntry.cs
public static void Start()
{
    GameArchitecture.Interface.SendCommand(new CompleteApplicationStartupCommand());
    Debug.Log(ReadyLog);
}
```

就绪命令仍保持幂等。反射找不到程序集或入口方法会抛出明确异常，不会继续输出应用就绪日志。

### Step 2: 编译独立业务 DLL

执行菜单 `ATFramework > HybridCLR > 编译热更新 DLL`。输出目录为：

```text
Library/HybridCLR/HotUpdateDlls/<BuildTarget>/ATFramework.HotUpdate.dll
```

本机当前目标为 `StandaloneOSX`。HybridCLR 9.x 的本机产物位于 `Library/HybridCLR`，不要照旧教程到根目录 `HybridCLRData` 查找。

命令行同样可执行，先关闭占用工程的 Editor：

```sh
UNITY_EDITOR='/Users/wepie/Applications/Unity/Hub/Editor/6000.6.6f1/Unity.app/Contents/MacOS/Unity'
"$UNITY_EDITOR" -batchmode -nographics -quit -projectPath "$PWD" \
  -executeMethod ATFramework.Editor.HybridCLRIntegration.CompileHotUpdateDlls \
  -logFile "$PWD/Logs/HybridCLR-compile.log"
```

`ATFramework > HybridCLR > 配置预接入` 用于恢复本阶段设置，会设置 `enable=false` 并登记 `ATFramework.HotUpdate`。以后启用原生运行时后不要再用这个菜单覆盖配置。

### Step 3: 保持程序集边界

热更新业务可以调用基础包接口；基础包不得直接引用热更新类型。`ATFramework.HotUpdate.asmdef` 已设置 `autoReferenced=false`。

在自定义运行时程序集的 `.asmdef` 中不要添加对 `ATFramework.HotUpdate` 的引用。新增跨边界契约应放在双方都能引用的基础程序集。

## 后续启用原生热更新

以下步骤尚未执行，必须在选择兼容 Unity 版本后完成：

1. 使用该版本安装器明确支持的 Unity，或升级到明确支持 Unity 6.6 的 HybridCLR 版本；重新验证 QF 和 Unity 包版本。
2. 安装对应 Unity 的 Mac IL2CPP 模块及完整 Xcode，核对构建环境。
3. 通过 `HybridCLR > Installer` 安装项目本地运行时，确认实际安装版本，设置 `enable=true`；使用 IL2CPP 和官方要求的 API Compatibility Level。
4. 执行 `HybridCLR > Generate > All`，生成裁剪保留、泛型引用和桥接代码。
5. 实现包内 / 远程 DLL 的加载：按目标平台准备 DLL 与同一基础包匹配的 AOT 元数据，先补充元数据，再加载程序集，再调用现有反射入口。
6. 构建并启动 IL2CPP Player，确认热更新程序集被排除出 AOT，并真实执行加载后的代码。
7. 保持基础包不变，替换业务 DLL 验证行为变化，再验证版本兼容、缺文件和失败处理。

当前没有服务器下载、资源版本管理、签名、灰度发布、回滚或原生补充元数据实现。这些属于后续运行链路，需根据分发方案接入。

## 验证速查

| 验证入口 | 验证含义 |
|---|---|
| `HotUpdateAssemblyBoundaryTests` | 基础程序集没有反向依赖业务程序集 |
| `QFrameworkIntegrationTests.HotUpdateEntryInvokesQFrameworkThroughReflection` | 反射进入业务程序集，成功调用 QF 命令并触发就绪事件 |
| 原有应用 / 资源 / UI 测试 | 检查本次接入没有破坏启动、清理与工具集 |
| 编译热更新 DLL 菜单 | 独立产出目标平台 DLL，**不代表原生运行时已安装** |
| 当前 Mono Player 构建 | 验证预接入包内程序集运行；**不验证 IL2CPP 解释执行** |

2026-10-19 本机验证：EditMode 5/5、PlayMode 3/3 通过；成功生成 `StandaloneOSX/ATFramework.HotUpdate.dll`；macOS Mono Development Player 构建成功，以无图形模式启动后依次输出业务入口和 QF 应用就绪日志，无异常。原生安装、IL2CPP 构建、动态 DLL 加载和替换 DLL 验证均未完成。

## 最佳实践

1. 固定包版本和 lock 文件，升级包后重新检查原生运行时支持清单。
2. 将 `Library/HybridCLR`、旧版 `HybridCLRData`、生成目录与热更输出作为本机产物；提交源码、`.asmdef`、`.meta`、设置和构建入口。
3. 保持 Player 后端和 `enable` 配置一致，原生运行时未就绪时不要只改 `enable=true`。
4. 分别记录 Editor、Mono Player、IL2CPP Player 和替换 DLL 后运行的验证结果。
5. 避免将 QF 每个角色、技能注册为应用模块；战斗领域内部保持独立的数据和时间轴。

## 关键文件索引

| 文件 | 用途 |
|---|---|
| `Packages/manifest.json` | 固定 HybridCLR 官方包 Commit |
| `ProjectSettings/HybridCLRSettings.asset` | 预接入开关与业务程序集名单 |
| `Assets/unPack/Editor/HybridCLRIntegration.cs` | 配置与 DLL 编译菜单 / 命令行入口 |
| `Assets/unPack/Script/Unity/HotUpdateEntryPoint.cs` | 反射进入已加载程序集 |
| `Assets/unPack/Script/HotUpdate/ATFramework.HotUpdate.asmdef` | 业务程序集依赖边界 |
| `Assets/unPack/Script/HotUpdate/GameEntry.cs` | 业务启动入口 |
