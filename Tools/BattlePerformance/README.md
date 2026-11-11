# BattleAllocationProbe 原生分配采集

## 概述

为 macOS arm64 Editor／Development Player 的显式性能入口提供当前线程同步分配字节。只读取 Unity 官方 `GC.Alloc` 的 Int64 allocation-size metadata；不把 marker 时间、事件次数或堆存量当字节。最终R12真实macOS Mono Development Player已通过正向校准、12轮完整采样及两pass逐sample工作量核验；测量先完成全部延迟轮，再初始化native并独立测分配。

## 架构

| 入口 | 职责 |
| --- | --- |
| `UnityPluginLoad` | 只缓存 `IUnityProfiler` 和 `IUnityProfilerCallbacks`，普通游玩不注册回调。 |
| `BattleAllocationProbeInitialize` | 显式懒注册 create-marker 回调；SDK 同步回放已有 marker，后建 `GC.Alloc` 也会接入。 |
| `BattleAllocationProbeBegin` | 复位并打开当前线程的 `thread_local` scope。 |
| `GC.Alloc` native callback | 在产生事件的线程累加；没有逐事件托管调用、容器分配或热路径锁。 |
| `BattleAllocationProbeEnd` | 先关闭 scope，再返回字节、事件数和 metadata／协议错误数。 |
| `UnityPluginUnload` | 注销本插件的 create-marker 和所有 marker-event 回调。 |

## 构建与接入

### Step 1：构建 arm64 动态库

```bash
bash /Users/wepie/UnityProjects/ATFramework/Tools/BattlePerformance/build-native.sh
```

默认 SDK：`$HOME/Applications/Unity/Hub/Editor/6000.6.6f1/Unity.app/Contents/Resources/PluginAPI`。可通过 `UNITY_PLUGIN_API_DIR` 指定另一份相同契约的官方头文件目录。脚本使用本机 `xcrun clang++` 和 macOS SDK，只输出 arm64、最低 macOS 11.0，固定 install-name，保留系统加载所需的 Mach-O UUID，执行无时间戳 ad-hoc 签名。不承诺跨工具链二进制一致。

产物：`Assets/unPack/Plugins/BattleAllocationProbe/libBattleAllocationProbe.dylib`。`build/build-evidence.txt` 记录命令、编译器、输入／SDK 头文件 SHA256、架构、导出符号、依赖、产物 SHA256 和结束状态。SDK 原文件不复制、不修改。

插件 meta 禁用 Any Platform，仅启用 OSX ARM64 Editor 和 OSXUniversal ARM64 Standalone。预加载只用于让 Unity 提前调用 `UnityPluginLoad` 并缓存接口；不会因此订阅事件。

### Step 2：使用冻结的三个 C ABI 导出

DllImport 库名固定 `BattleAllocationProbe`，调用约定 `Cdecl`。声明由主会话维护在 Player C# 夹具中，此目录不修改 C#。

| 导出 | 返回／参数语义 |
| --- | --- |
| `int BattleAllocationProbeInitialize()` | 成功 1，否则 0；只检查接口可用与订阅成功，不要求此刻 `Profiler.enabled=true`。可重复调用，成功后不重复注册；注册失败保持失败，等待卸载。 |
| `int BattleAllocationProbeBegin()` | 成功 1，否则 0；要求 Initialize 成功、至少一个 `GC.Alloc` 已接入且 `IUnityProfiler.IsEnabled()!=0`。拒绝嵌套。 |
| `long BattleAllocationProbeEnd(out long allocations, out long invalidMetadata)` | 总字节非负；发生任意 metadata／协议错误则返回 -1。`allocations` 是当前线程 Begin／Single 分配事件数，包含坏 metadata 事件；`invalidMetadata` 是错误事件／协议错误数。 |

必须在同一线程配对 Begin／End，不能跨 `await`、线程切换或帧 yield。重复 End、缺失 Begin、嵌套 Begin、空输出指针、采集中关闭 Profiler 都会失败，不能作为零分配验收。坏元数据按一个事件至少一个错误记录；错误计数自身饱和，禁止整数回绕。

### Step 3：由主 C# 入口控制 Profiler 和正向校准

