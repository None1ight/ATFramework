# NUM 交付与实测记录

本次 NUM 实现、独立差分及纯数值测量完成。最终运行实编当前共同 Core；N01 通过，N02 的纯数值原型完成。
生产表示保留 `checked Int64 + 溢出前 BigInteger 精确回退` 候选。共同 Core 的 L0 完整候选、N03 完整 L1 和 Unity/Player 验收仍由主会话组织，不能据此宣布 P3 或整体性能放行。

## 冻结 API 与实现范围

完整构造签名及接线说明见 [API.md](API.md)。命名空间为 `ATFramework.Battle`。

- `BattleAttributeValues`、`BattleAttributeModifier` 均为不可变 `sealed class`。
- `BattleAttributeValues.FromDefinition(ActorDefinition)` / `FromActorDefinition` 复制现有定义；默认 `CritRate=0`、`CritMultiplier=15000`。
- `BattleAttributeModifier` 支持 `Flat/AddRateBp/MultiplyBp/Override`、`DerivedFlat(...)`、`Metres(...)`、`WithSource(string sourceKey, long instanceId=0)`；没有重复声明来源身份类型。
- `BattleAttributeCatalog.Create(allPotentialModifiers, limits)` 校验全目录保守 DAG，保留完整环路与工作簿/单元格坐标；`GetAffectedAttributes` 返回传递失效闭包。
- `BattleAttributeEvaluator(catalog).Evaluate(basis, activeModifiers)` 返回有效快照；`EvaluateDetailed` 另提供贡献数与发生精确回退的属性数。求值器无可写缓存；移除来源后传剩余贡献重算。
- `BattleAttributeMath.ScaleBasisPoints(int, IEnumerable<int>)` 提供非负整数精确连乘、最后一次 Floor 及 checked int 转换；Context 和 Crit 必须分别调用。
- `BattleRandomStream.FromEncounter(...)`、`Clone()`、`ReserveContext()`；每次预留恰好四个 word。`BattleRandomContext.Clone()`、`NextBoundedUInt32(...)`、`RollProbability(...)` / `RollProbabilityDetailed(...)` 提供隔离的局部随机状态。
- `BattlePcg32.AlgorithmVersion` 固定为 `ATF-BATTLE-RNG-v1`；播种帧、小端顺序、sequence 低 63 位、官方初始化与拒绝采样均归入版本。

生产文件为 `Assets/unPack/Script/Battle/Attributes/` 下 8 个 `.cs`、`Random/` 下 3 个 `.cs`，并补齐这 11 个脚本的 `.meta`。
没有修改现有 ActorDefinition、World、Contracts、效果、项目或 asmdef，没有提交或推送。

## 旧 Core 原型与当前共同 Core

| 证据 | 编译输入 | 用途与限制 |
| --- | --- | --- |
| `artifacts/frozen-core/` | Git 基线 `cad014f29aa9d52e4813d8f69b34a0a4d1cc46d9` 的 27 个 Core 文件，加当时 NUM 源码及测试 | 历史前置原型；不证明当前 Buff/Reaction/World 兼容。该次生产数学尚未做大整数交叉约分优化，不能与最终数据直接作为“仅 Core 版本不同”的性能对照。 |
| `artifacts/current-core/` | 当前 `Assets/unPack/Script/Battle/**/*.cs` 全部 53 个文件，加 6 个测试文件及 2 个 SDK 生成输入，共 61 个 | 本次最终共同 Core 编译与 NUM 验证。没有引用旧 Core 替身。实际逐文件 SHA256 保存在 `build-inputs.txt`。 |

当前完整运行的环境记录时间为 `2026-11-10T14:52:19.657416+00:00`。
运行后在 `2026-11-10T14:54:11.730561+00:00` 核对：61 个编译输入未漂移，全部现存 Battle 源码都在清单中。
`artifact-verification.json` 保存这次核对与 CSV 完整性结果。后续并行修改必须针对新清单重新验证，不能自动继承本次结果。

## 实际运行与数学判定

在工程根目录执行以下命令，退出码为 0：

```sh
dotnet run --configuration Release --project Tests/Standalone/Battle.Numerics.Tests/Battle.Numerics.Tests.csproj
```

实际结果：

