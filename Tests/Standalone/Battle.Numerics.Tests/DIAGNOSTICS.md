# NUM-DIAG 交接（2026-11-11）

编译期测量 hook 已完成。仅写 Attributes 和本 Numerics.Tests；未修改共享 Core、Random、Buffs、PERF 工程或其他测试。
N03 使用 P3 已选的 checked Int64 加精确 BigInteger 回退表示验证完整 L1；本任务没有重跑性能，也不新增生产数值双模式。

## PERF 调用契约

在独立诊断构建定义 `BATTLE_NUMERICS_DIAGNOSTICS`，将当前 `Battle/**/*.cs` 与测量入口编入同一程序集。
API 在 `ATFramework.Battle` 命名空间内，所有类型及统计属性均为 `internal`：

```csharp
using (var scope = BattleNumericsDiagnostics.BeginScope())
{
    var preview = runtime.Evaluate(intent);
    BattleNumericsDiagnostics.Statistics statistics = scope.Snapshot;
}
```

准备、初次属性预热和预期基线在 scope 外执行；完整候选调用保留在 scope 内。
用 `-p:BattleNumericsDiagnostics=true` 可以在本测试项目启用符号，该 MSBuild 属性不是生产开关。

| 只读统计属性 | 口径 |
| --- | --- |
| `AttributeEvaluationCount` | 实际进入 Evaluate/EvaluateDetailed 共用重算入口的尝试数；Runtime 属性缓存命中不进入 |
| `EvaluatedAttributeCount` | 已完成属性数，每份完整快照为九个整数和两个米制属性 |
| `ExactFallbackCount` | 两个 Int64 操作数因安全预检失败而实际进入 BigInteger 的算术次数 |
| `BigIntegerAttributeCount` | 已完成且用过 BigInteger 的属性数；同一属性多次提升仍只计一次 |
| `MaximumNumeratorBits` | 真实中间分子绝对幅值的最大位数 |
| `MaximumDenominatorBits` | 真实中间正分母的最大位数 |
| `MaximumIntermediateBits` | 分子、分母峰值的较大者 |

`ScaleBasisPoints` 的 ContextRule／Crit 运算计入提升及位数，不增加属性求值或属性数量。
失败保留已发生的重算尝试、提升和中间位数；失败未完成的属性不计入完成数。
米制 double 本身没有整数位数口径，其精确 AddRateBp 部分照常观测。

每个 scope 从零开始，无 Reset 或全局回调。ThreadStatic 接收者只归创建线程所有；嵌套暂停外层并独立统计，
同线程后进先出 Dispose 恢复外层；异常退出同样恢复。错误线程或释放顺序显式拒绝；合法重复 Dispose 无影响。
Snapshot 是标量复制，读取不清零，不跨 async／Task 传播。

普通构建不包含诊断类型、计数、可变静态开关、回调或计数分配。
位数采集含 BigInteger 幅值字节转换，因此诊断构建不能用于 CPU／分配门槛；正式计时须使用无符号的同源构建。

## 真实中间值覆盖

观测点包括操作数、Ratio 约分前参数、Add 相消前的交叉乘积及和、Multiply 实际交叉约分后的乘积、
实际形成的分母，以及 Floor／米制系数转换的输入；同时覆盖 Int64 与 BigInteger 路径。
不为记录位数额外执行生产算法没有形成的未约分分母乘积，不以夹取后的属性值代替中间值。
零为零位，负数不计符号位，`long.MinValue` 为六十四位。

本次断言包含：

- Int64 加法相消后为 `1/6`，但相消前分子峰值仍为 42 位。
- `Ratio(2^40, 2^39)` 约分为 2，保留原分子 41 位和分母 40 位。
- BigInteger 加法交叉乘积峰值 129 位；分母乘积可达 126 位。
- 三个 `int.MaxValue` 基点乘数再乘零，输出为零但保留分子 93 位、分母 40 位及一次提升。
- 伤害 checked int 超界拒绝、负值 Floor、线程隔离、嵌套及异常恢复。

## 当前共同 Core 正式验证

当前模式显式编译本工作区全部 `Battle/**/*.cs`，没有引用旧 Core DLL 或旧源码快照。
本次未包含 Application／Unity，也没有替代主线程的 Unity／Player 或完整 L1 性能验收。

