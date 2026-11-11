# NUM 公共 API（冻结，2026-11-10）

## NUM-DIAG 编译期 API（冻结，2026-11-11）

只在同一程序集定义 `BATTLE_NUMERICS_DIAGNOSTICS` 时存在，所有类型均为 internal。
PERF 的独立诊断 target 须将当前 `Battle/**/*.cs` 与自己的入口编入同一程序集；普通生产构建不保留类型、开关或统计调用。

```csharp
using (var scope = BattleNumericsDiagnostics.BeginScope())
{
    var preview = runtime.Evaluate(intent); // 准备和预热在 scope 外完成。
    BattleNumericsDiagnostics.Statistics statistics = scope.Snapshot;
}

// Statistics 的全部只读属性：
long AttributeEvaluationCount;  // 实际 Evaluate/EvaluateDetailed 共用重算入口次数；Runtime 缓存命中不进入。
long EvaluatedAttributeCount;  // 已完成属性数，含九个整数与两个米制值。
long ExactFallbackCount;       // 两个 Int64 操作数因预检失败实际提升 BigInteger 的算术次数。
long BigIntegerAttributeCount; // 已完成且使用过 BigInteger 的属性数，不等同于提升次数。
int MaximumNumeratorBits;      // 真实中间分子幅值峰值，含相加前交叉乘积和约分前数值。
int MaximumDenominatorBits;    // 真实中间分母幅值峰值。
int MaximumIntermediateBits;   // 上述二者较大值。
```

`BeginScope` 即从零开始，无额外全局 Reset。嵌套 scope 独立计数，Dispose 恢复外层，必须同线程后进先出；
不跨 async／Task 传播。Snapshot 复制标量，退出后仍可保存读取，读取不清空计数。
求值失败保留已发生的重算／提升／中间位数，未完成属性不增加属性数。
`ExactFallbackCount` 和位数包含 scope 内 `ScaleBasisPoints` 的 ContextRule／Crit 算术；该方法不增加属性求值次数。
位数按绝对幅值计算，零为 0 位；负数不计符号位，`long.MinValue` 为 64 位。米制 double 运算不适用整数位数；
其精确 AddRateBp 乘区仍计入。

诊断构建采集路径统计；CPU／分配须用无 define 构建，两者绑定同份源文件 hash。
N03 验证 P3 已选 hybrid 的完整 L1 门槛；1.25 倍只约束选择全 BigInteger 时的比较，不增加生产双模式。

当前共同 Core 的普通／诊断双构建已通过；实际候选、差分、同源哈希及命令见 [DIAGNOSTICS.md](DIAGNOSTICS.md)。

## 属性与随机 API

全部类型位于 `ATFramework.Battle`；生产文件仅在 `Battle/Attributes/` 和 `Battle/Random/`。
`BattleAttributeValues` 和 `BattleAttributeModifier` 都是不可变 `sealed class`，不定义 SourceIdentity/SourceHandle。

```csharp
public enum BattleAttributeId
{
    MaxHp, MaxEp, Attack, MagicAttack, Defense, MagicDefense, Speed,
    CritRate, CritMultiplier, MovementBudget, AttackRange
}
public enum BattleModifierOperation { Flat, AddRateBp, MultiplyBp, Override }

public BattleAttributeValues(
    int maxHp, int maxEp, int attack, int magicAttack, int defense,
    int magicDefense, int speed, double movementBudget, double attackRange,
    int critRate = 0, int critMultiplier = 15000);
public static BattleAttributeValues BattleAttributeValues.FromActorDefinition(ActorDefinition definition);
public static BattleAttributeValues BattleAttributeValues.FromDefinition(ActorDefinition definition);
// 同名只读属性；整数索引器 this[BattleAttributeId]；米制 GetMetres(BattleAttributeId)。

public BattleAttributeModifier(
    BattleAttributeId attribute, BattleModifierOperation operation, long value,
    string definitionId, string sourceKey, long instanceId = 0, int priority = 0,
    BattleAttributeCoordinate coordinate = null);
public static BattleAttributeModifier BattleAttributeModifier.DerivedFlat(
    BattleAttributeId targetAttribute, BattleAttributeId sourceAttribute, long coefficientBp,
    string definitionId, string sourceKey, long instanceId = 0, int priority = 0,
    BattleAttributeCoordinate coordinate = null);
public static BattleAttributeModifier BattleAttributeModifier.Metres(
    BattleAttributeId attribute, BattleModifierOperation operation, double value,
    string definitionId, string sourceKey, long instanceId = 0, int priority = 0,
    BattleAttributeCoordinate coordinate = null);
public BattleAttributeModifier BattleAttributeModifier.WithSource(string sourceKey, long instanceId = 0);
```

