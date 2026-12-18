# 开发期 Hot Reload 说明

项目接入了 **Hot Reload 1.13.25**（通过 `Packages/manifest.json` 固定 Git UPM Commit `c28f1b725d26c4b59f5c6606a0c0e91aa52c50a8`），用于在 Unity Play 期间修改已有 C# 方法体并实时打补丁，无需每次小改动都退出 Play 重新跑初始化。

Hot Reload 仅作用于本地开发期，默认 `IncludeInBuild = false`，战斗核心和发布包都不依赖它。

## 使用方法

1. 打开 `Window > Hot Reload`，按窗口提示启动本机服务（首次使用需下载对应平台的服务端程序并完成试用/授权；授权与缓存不入库）。
2. 进入 Play 并等待业务就绪后，修改已有方法体并保存，待窗口提示补丁已应用，再触发下一次调用即可看到新行为。
3. `Assets/unPack/Editor/HotReloadEditorEnvironment.cs` 会在交互式编辑器启动时自动将 C# 编译模式切为 **Debug**，防止 Release 下的简单方法内联导致补丁无法命中原有调用（该设置只影响编辑器开发，不影响 Player 正式构建）。

## 适用范围与限制

| 改动类型 | 行为说明 |
|---|---|
| 普通类、静态类、MonoBehaviour 已有方法体 | 支持直接打补丁，保留当前场景对象和内存状态 |
| QFramework Command / Query / 事件回调体 | 支持直接打补丁，保留已有 Architecture、Model 实例与订阅 |
| 一次性初始化逻辑（`Awake` / `Start` / 构造器） | 补丁只对后续新建对象生效，不会重跑已执行过的初始化 |
| 字段初始化值或修改字段结构 | 通常不刷新已有实例的字段值，需重新进入 Play 或完整编译 |
| 正在执行中的协程 / `async` 方法 | 不保证中途切换为新实现，需待下一次调用生效 |
| 新增文件/类型、修改 `.asmdef` 或编译宏 | 需按窗口提示点击 Recompile 或完整刷新编译 |

两点使用注意：

- 项目保持 Play 时的 Domain Reload 开启（确保每次全新进入 Play 状态干净），运行中改代码用 Hot Reload 补丁避免重载，两者互不冲突。
- 不要同时开启 QFramework LiveCodingKit 的自动重载来替代 Hot Reload，也不要在热改回调里重复注册 QF 模块。
- 停止服务后如果 Unity 不再自动检测脚本变动，检查编辑器 `Auto Refresh` 是否被关闭。

## 批处理测试与构建保护

Hot Reload 的编辑器窗口在 `-batchmode -nographics` 模式下可能报无图形设备错误。`HotReloadEditorEnvironment.cs` 已做自动适配：在批处理启动时通过官方 `Deactivate Hot Reload` 开关临时停用服务，并在正常退出时恢复原来的用户偏好设置。如果批处理被强制中断，重新打开工具窗口检查开关状态即可。