| 构建与验证 | 结果 | 证据 |
| --- | --- | --- |
| Current 普通构建，固定例、PCG、N01 | 1,372,224 断言通过；诊断类型不存在 | `artifacts/num-diag/current-production.log` |
| Current 诊断构建，同组数学与随机验证 | 1,372,308 断言通过 | `artifacts/num-diag/current-diagnostics.log` |
| Current 诊断专测 | 85 断言通过，包含真实 Runtime.Evaluate | 上一行日志包含全部诊断专测 |
| 普通活动语法比较 | 原有八份 Attributes 源 token 哈希不变；新诊断源活动 token 长度为零 | `artifacts/num-diag/production-token-verification.json` |
| 中文 XML／风格 | 两个编译分支各十二份源、零问题 | `artifacts/num-diag/style-production.json`、`style-diagnostics.json` |

N01 固定种子为 `20261110`：100000 属性、100000 ScaleBasisPoints 和 100000 有符号有理数差分均通过，
测试 oracle 保持独立 BigInteger 实现；本次命令使用 `--skip-benchmarks`，没有重跑 N02 或性能数据。

真实 Runtime 候选在预热后测得：Wait 缓存命中重算为零；自身施加大贡献 Buff 时，
每次完整 Evaluate 重算一次、完成十一项属性、提升两次、一个属性用到 BigInteger、分子峰值 190 位、分母峰值 27 位。
重复两次结果相同，预览没有安装权威 Buff 或替换权威属性缓存。

## 同源绑定

`artifacts/num-diag/source-binding.json` 保存两份编译输入的逐文件 SHA256 和与核验时实时源码的差异。
普通／诊断共 62 份业务和测试源码，其中 Battle 为 54 份、Attributes 为 9 份；两个构建源差异和核验时实时源码差异均为空。
完整编译器输入分别保存在 `current-production/build-inputs.txt` 与 `current-diagnostics/build-inputs.txt`。

按相对路径序排序，以 UTF-8 的 `relative_path|lowercase_sha256` 加 LF 拼接后计算：

| 来源集合 | SHA256 |
| --- | --- |
| 当前 Battle 54 份源 | `8f4624aa03b687d2f38a0465f0ebb64e2ebe4f5e91e04fedecd1e335367eb28a` |
| Attributes 9 份源 | `bdbeb54788d11b767a78a55bea55d059165414a068eefd7a444fc9ae591f2c82` |
| 全部 62 份业务和测试源 | `6940c808e3610e6ed061c16f0227fbb75b2e46a564297e2ec3a08ed3c128c84e` |

工作区有并行 writer，哈希只证明本次捕获的具体候选。PERF 应比较自己的实际编译输入；之后其他 Core 修改须绑定新的清单，
不得把本次清单自动视为后续实时源码。API.md／本说明不参与编译源哈希。

## 可复跑命令

在工程根目录依次执行，bin／obj 分离；代码在 shell 中换行仅为可读性：

```sh
dotnet run --project Tests/Standalone/Battle.Numerics.Tests/Battle.Numerics.Tests.csproj \
  --configuration Release -p:NumericsCoreMode=Current -p:BattleNumericsDiagnostics=false \
  -p:BaseIntermediateOutputPath=obj/production-current/ -p:OutputPath=bin/production-current/ \
  -- --skip-benchmarks \
  --artifact-directory Tests/Standalone/Battle.Numerics.Tests/artifacts/num-diag/current-production

dotnet run --project Tests/Standalone/Battle.Numerics.Tests/Battle.Numerics.Tests.csproj \
  --configuration Release -p:NumericsCoreMode=Current -p:BattleNumericsDiagnostics=true \
  -p:BaseIntermediateOutputPath=obj/diagnostics-current/ -p:OutputPath=bin/diagnostics-current/ \
  -- --skip-benchmarks \
  --artifact-directory Tests/Standalone/Battle.Numerics.Tests/artifacts/num-diag/current-diagnostics
```

用 `--diagnostics-only` 替换 `--skip-benchmarks` 可只运行诊断断言；该模式不覆盖已有差分或性能产物。

## Frozen 前置边界

旧 Core 原型固定 revision 为 `cad014f29aa9d52e4813d8f69b34a0a4d1cc46d9`。
本次 Frozen 诊断前置验证 1,372,287 断言通过，只证明数值／随机／作用域契约；它没有当前 Buff Runtime 候选场景，
不能作当前完整 Core 或 N03 的证明。正式结果以上述 Current 双构建为准。