1. 先完成全部正式延迟轮：`Profiler.enabled=false`，不调用 Initialize，不订阅 native 回调，也不打开 native scope。
2. 延迟轮全部结束后再调用 Initialize并校准；接口可用与实际事件正在产生是两回事。分配 pass 使用 `Profiler.enabled=true`，维持相同完整负载／预热／正式次数。
3. 开启 Profiler 后，先在 scope 外完成 DllImport／帮助方法预热及至少一次真实托管分配，让后建 `GC.Alloc` 接入。若 Begin 仍返回 0，直接报告采集器不可用。
4. 同一主线程验证 empty／64／8192／64；持有数组引用，要求 empty=0、尺寸响应、两次 64 完全相同、`invalidMetadata=0`。对象头／对齐另由目标 Player 实测，不假设 payload 就等于总字节。
5. 日志、CSV、委托创建和结果容器放在 scope 外。异常后保留已完成前缀、phase／sample和失败原因；不把I/O放进测量区间。两pass逐项比较实际工作量，AI64的有界回退与同工作量可比性分别记录。
6. 正常结束、异常、禁用、销毁及退出均恢复入口前的Profiler状态；同线程scope未结束时延后恢复，避免在End前关闭Profiler。所有失败必须保留，不用 `GC.GetTotalMemory` 或进程内存差补位。

## 事件契约与限制

`Begin` 或 `Single` 必须恰有一个 metadata，类型为 `kUnityProfilerMarkerDataTypeInt64`、size=8、ptr 非空、值非负。使用 `memcpy` 读取，避免假设地址对齐。总字节和事件数均检查有符号 64 位溢出。`End` 不重复累计；异常附带 metadata 会报错。未知 event type、缺失 metadata、类型／个数／大小异常均失败。

官方 SDK 明确 `IsAvailable` 与 `IsEnabled` 分离，回调接口可把事件转发给外部 profiler；头文件没有承诺仅注册回调就会在所有全局开关组合下产生 `GC.Alloc`。本实现保守要求 Begin 时 Profiler 已开启，不创建 Recorder，也不自行切换全局开关。额外 marker 激活需求由正向校准回答；构建成功和 Initialize=1 都不能替代校准。关闭 scope 不注销回调，性能进程中显式初始化后一直保留到 UnityPluginUnload；因此全部延迟必须放在Initialize之前，不能以关闭Profiler推断没有回调开销。

R12实际校准为empty=0、64字节数组=96、8192字节数组=8224、重复64=96，分配事件分别为0／1／1／1，metadata错误0。12轮共145200条含预热记录，每pass66000正式样本，两pass工作量全部相等，AI精确计数且无回退；原始CSV及最近秩P95/P99经独立脚本重算通过。此值绑定Unity6000.6.6f1、macOS15.7.3、Apple M4 Pro arm64 Mono；不是所有运行时的对象头大小契约。旧库因缺LC_UUID加载失败的证据保留，当前构建保留系统必需UUID。异常留存及Profiler恢复路径已静态审查，尚未故障注入实跑；Android／iOS／IL2CPP未验证。

## 上游依据与文件

| 文件／文档 | 核验内容 |
| --- | --- |
| 官方安装目录 `IUnityProfilerCallbacks.h` | RegisterCreateMarkerCallback 回放已有 marker 并继续通知新 marker；注册返回 0 成功；UnregisterMarkerEventCallback 的空 marker 可注销本插件全部事件。 |
| 官方安装目录 `IUnityProfiler.h` | `IsAvailable`／`IsEnabled`、Begin／End／Single、Int64 metadata 布局。 |
| [Unity 6000.6 native profiler API](https://docs.unity3d.com/6000.6/Documentation/Manual/LowLevelNativePluginProfiler.html) | `GC.Alloc` metadata 为 Int64 allocation size。 |
| `BattleAllocationProbe.h`／`.cpp` | 三导出、Unity 生命周期、当前线程累计与错误处理。 |
| `build-native.sh` | 唯一本机构建入口，不启动 Unity／Player／性能采样。 |

## 最佳实践

1. 保留两 pass 的独立结果，不能把 Profiler 开销混入原延迟门槛。
2. 先校准再采样，任何负字节、Begin=0 或 invalid 非零均停止放行。
3. 只解释当前线程同步托管分配；不声称覆盖其他线程、原生内存或 GC 后保留内存。
4. SDK 版本、输入哈希或采集器变化后重新校准，不沿用旧版运行时结论。
