# BattleAllocationProbe 原生分配采集插件

面向 **macOS arm64** Editor / Development Player 的低开销托管分配统计插件，通过 Unity 官方低级 Native Profiler API 订阅 `GC.Alloc` 的 `Int64` 分配字节元数据，统计当前线程同步区间内的精确分配字节数。

## 设计与生命周期

插件不会在普通游玩时挂钩任何 Profiler 回调，仅在性能测试显式初始化后启用：

| 入口 | 职责 |
|---|---|
| `UnityPluginLoad` | 仅缓存 `IUnityProfiler` 与 `IUnityProfilerCallbacks` 指针，不注册任何回调 |
| `BattleAllocationProbeInitialize` | 懒注册 create-marker 回调，接入已有及后续创建的 `GC.Alloc` marker |
| `BattleAllocationProbeBegin` | 复位并打开当前线程的 `thread_local` 统计作用域（拒绝嵌套） |
| `GC.Alloc` 原生回调 | 直接在产生分配的线程累加字节与事件数，无托管回调、无容器分配、无热路径锁 |
| `BattleAllocationProbeEnd` | 关闭作用域并返回总字节、事件数与元数据/协议错误数 |
| `UnityPluginUnload` | 注销本插件的全部 marker 与事件回调 |

## 构建方法（macOS arm64）

在仓库根目录执行：

```bash
bash Tools/BattlePerformance/build-native.sh
```

- 默认读取 Unity 6000.6.6f1 安装目录下的 `PluginAPI` 头文件，可通过环境变量 `UNITY_PLUGIN_API_DIR` 覆盖路径。
- 使用本机 `xcrun clang++` 输出 arm64 动态库（最低 macOS 11.0，保留 Mach-O UUID 并做 ad-hoc 签名），产物位于 `Assets/unPack/Plugins/BattleAllocationProbe/libBattleAllocationProbe.dylib`。
- 插件 `.meta` 已限定仅在 OSX ARM64 Editor 与 OSXUniversal ARM64 Standalone 下生效。

## C ABI 导出契约

DllImport 库名固定为 `BattleAllocationProbe`，调用约定 `Cdecl`：

| 导出函数 | 语义 |
|---|---|
| `int BattleAllocationProbeInitialize()` | 返回 `1` 成功、`0` 失败；可幂等重复调用 |
| `int BattleAllocationProbeBegin()` | 返回 `1` 成功、`0` 失败；要求已初始化、已接入 `GC.Alloc` 且 `Profiler.enabled == true`，拒绝嵌套 |
| `long BattleAllocationProbeEnd(out long allocations, out long invalidMetadata)` | 返回非负总字节数；发生任意协议或元数据错误时返回 `-1` |

## 测量与校准要求

1. **延迟与分配分两轮测**：先在 `Profiler.enabled = false` 且未调用 `Initialize` 的前提下跑完所有延迟采样轮，再开启 Profiler、初始化插件并单独跑分配采样轮，避免回调开销污染延迟数据。
2. **先做正向校准**：开启 Profiler 后，先在作用域外触发一次预热分配让 `GC.Alloc` 接入，再在同一主线程校验空操作、`64B`、`8192B` 和重复 `64B` 数组分配，确认空操作为 `0`、两次 `64B` 结果一致且 `invalidMetadata == 0`。
3. **单线程配对**：`Begin` / `End` 必须在同一线程配对，不可跨 `await`、线程切换或帧 `yield`；日志与结果容器操作放在作用域外，退出或异常时恢复原始 `Profiler.enabled` 状态。
4. **适用范围**：只统计当前线程同步托管分配字节，不覆盖其他线程、原生 C++ 内存或 GC 堆存量；目前仅适配 macOS arm64（Windows / Android / iOS / IL2CPP 未支持）。

## 关键文件

- `Tools/BattlePerformance/BattleAllocationProbe.h` / `.cpp`：原生插件实现
- `Tools/BattlePerformance/build-native.sh`：macOS arm64 构建脚本
- `Assets/unPack/Script/Unity/Battle/Verification/BattleBuffPlayerPerformance.cs`：Player 侧 C# 性能采集夹具
- `Tests/Standalone/Battle.Performance.Tests/`：纯 C# 性能基准测试工程