```text
NUM core-mode=Current
PASS fixed attribute and scale contracts
PASS PCG official vectors, SHA256 frames, clone/reserve and rejection sampling
PASS N01: 100000 attribute + 100000 scale + 100000 signed-rational cases; seed=20261110
PASS N02 prototype: 720000 retained samples; checksum=0
PASS assertions=1380671
```

`checksum=0` 来自重复测量组的 XOR 抵消；精度由独立逐字段断言和差分判断，不以此校验和代替。

数学固定例包括：

- `100 × 15000/10000 × 15000/10000 = 225`；`1 × 5000/10000 × 20000/10000 = 1`，中间不逐项 Floor。
- Context 与 Crit 分两次调用时，`1 × 1.5` 两阶段分别 Floor 的结果为 1；合为一个阶段的结果为 2。
- `int.MaxValue × 10000/10000` 保持原值；`int.MaxValue × 10001/10000` 抛出 `OverflowException`，不夹成最大伤害。
- 中间值进入 BigInteger 后仍可被后续零倍率归零，或经后续小倍率恢复为较小结果；只检查最终伤害边界。
- 负基础、负倍率、零倍率之后的负倍率和 null 枚举均明确拒绝；两个负倍率也不作为正倍率接受。
- 负有理数 `-1/2 → -1`、`-3/2 → -2`，覆盖 `long.MinValue`、极值抵消、交叉约分及最终 checked 转换。
- 派生 Flat 不提前 Floor；Override 稳定顺序、来源移除、属性上下限、全目录互斥环/自环、米制单位与非有限值均有固定例。

N01 使用独立 BigInteger oracle，执行 100000 组完整属性、100000 组 Scale、100000 组带符号有理数差分，输出及拒绝类型零差异。
失败会写出种子、用例编号与输入；属性贡献和倍率序列另做删除缩减，便于复现。

PCG 固定 `initialState=42, sequence=54` 的官方输出为：
`a15c02b7 7b47f409 ba1d3330 83d2f293 bfa4784b cbed606e`。
同时覆盖 SHA256 ASCII/多字节 UTF8 帧、clone、64 个上下文四 word 预留、延迟隔离、候选副本丢弃、取消不归还、同初态重试、拒绝采样和概率端点不消费。
这些是随机模块契约验证；World 的实际接纳/出队/回滚及抽样排序仍需要共同候选验证。

风格检查命令退出码为 0，检查 17 个 C# 文件，0 项问题：

```sh
dotnet Tools/CodeStyle/bin/Debug/net10.0/CodeStyle.dll check . --scope Tests/Standalone/Battle.Numerics.Tests/style-scope.json --json Tests/Standalone/Battle.Numerics.Tests/artifacts/style.json
```

## N02 原始数据与性能判定

本次机器为 Apple M4 Pro、48 GiB 内存、macOS 15.7.3、arm64、12 逻辑核。
构建命令解析的 SDK 为 `10.0.300`，目标及执行运行时为 `.NET 9.0.7`，Release，`ServerGC=false`。
工程记录 Unity `6000.6.6f1`，本次没有运行 Unity Editor 或 Player。

每组预热 1000 次、正式 10000 次、3 轮；12 种输入 × 2 种求值器 × 3 轮，共保留 720000 个正式样本。
每组轮换测量顺序；目录构建、输入构建、结果校验、CSV 写入和组间主动 GC 均在计时外，正式样本里的自动 GC 与慢样本全部保留。
另有 12 种输入 × 64 个基础值变体，共 768 条精度记录，全部一致。

下表将同输入/同求值器的 3 轮共 30000 样本合并，以 nearest-rank 计算 P95/P99。
CPU 比为 oracle 平均耗时 / 快路平均耗时；分配比为两者平均 bytes/op 之比。完整汇总见 `n02-comparison.csv`。

