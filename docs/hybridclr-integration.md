# HybridCLR 预接入说明

当前项目完成了 HybridCLR `v9.0.3` 的 **Editor / Mono 预接入**：已固定官方包版本、划出独立热更新程序集 `ATFramework.HotUpdate`、打通反射启动链路，并可独立编译业务 DLL。**原生 IL2CPP 热更新尚未启用**，不要把 Editor 或 Mono Player 运行正常等同于 IL2CPP 热更新已生效。

## 当前配置与未启用原生的原因

| 项 | 当前状态 |
|---|---|
| Unity 版本 | `6000.6.6f1` |
| HybridCLR 包 | `com.code-philosophy.hybridclr` `v9.0.3`（Commit `6cadd24d101f4cbd00cd80190106f6621132d24d`） |
| 原生开关 | `ProjectSettings/HybridCLRSettings.asset` 中 `enable = 0`、`useGlobalIl2cpp = 0` |
| 热更新程序集 | `ATFramework.HotUpdate`（`autoReferenced = false`） |

**原生阻塞原因**：HybridCLR `v9.0.3` 的官方安装器按 Unity 主、次版本精确匹配，支持列表仅包含 `2022.3.x`、`6000.0.x`、`6000.3.x`，不包含 `6000.6.x`（不能强行套用 `6000.3` 的 `libil2cpp`）。在升级到官方明确支持 Unity 6.6 的 HybridCLR 版本（或切换兼容 Unity 版本）并配齐目标平台 IL2CPP 构建环境之前，保持 `enable = 0`。

## 程序集边界与反射入口

```text
允许的编译依赖：
  ATFramework.HotUpdate  → ATFramework.Application → ATFramework.Battle.Core / QFramework
  ATFramework.Unity      → ATFramework.Application / Battle.Core / Presentation / Luban / QFramework

禁止的依赖：
  ATFramework.Unity      ✕→ ATFramework.HotUpdate
```

- `ATFramework.Unity` 不直接引用 `ATFramework.HotUpdate`，而是在启动时通过 `HotUpdateEntryPoint.Run()` 按程序集名反射调用 `ATFramework.HotUpdate.GameEntry.Start()`。
- `GameEntry.Start()` 负责把 `BattleSessionSystem` 注册进 `GameArchitecture` 并发送应用就绪命令。如果反射找不到程序集或入口方法，会直接抛出异常，不会静默跳过。
- 新增需要跨基础包和热更新层共享的接口或数据结构时，应放在 `ATFramework.Application` 或 `ATFramework.Battle.Core` 中。

当前在 Editor 和 Mono Player 模式下，`HotUpdateEntryPoint` 直接从已加载的进程程序集中查找 `ATFramework.HotUpdate`，尚未包含远端下载、动态 `Assembly.Load(byte[])` 或补充 AOT 元数据流程。

## 常用编辑器菜单与编译命令

- **恢复预接入配置**：`ATFramework > HybridCLR > 配置预接入`（设置 `enable = false` 并登记 `ATFramework.HotUpdate`；未来启用原生模式后不要再点此菜单覆盖配置）。
- **独立编译热更新 DLL**：`ATFramework > HybridCLR > 编译热更新 DLL`，产物输出在 `Library/HybridCLR/HotUpdateDlls/<BuildTarget>/ATFramework.HotUpdate.dll`（注意 HybridCLR 9.x 产物在 `Library/HybridCLR`，不是旧版的根目录 `HybridCLRData`）。
- 命令行编译入口：`ATFramework.Editor.HybridCLRIntegration.CompileHotUpdateDlls`。

## 未来启用原生 IL2CPP 热更新的检查清单

当 Unity 与 HybridCLR 版本兼容且目标平台 IL2CPP 工具链就绪后，按以下顺序启用：

1. 通过 `HybridCLR > Installer` 安装对应版本的本地运行时，在 `HybridCLRSettings` 中开启 `enable = true`，并将脚本后端切至 IL2CPP。
2. 执行 `HybridCLR > Generate > All`，生成裁剪保留、桥接函数和泛型共享代码。
3. 在 `HotUpdateEntryPoint.Run()` 之前接入 DLL 与同基础包匹配的 AOT 元数据加载流程（先补充元数据，再动态加载热更新程序集，最后走现有反射入口）。
4. 构建 IL2CPP Player，验证热更新程序集确实被排除出 AOT，并在不重打基础包的前提下替换 DLL 验证行为更新。

## 测试与关键文件

- EditMode `HotUpdateAssemblyBoundaryTests`：检查基础程序集没有反向引用 `ATFramework.HotUpdate`。
- PlayMode `QFrameworkIntegrationTests`：验证反射入口能正常执行并触发应用就绪事件。
- 关键文件：`ProjectSettings/HybridCLRSettings.asset`、`Assets/unPack/Editor/HybridCLRIntegration.cs`、`Assets/unPack/Script/Unity/HotUpdateEntryPoint.cs`、`Assets/unPack/Script/HotUpdate/GameEntry.cs`。