米制 Flat/Override 使用 `Metres`；米制 AddRateBp/MultiplyBp 仍用整数构造器，值为无量纲 BP。
派生 Flat 只读取本角色有效整数，`source * coefficientBp / 10000` 不提前取整。
每层使用独立 InstanceId；WithSource 生成新实例，保留完整定义、系数和原始坐标。

```csharp
public static BattleAttributeCatalog BattleAttributeCatalog.Create(
    IEnumerable<BattleAttributeModifier> allPotentialModifiers,
    IEnumerable<BattleAttributeLimit> limits = null);
public BattleAttributeEvaluator(BattleAttributeCatalog catalog = null);
public BattleAttributeValues BattleAttributeEvaluator.Evaluate(
    BattleAttributeValues basis, IEnumerable<BattleAttributeModifier> modifiers);
public BattleAttributeEvaluation BattleAttributeEvaluator.EvaluateDetailed(
    BattleAttributeValues basis, IEnumerable<BattleAttributeModifier> modifiers);
public IReadOnlyList<BattleAttributeId> BattleAttributeCatalog.GetAffectedAttributes(BattleAttributeId changed);
public static int BattleAttributeMath.ScaleBasisPoints(int basis, IEnumerable<int> multiplierBp);
```

有派生项时，先把整个冻结目录的潜在修饰交给 Create；包含互斥内容的全部依赖，只拓扑排序一次。
活动修饰通过 WithSource 重绑来源不改变图身份。无目录默认只接受无派生修饰。
Evaluate 为纯计算，不共享可写缓存；来源移除后传剩余列表重算。
Detailed 返回 `Values / BigIntegerAttributeCount / ModifierCount`。
Cycle 异常为 `BattleAttributeDependencyException`，`Code / Cycle` 保留完整属性与定义、字段、工作簿坐标。
`BattleAttributeLimit(attribute, minimum, maximum)` 可收紧默认整数上下限。
ContextRule 对全部倍率调用一次 ScaleBasisPoints，随后 Crit 再调用一次；超 int 范围抛 OverflowException。
本模块不改现有伤害取整、资源夹取或已经建立的时间排程。

```csharp
public BattlePcg32(ulong initialState, ulong sequence);
public const string BattlePcg32.AlgorithmVersion = "ATF-BATTLE-RNG-v1";
public uint BattlePcg32.NextUInt32();
public uint BattlePcg32.NextBoundedUInt32(uint bound);
public BattlePcg32 BattlePcg32.Clone();

public static BattleRandomStream BattleRandomStream.FromEncounter(
    ulong runSeed, uint encounterOrdinal, string encounterId);
public BattleRandomStream(BattlePcg32 initialState);
public BattleRandomStream BattleRandomStream.Clone();
public BattleRandomContext BattleRandomStream.ReserveContext();
// 主流 State/Increment/WordsConsumed/ReservedContexts 均只读。

public BattleRandomContext BattleRandomContext.Clone();
public uint BattleRandomContext.NextBoundedUInt32(uint bound);
public bool BattleRandomContext.RollProbability(int probabilityBp);
public BattleProbabilityRoll BattleRandomContext.RollProbabilityDetailed(int probabilityBp);
// 上下文 ContextId/State/Increment/WordsConsumed/LogicalSamples 均只读。
```

主流每次 ReserveContext 恰好消耗四个 uint，低 word 在前，后两 word 组装 sequence 并取低 63 位。
调用方仅在合法行动接纳或有效 Tick 出队时 reserve；预览/事务在 Clone 上执行，取消不归还分配。
延迟行动保存本地 Context，派生波次继续用它；不同 Context 与主流互不消费。
0/10000 BP 不抽样，不增加 LogicalSamples；一般概率用 bound=10000 的拒绝采样。
Detailed 保留算法版本、上下文身份、逻辑序号、word 区间、样本及命中结果。

独立 csproj 默认 `NumericsCoreMode=Current`，实编当前 `Battle/**/*.cs`。
`-p:NumericsCoreMode=Frozen` 从固定 git 基线提取旧 Core，只作前置原型；两类证据保存在不同目录。
主会话负责现有 World/asmdef/项目接线，当前源实际参与编译的 SHA256 清单保存为 `build-inputs.txt`。