| 负载 | 贡献数 | 快路 P95 µs | 快路 P99 µs | 快路 bytes/op | oracle CPU 比 | oracle 分配比 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| mixed | 1 | 0.500 | 0.583 | 400 | 1.295 | 3.420 |
| multiply | 1 | 0.500 | 0.583 | 400 | 1.321 | 3.600 |
| dependency | 1 | 0.625 | 0.708 | 400 | 1.092 | 3.420 |
| mixed | 8 | 0.875 | 1.000 | 888 | 0.980 | 2.063 |
| multiply | 8 | 1.334 | 1.458 | 1840 | 0.695 | 1.270 |
| dependency | 8 | 1.417 | 1.542 | 1368 | 0.632 | 1.637 |
| mixed | 32 | 2.875 | 3.333 | 5335.88 | 0.661 | 1.011 |
| multiply | 32 | 6.542 | 8.000 | 11032 | 0.384 | 0.757 |
| dependency | 32 | 5.167 | 6.083 | 8376 | 0.634 | 1.075 |
| mixed | 128 | 18.459 | 21.625 | 37599.50 | 0.582 | 0.859 |
| multiply | 128 | 68.417 | 124.125 | 96520 | 0.234 | 0.644 |
| dependency | 128 | 30.333 | 34.750 | 49176 | 0.617 | 0.996 |

结论：精度合格；当前全 BigInteger 原型在少量贡献时分配为快路的 3.42—3.60 倍，不满足所有负载 CPU 与分配均 ≤1.25 倍的条件。
大规模连乘下 oracle 更快、分配更少；128 连乘快路每次有 1 个属性进入大整数，P99 为 124.125 µs，不能宣称快路始终更快。
因此维持契约默认的 checked Int64 + 精确回退候选，不据此切换生产表示。

本实验的 oracle 使用递归依赖与未约分 BigInteger 总表达式，生产使用准备期拓扑与交叉约分。
比较对象输入及最终语义相同，但两者的求值结构也有差异，不能将耗时差全部归因于数值表示，更不能充当同结构全 BigInteger 生产候选或 L0/L1 的放行证明。
若主会话继续评审全 BigInteger 生产候选，需要对齐求值结构，再完成 L0；N03 完整 L1 另行测量。

原始列含义：

- `fallback_attributes` / `fallback_attributes_per_op` 是同输入生产求值中至少用过一次 BigInteger 的属性数，既不是回退运算次数，也不是 oracle 的回退次数。
- `oracle_unreduced_bits_estimate` 是 oracle 未约分表达式的位数估计，不是生产实际中间最大位数。
- `n02-summary.csv` 为每轮独立摘要，保留 P50/P95/P99/max、总分配和 GC 计数；`n02-comparison.csv` 是本次从 raw 合并得到的后处理结果。

## 产物、复现与遗留

当前共同 Core 证据全部位于 `Tests/Standalone/Battle.Numerics.Tests/artifacts/current-core/`：

- `n02-raw.csv`：720000 个正式样本，不删除慢样本。
- `n02-summary.csv`：72 个测量组；`n02-precision.csv`：768 条精度记录。
- `n02-comparison.csv`：12 组跨轮合并比较。
- `environment.json`：运行时、计时/GC、种子、参数及 NUM 源码 SHA256。
- `build-inputs.txt`：实际共同 Core 编译输入与 SHA256。
- `artifact-verification.json`：清单零漂移、全部输入覆盖和 CSV 行数/精度核对。

只运行固定数学与随机契约：

```sh
dotnet run --configuration Release --project Tests/Standalone/Battle.Numerics.Tests/Battle.Numerics.Tests.csproj -- --fixed-only
```

旧 Core 前置原型入口仍可用：

```sh
dotnet run --configuration Release --project Tests/Standalone/Battle.Numerics.Tests/Battle.Numerics.Tests.csproj -p:NumericsCoreMode=Frozen
```

重新运行会覆盖对应模式的 runner 产物；需要保留已有实验时先备份。Frozen 重新运行会使用当下 NUM 源码，因此不会重现历史优化前的性能数字。
完整 runner 生成 raw/summary/precision/environment/build-inputs；本记录中的 comparison 与 artifact-verification 是随后从本次产物核对生成。

未覆盖的整合项：World 的随机状态接纳/回滚、行动与 Tick 预留时机、按波次/效果/ActorId 的抽样次序、有效资源上限夹取与死亡不复活、既有 ReadyAt/ResolveAt 保持、L0 完整候选、N03 L1、Fork/AI、Unity/Player/IL2CPP。
本模块提供有效值和局部随机状态，不修改这些世界状态入口。父级 `Attributes.meta` / `Random.meta` 位于独占写目录之外，交主会话或 Unity 导入生成。
