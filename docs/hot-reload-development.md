# 开发期 Hot Reload 使用指南

## 概述

Hot Reload 用于在 Unity Play 中修改已有 C# 方法，尽量保留当前对象与运行状态。它是开发工具，战斗领域代码不依赖它。

| 项目 | 配置 |
|---|---|
| 官方版本 | Hot Reload `1.13.25` |
| 固定来源 | `https://gitlab.hotreload.net/root/hot-reload-releases.git` |
| Commit | `c28f1b725d26c4b59f5c6606a0c0e91aa52c50a8` |
| 依赖管理 | `Packages/manifest.json` 与 `packages-lock.json` 固定同一版本 |
| 当前环境 | Unity `6000.6.6f1`，macOS Apple Silicon |

通过官方 Git UPM 安装，工具源码不复制进本项目。使用者须遵守工具的试用或正式授权范围；授权信息与服务程序均不提交到 Git。

## 架构

```text
保存业务 C# 文件
    ↓
本机 Hot Reload 服务编译并生成方法补丁
    ↓
Unity 应用补丁
    ↓
后续方法调用使用新实现，继续使用已有应用、模型与场景对象
```

进入 Play 时的 Domain Reload 保持开启，让每次新会话正常初始化。运行中的方法补丁避免完整域重载，这两种行为可以同时使用。

## 使用方法

### Step 1: 启动工具

打开 Unity 的 `Window > Hot Reload`，按窗口提示启动服务。首次运行需下载匹配本机架构的服务程序，并按工具提示完成试用或授权。

本项目的 `Assets/unPack/Editor/HotReloadEditorEnvironment.cs` 在交互式 Editor 会话启动时配置 C# Debug 模式，避免 Release 模式的方法内联使补丁无法覆盖已有调用。此模式只影响 Editor 开发，不改变 Player 的构建优化设置。需要手动切换时，可使用 Hot Reload 窗口的 `Switch to Debug mode` 建议或 Unity 状态栏的调试图标。

本版本 macOS 服务缓存目录由官方包约定为 `/Users/Shared/singularitygroup-hotreload/`；项目缓存位于 `Library/com.singularitygroup.hotreload/`。这些缓存不属于业务资源。

### Step 2: 修改已有方法

进入 SampleScene 的 Play，等待应用就绪，然后修改已有方法体并保存。检查 Hot Reload 窗口是否显示补丁已应用，再触发下一次业务调用。

修改一次性初始化方法不会自动再次执行该方法。修改伤害公式不会回算之前已扣除的血量。

### Step 3: 处理需要完整编译的修改

新增类型、文件或修改程序集结构时，以工具窗口的明确提示为准。使用其 Recompile 操作或停止工具后执行 Unity `Assets > Refresh`；需要重新初始化的业务重新进入 Play。

不要开启 QF LiveCodingKit 的自动重启 / 重载场景来代替方法补丁，也不要在补丁回调里重复注册 QF 模块或事件。

## 能力与限制速查

| 修改 | 工作方式 |
|---|---|
| 已有普通类、静态类、MonoBehaviour 方法体 | 适合作为日常热重载目标 |
| QF Command / Query / 事件处理实现 | 需验证新行为和已有模型、订阅同时保留 |
| 字段初始化值 | 通常不更新已有实例的字段值 |
| 正在运行的 coroutine / async 调用 | 不保证中途切换到新实现，以新调用和官方限制为准 |
| `.asmdef`、编译宏等结构变化 | 需要完整编译 |

## 本机验证记录

2026-10-19，Unity `6000.6.6f1` / Apple Silicon，使用官方服务实际应用补丁，非模拟加载结果。

| 检查 | 实测结果 |
|---|---|
| 普通静态方法 | 同一 Play 中直接调用返回值 `11 → 22 → 33 → 44` |
| MonoBehaviour 方法 | 同一组件实例返回值 `101 → 202 → 303`；Awake / Start 始终各 1 次 |
| QF Command / Query | Command 增量修改为 5、7 后，模型数值 `777 → 782 → 789`；Query 使用新实现 |
| 状态保持 | Architecture、Model 引用相等；模型标识不变；域重载计数保持 7 |
| 事件订阅 | 两次 Command 对应两次原有订阅回调，无重复订阅或丢失 |
| 语法错误恢复 | 工具报告编译错误，旧逻辑和状态继续运行；修正后返回 33，再次补丁返回 44 |

首次在 Release 模式下发现简单方法已被内联，直接调用未更新；工具明确提示后切换 Debug，从新的 Play 会话重新执行上述验证并通过。没有用重新创建对象或重新进入 Play 冒充补丁生效。

本机快照与临时验证源码保留于忽略目录 `work/hotreload-integration/verification/`、`work/hotreload-integration/validation-source/`。临时源码已移出 Assets，不参与后续业务编译。async / coroutine、字段结构变化、复杂泛型方法定义及移动设备开发未做本项目实测。

清理临时探针后的回归：EditMode 5/5、PlayMode 3/3 通过；macOS Mono Development Player 构建成功，无图形模式启动后输出业务入口和应用就绪日志，无异常。原生 HybridCLR、IL2CPP 热更新与设备端 Hot Reload 不在本次验证范围内。

## 批处理测试与构建

工具的自动窗口在 `-batchmode -nographics` 中会产生无图形设备错误。项目 Editor 适配在批处理启动时使用该版本的 `Deactivate Hot Reload` 正常开关临时停用工具，并在正常退出时恢复原 EditorPrefs；运行既有 Test Runner / 构建命令即可。此开关不改变授权状态。

若批处理被强制终止，退出回调可能没有执行。重新打开工具并检查 `Deactivate Hot Reload` 与 Auto Refresh，即可恢复个人开发偏好。

本次保留官方默认的 `IncludeInBuild=false`，未启用设备端连接与热重载。

## 最佳实践

1. 用运行中的同一对象、同一 QF 模型和事件计数判断状态保持，避免只看 Play 按钮仍亮着。
2. 先修改局部方法并验证，再处理字段、初始化和结构变化。
3. 保持原有完整编译、测试和 Player 构建流程，定期从干净 Play 检查代码。
4. 工具停止后若修改不再被 Unity 检测，检查 Auto Refresh；Rider 的自动资源刷新也可能触发完整重编译。

## 官方资料

- [下载、试用与条款](https://hotreload.net/download)
- [版本与平台支持](https://hotreload.net/documentation/versions)
- [功能与限制](https://hotreload.net/documentation/features)
- [字段行为](https://hotreload.net/documentation/fields)
- [自动刷新与卸载](https://hotreload.net/documentation/getting-started)
