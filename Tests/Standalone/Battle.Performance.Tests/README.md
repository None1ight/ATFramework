# Buff 共同候选性能与保留内存测量

## 概述

本入口直接编译当前 `Assets/unPack/Script/Battle/**/*.cs`，调用真实 Runtime 的 Fork、重算、快照、完整 Evaluate、AI Plan 和 Submit。
只在本目录保存程序、构建产物和 CSV；不引用 LuBan、Application、Unity 或已有测试项目。

门槛来自 `CONTRACTS.md` C13 和 `VALIDATION.md` N03—N06、L0—L4。失败、回退和慢样本全部保留。
这是 macOS / CoreCLR Standalone 证据；Unity、Player、IL2CPP 和设备尚未在此入口验证。

## 架构

| 部分 | 实际行为 | 证据 |
| --- | --- | --- |
| 编译输入 | 将 Battle 源文件直接编入同一程序集，运行前后保存当前文件摘要 | `compiled-sources.csv`、`compiled-core-sources.csv`、`candidate-inputs.csv` |
| 负载准备 | 真实 Runtime 创建世界，生产 Apply 安装 Buff、层、modifier、binding 和 tick / expiry 排程 | `workloads.csv` |
| 候选测量 | 原样委托内置伤害／治疗处理器，记录完成根效果；调用真实 Evaluate / EvaluateForPlanning | `latency.csv`、`summary.csv` |
| 保留内存 | 真实 Submit 刷新、替换、移除、恢复；公开清理后在调用栈外完整 GC | `retention-work.csv`、`retention.csv` |
| 门槛 | 每轮独立判断；缺少证明不放行，退出码非零 | `gates.csv`、`failures.csv`、`run-status.csv` |

## 执行共同候选

### Step 1: 在共同候选落盘后构建

```sh
cd /Users/wepie/UnityProjects/ATFramework
dotnet build /Users/wepie/UnityProjects/ATFramework/Tests/Standalone/Battle.Performance.Tests/Battle.Performance.Tests.csproj -c Release --nologo
```

构建前后复核 Compile 输入及 csproj 的 SHA-256。编译期间输入变化会使构建失败，重新构建当前文件即可；不回退任何 writer 的修改。
编译清单嵌入运行程序集。结果始终绑定该清单；运行期间源码变动不会被冒记为本轮编译输入。

### Step 2: 执行完整矩阵

```sh
dotnet run --no-build -c Release --project /Users/wepie/UnityProjects/ATFramework/Tests/Standalone/Battle.Performance.Tests/Battle.Performance.Tests.csproj -- --suite all
```

默认新建本目录的 `results/<UTC时间戳>/`，不会覆盖旧实验。也可传 `--output` 指定本项目内尚不存在的新目录。
L3 保留了完整规模和真实时间轴，当前实现很慢；命令持续执行时查看已落盘的原始 CSV，不按低耗时的提前回退判定通过。

### Step 3: 分组定位或复测

同一次 build 后，可按下表依次运行；正式测量不要相互并行。各组都会先核对 L0—L3 数量、完整反应和权威状态隔离。

| `--suite` | 内容 | 正式规模 |
| --- | --- | --- |
| `fixtures` | 数量、真实 Fork 隔离、候选事实、RNG／身份不变 | 每负载完整候选审计 |
| `ai-fixtures` | 每种地形各一次真实 whole decision，审计工作量 | 不产生 N05 耗时／分配验收 |
| `micro` | L0—L3 的 Fork、强制重算、快照、完整候选及 N03 准入诊断 | 每项三轮，每轮预热 1000＋正式 10000 |
| `ai` | 实际 whole decision，分别请求 16／64 候选 | 每项三轮，每轮预热 100＋正式 1000 |
| `retention` | L2／L3 刷新、替换、移除、恢复及清理后的保留内存 | 每负载三轮；每轮预热 1000，正式 10000／20000／30000 根检查点 |
| `diagnostics` | 同一 L1 的 Actor／TryActor／Buff／Actors／时间轴／Snapshot／CaptureBefore／完整 Evaluate，共 12 项 | 每项三轮，每轮预热 1000＋正式 10000；不替代门槛 |
| `allocations` | PERF 独立编译中为真实 Core 同步方法体计数，保存调用边与独占分配 | 完整 Evaluate 三轮，每轮预热 1000＋正式 10000；仅定位，不采验收耗时 |
| `numerics` | 独立诊断编译的 L1 完整攻击／刷新，记录 NUM scope | 每场景三轮，每轮预热 1000＋正式 10000；仅统计，不采 CPU／分配 |

退出码：`0` 表示本组已执行的门槛全部通过；`1` 表示有 FAIL；`2` 表示有 BLOCKED 或入口参数错误。
`ai`／`ai-fixtures` 可选 `--ai-candidates 16` 或 `64`，只选择原规格整组，不覆盖次数、查询预算或时钟。
`fixtures` 或 `diagnostics` 的 0 不表示 N03—N06 全部通过。N02 已否决全 BigInteger 并选定 checked Int64＋BigInteger 精确回退（hybrid）。
N03 验证这个已选表示的完整 L1 正常门槛；1.25 倍条件仅适用于选择全 BigInteger 的情况，不要求生产双模式开关。
NUM 编译期 hook 已接入。普通 `all` / `micro` 会先记录全部实测门槛；已知 N04 失败使 N03 同样 FAIL，
普通门槛通过但缺数值统计时保持 BLOCKED。N03 的完整合并结论由下面的同源诊断运行形成。

### Step 4: 同源诊断与普通数据连接

共同冻结候选落盘后，先后构建两种模式；在主释放同机窗口后，按普通全矩阵、诊断统计的顺序运行。
以下输出目录必须尚不存在；新候选换新目录，不覆盖历史 CSV。构建及正式采样都不要与主的 Unity／Player 性能采样并行。

```sh
cd /Users/wepie/UnityProjects/ATFramework
dotnet build Tests/Standalone/Battle.Performance.Tests/Battle.Performance.Tests.csproj -c Release --nologo --no-incremental -p:NumericsDiagnostics=false
dotnet build Tests/Standalone/Battle.Performance.Tests/Battle.Performance.Tests.csproj -c Release --nologo --no-incremental -p:NumericsDiagnostics=true
dotnet Tests/Standalone/Battle.Performance.Tests/bin/Release/net9.0/Battle.Performance.Tests.dll --suite all --output /Users/wepie/UnityProjects/ATFramework/Tests/Standalone/Battle.Performance.Tests/results/frozen-production
dotnet Tests/Standalone/Battle.Performance.Tests/bin/numerics/net9.0/Battle.Performance.Tests.dll --suite numerics --baseline /Users/wepie/UnityProjects/ATFramework/Tests/Standalone/Battle.Performance.Tests/results/frozen-production --output /Users/wepie/UnityProjects/ATFramework/Tests/Standalone/Battle.Performance.Tests/results/frozen-numerics
```

普通全矩阵即使遇到 N03／N04 失败仍执行其余组；其非零退出码应保留，再单独运行诊断命令，不能用 `&&` 跳过诊断。
诊断构建默认独占 `bin/numerics/net9.0/` 和 `obj/numerics/`，只能运行 `fixtures` / `numerics`；
普通构建拒绝 `numerics`。因此诊断位数收集的额外分配不会混入正式性能样本。

`--baseline` 检查普通样本已完成、三轮与预热／正式次数完整，核对 Core、Program、csproj、运行时、CPU／内存、GC 和源码漂移。
它使用普通样本的原 N04 门槛，数值统计只来自同源诊断构建。没有普通基线或不同源时不能得到 N03 PASS。
NUM 的 `ExactFallbackCount` 是两个 Int64 操作数预检失败时的实际提升次数；大整数属性数及分子／分母峰值另列。
scope 每次只含一次真实 Evaluate，预热与正式样本各自独立，准备、CSV 和快照身份检查不进入 scope。

攻击候选可能全部命中属性缓存，此时重算／提升为零是实际结果。附加的真实刷新候选覆盖缓存失效和完整重算，
仍从精确 L1 初态开始并返回可用候选，不修改权威状态。刷新诊断不能冒充攻击候选的 CPU／分配结果。

## 负载与实际工作量

| 负载 | 角色数 | 每角色 Buff／层／Modifier／binding | 永久 Modifier |
| --- | --- | --- | --- |
| L0 | 4 | 0／0／0／0 | 0 |
| L1 | 4 | 8／24／32／8 | 8；另有 24 个逐层贡献 |
| L2 | 4 | 16／64／96／32 | 32；另有 64 个逐层贡献 |
| L3 | 64 | 32／128／128／64 | 0；128 个逐层贡献 |

每个 Buff 含有效 tick / expiry 排程。属性贡献覆盖平加、BP 加算、BP 连乘及 Attack→Defense 派生依赖，全部使用生产数学。
Buff 反应是 DamageDealt→自身 Heal(1)，默认 `oncePerRoot=true`，没有 false 递归依赖。
单次完整攻击应产生 1 个伤害事实，另执行当前攻击者的 0／8／32／64 个反应；所有角色的绑定仍参与规则考察。
L3 为 4096 个活动绑定，保持 C13 原预算，不提高单候选 64 反应／256 结果／4096 规则考察限制。

Wait 使用生产 Heal(0) 作为完整合法移动评估的计数标记；原内置处理器原样委托，不实现替代结算。
开放空间端口返回实际几何直线路径，生产仍校验移动距离、占位、目标、视线及 AI 查询预算。

L4 的目标负载仍是 L1 世界、16 合法移动点×每点 2 有效目标，至少 48 次实际核心评估；另请求 64 点。
AI 保持真实时钟、默认 100 ms、512 查询和 64 个生成候选上限，禁止暂停时钟、提高预算或减少评估后放行。
AI16 使用固定静态地形：内片为半径 6.25 米、左边界 -0.25 米的圆片，外片从半径 8.5 米开始，按角色半径内缩；
逐线段检查地表，不以调用序号截取候选。自然生成 49 点，其中原点与前三圈组成 16 个合法落点，每点两个有效目标。
实际需要 49 次移动尝试＋32 次目标评估＝81 次 Evaluate；超出最低 48 次的工作仍全部执行。

AI64 使用原开放平面，维持 64 点请求和生产默认预算。当前四角色／两个敌人的规划器最多生成
1 原点＋32 局部点＋16 敌周点＋2 路径点＝51 点；旧单次审计实际 35 个合法移动、70 次有效目标、121 次 Evaluate，无回退。
`VALIDATION.md:134` 对 AI64 只要求另报有界结果，没有要求生成 64 个合法点。入口保留每轮 100 预热＋1000 正式、三轮；
按默认预算内有界结束、权威隔离和选中意图可真实提交判定观测成功，逐样本明示请求／生成／合法／目标／Evaluate／回退／查询／时间。
正常预算或超时回退如实保留，不据此宣称完成 64 个合法点；异常回退及不可提交结果仍失败。AI16 的足量工作和无回退门槛不变。

选中意图按值去重，在计时、分配与进程 CPU 区间结束后，用同初态的新建真实 Runtime 执行 `BattleAiPlanner.Submit`；
提交审计不混入 whole decision 或其 Evaluate 计数。规划前后另核对权威世界、RNG 和递增序号的完整摘要。
旧 `results/20261110T163052260Z` 的 AI64 FAIL 来自夹具额外要求 `Movements==64`，该判定无效，不能作为生产功能失败或要求生产加点的证据；
保留原 CSV，其实际 51／35／70／121 工作量仍可查，更新判定后的短审计和共同冻结后的正式样本另存新目录。

压力根按每角色独立的四步周期执行 refresh / replace / remove / restore。检查点通过 `requiredTag:"perf.active"` 清理 Buff，再完整 GC。
清理根、初态安装次数与正式根分开记录；不手工清除生产缓存、历史排程、RNG 或递增身份。
活动对象数是当前世界领域图数量，另抽查退役 Buff 的弱引用；不声称 CLR 全堆对象普查。

## 门槛速查

| ID | 放行条件 | 当前可测性 |
| --- | --- | --- |
| N03 | 所选 hybrid 满足完整 L1 正常门槛，记录实际重算、回退、CPU、分配和真实最大中间位数；全 BigInteger 的 1.25 倍条件当前不适用 | R8普通＋同源NUM组合通过；保留普通原始BLOCKED行 |
| N04 Fork | L1 P95≤0.5 ms、P99≤1 ms、单次分配≤128 KiB | R8正式三轮通过；最大14512B |
| N04 Evaluate | L1 P95≤2 ms、P99≤4 ms、单次分配≤512 KiB | R8全部六条正式L1记录通过；最大120072B |
| N05 AI16 | 足量工作，无回退；P95≤50 ms、P99≤100 ms、每决策分配≤16 MiB | R8正式三轮通过；49生成／16合法／32目标／81 Evaluate，无回退 |
| N05 AI64 | 64 请求，默认预算内有界结束、隔离与真实可提交；单列实际工作量及回退 | R8正式三轮通过；51生成／35合法／70目标／121 Evaluate，无回退，不代表64合法点 |
| N06 | L2／L3 后两检查点完整 GC 后保留字节绝对差≤5%，活动图恢复，失效排程不无界增长 | R8的L2／L3各三轮通过；20k→30k均+224B，最大增长0.004439% |

P50／P95／P99 使用最近秩 `ceil(p*N)`，每轮分别统计。门槛使用正式操作的最大分配，同时保留均值和总量。
分配来自当前线程同步调用的 `GC.GetAllocatedBytesForCurrentThread`；GC 次数和进程 CPU 分开记录。
N06 取 `abs(retained30k-retained20k)/retained20k`，并核对活动图、退役对象及生产压缩阈值；不删除失败轮。

## 原始 CSV 与输入身份

| 文件 | 主要字段或用途 |
| --- | --- |
| `latency.csv` | 每次预热／正式延迟、分配、GC、成功、请求／生成点数、完成移动／目标根效果、Evaluate 次数、回退、Planner 查询／耗时／有界／可提交／隔离 |
| `summary.csv` | 每轮样本数、分位数、最坏值、平均／最大／总分配、GC、进程 CPU、失败／回退及工作量范围 |
| `workloads.csv` | 实际逐角色规模、完整候选事实、独立重算审计和隔离；普通构建的完整数值字段明确 unavailable |
| `ai-workloads.csv` | 单次 AI 夹具的请求点、实际生成、合法移动、有效目标、Evaluate、回退、查询／时间／有界／可提交／隔离和候选 hash |
| `numerics-fixture.csv` | 诊断 fixture 的一次真实 L1 刷新重算探针；不是三轮 N03 结果 |
| `numerics.csv` | 逐次独立 scope 的攻击／刷新候选重算、完成属性、提升、大整数属性、分子／分母／中间位数及失败 |
| `baseline-binding.csv` | 同源普通运行各证据文件的 SHA256；数值诊断不复制或代替普通性能数据 |
| `allocation-method-map.csv` | 诊断方法 ID、原始源码路径／行号、类型／方法、计数覆盖状态 |
| `allocation-samples.csv` | 每次完整 Evaluate 的实际字节、独占归因字节总和、scope 次数、事实／根攻击数及失败 |
| `allocation-methods.csv` / `allocation-edges.csv` | 每轮／阶段的方法及 caller→callee 次数、累计／独占字节；父子累计字节不能相加 |
| `allocation-parity.csv` | 同输入普通诊断与插桩诊断的正式最大／总分配是否逐字节相等；差异保留 FAIL |
| `retention-work.csv` | 每根的阶段、actor、能力、接纳结果、排程数、ActionId、RNG 上下文序号 |
| `retention.csv` | GC 检查点托管字节、堆／碎片／提交字节、领域图数量、失效排程、退役对象和四类根累计量 |
| `gates.csv` / `failures.csv` | 原始门槛和异常；新入口逐门槛刷新，保留失败而不覆盖标准 |
| `run-status.csv` | started / completed；只有 started 代表尚未完成或被中断，不能当完整通过 |
| `environment.csv` | CPU、内存、OS、SDK、运行时、GC、采样配置、命令、契约 hash、Git 和输入漂移 |
| `candidate-inputs.csv` | 编译时 Program、csproj 和 Core 摘要 |
| `compiled-core-sources.csv` | 仓库相对 Battle 路径及 SHA-256，按 Ordinal 排序；UTF-8 无 BOM、LF |
| `compiled-sources.csv` | 编译时全部直接输入；旧版绝对路径清单继续保留 |
| `start-sources.csv` / `end-sources.csv` | 运行时当前文件；与编译输入区分，避免把并行新改动当作已测版本 |

Core 输入 hash 是 `compiled-core-sources.csv` 的完整 UTF-8 字节 SHA-256。
规范文本为 `path,sha256\n`＋排序后的每行 `相对路径,大写SHA256\n`，不包含 Program 或 csproj；两者单独登记。

当 `evaluation_count_exact=true`，AI 成功攻击返回证明遍历已完成，实际调用数含生成点的移动尝试和各合法点的两目标评估。
回退时完成根效果计数只是已完成工作下界，`evaluation_count_exact=false`；不能作为足量工作证明。

## 正式 R8 Standalone 结果

冻结指纹为 `723c1c65e8161bc649ecc21f5a0321ed6ac0c625ac95b9c4063a82d8d27b15aa`。普通构建与NUM构建来自同一源码；普通矩阵结束为22 PASS、1 BLOCKED、0 FAIL，退出2；NUM结束为6 PASS、退出0。组合补齐N03，不能改写普通原始退出码。

原始目录为 `results/formal-r8-20261110T195200730904Z-ordinary` 和同前缀 `-numerics`。主核已重算NUM连接的七个基线文件哈希，并核对四份各1017行的输入前后表。延迟取最近秩、每轮独立判定，所有慢样本保留。

| 操作 | 三轮最差P95／P99（ms） | 最大分配 |
| --- | --- | --- |
| L1 Fork | 0.002375／0.002750 | 14512B |
| L1完整Evaluate微测 | 0.043167／0.243875 | 120072B |
| AI16整轮 | 2.109667／2.573875 | 5272528B |
| AI64实际有界整轮 | 4.403541／4.799875 | 10659696B |

普通all还含三条AI复用的L1 Evaluate基线，六条记录全部保留，其P95最大0.043375ms。NUM的attack无重算／回退；refresh每次重算11属性，发生1次精确回退，最大分子／中间117bit、分母110bit。L3的64角色压力Evaluate约21.38MB、P95约11ms，是扩容成本，不能外推为L1或移动端结果。

这些是.NET宿主的正式结果。macOS Mono Player另用显式性能入口校准分配字节、独立延迟和分配pass；不得用本表替代Player或IL2CPP验收。后续仅计量器或Unity入口变化时，须记录输入适用性并复验受影响部分。

## 历史初测记录

机器：Apple M4 Pro、12 CPU、48 GiB、macOS 15.7 arm64；SDK 10.0.300、.NET 9.0.7、Release、Workstation GC。
共同候选仍由主线程冻结后复测；本节是有明确编译输入的初测，不代表所有并行修改已被测到。

| 结果目录 | 内容 | 状态 |
| --- | --- | --- |
| `results/20261110T150926020Z` | 最初错误的全空 remove 夹具失败 | 保留失败；不计验收 |
| `results/20261110T151030295Z` | 修正为标签清理后的四负载审计 | 旧版 fixture 通过 |
| `results/20261110T151222016Z` | 旧版部分 micro | 被新核心取代，中断退出 130；不计最终验收 |
| `results/20261110T153352388Z` | 新核心 fixture | 四负载通过 |
| `results/20261110T153505467Z` | 新核心 L1 分拆诊断 | 三轮完整原始样本已落盘 |
| `results/20261110T153659450Z` | Core 9EC 初测 micro | L0—L2 全部三轮，L3 Fork／重算／快照三轮完成；L3 Evaluate 一轮完整；切换优化预检，中断退出 130，非最终 |
| `results/20261110T155434656Z` | Core 43C 的新入口 fixtures | 四负载审计通过；未与 9EC 的性能合并验收 |

上述新核心编译输入 Core hash：

```text
9EC1087D12E8B0742240B1FAA37E1C2521157E1AE0E095D8B9F7EA250BD240EA
```

| L1 操作 | 三轮 P95 范围 | 三轮 P99 范围 | 单次最大分配／结论 |
| --- | --- | --- | --- |
| Fork | 0.0025 ms | 0.002833—0.003166 ms | 14,480 B；N04 通过 |
| 完整 Evaluate | 0.547875—0.5925 ms | 0.582709—0.659459 ms | 1,607,344 B；延迟通过，分配超过 512 KiB，N04 失败 |

新核心分拆诊断：L1 时间轴逐条 IsValid 分配 573,760 B、P95 0.246625—0.25125 ms；Actors 视图分配 17,568 B；CaptureBefore 分配 19,904 B。
独立完整快照分配 594,512 B，时间轴检查占其中约 96.5%。源码调用关系是 Snapshot→Timeline.IsValid→TryActor→ActorView 的重复复制。
这证明该路径的分配热点；未报告未经采样的 CPU profiler 百分比。反应 CaptureBefore／AttachFact 的多次视图复制是另一个待优化来源。

| 已完成的压力项 | 三轮 P95 范围 | 三轮 P99 范围 | 单次最大分配 |
| --- | --- | --- | --- |
| L2 Fork | 0.005709—0.006625 ms | 0.00675—0.007 ms | 31,664 B |
| L2 重算 | 0.064792—0.067958 ms | 0.163959—0.245125 ms | 208,496 B |
| L2 快照 | 0.4945—0.596042 ms | 0.554417—0.693833 ms | 1,797,352 B |
| L2 Evaluate | 2.67925—2.797042 ms | 2.817958—3.394917 ms | 7,459,008 B |
| L3 Fork | 0.500417—0.516625 ms | 0.606666—0.962 ms | 948,688 B |
| L3 重算 | 1.693708—1.715792 ms | 1.815375—1.837792 ms | 4,776,256 B |
| L3 快照 | 21.415625—24.854125 ms | 22.03775—34.826917 ms | 96,231,592 B |

以上各项均为每轮 1000 预热＋10000 正式，三轮无失败。L3 快照最慢 245.914584 ms 样本保留。
L3 Evaluate 首轮 1000 预热＋10000 正式完成：P95 103.870208 ms、P99 108.108458 ms、最大分配 268,888,840 B、失败 0。
首轮原始 CSV 落盘后按用户新指令切换优化 L1 预检；余下两轮没有完成，不能作为完整 L3 验收。
N05 的 AI16／AI64 和 N06 的 L2／L3 保留内存尚未正式执行，保持未验证。

主会话与 KERNEL 已接手生产时间轴优化。旧进程只测其编译的 9EC 输入；当前落盘的新源码另建候选重新测量。
旧入口产生的 N03 `exact-representation-comparison` 文案已废弃，只作为历史原文保留，不能据此要求额外的全 BigInteger 生产开关。
新入口使用 `selected-hybrid-validation`，诊断构建通过 `-p:NumericsDiagnostics=true` 定义 `BATTLE_NUMERICS_DIAGNOSTICS`，
在同份源码上收集实际重算、回退和最大中间位数。正式耗时／分配使用未定义该符号的普通 Release 构建。

## 时间轴优化后的 L1 预检

`results/20261110T161206770Z` 是时间轴两入口接入 `context.IsTimelineEntryValid` 后的普通 Release **优化预检**。
Core 输入为 `E91F2F888EEA127298C42424FF1F79C658D674FE25FB160B0B9A12D6D9B15FD6`，
Program 为 `D51667A4A9887AB9837B982752B4E42D3ECAD92C3B1F8E0053F13EA95CB78C40`；
csproj 为 `F1F36BEB62EAA4BCC4FAB2C84CED20FA865A0C3AD2FF643251CB9C658DC34E41`。

Apple M4 Pro、48 GiB、macOS Darwin 24.6.0、Arm64 CoreCLR .NET 9.0.7，Release、Workstation GC。
完整 L1 仍为四角色，每人 8 Buff／24 层／32 Modifier／8 binding；每项三轮，每轮 1000 预热＋10000 正式，无失败。

| 操作 | 三轮 P95 ms | 三轮 P99 ms | 单次最大分配 |
| --- | --- | --- | --- |
| Fork | 0.003500／0.003375／0.003292 | 0.008000／0.004541／0.003709 | 14,480 B；N04 通过 |
| 重算 | 0.028042／0.019125／0.019250 | 0.052125／0.031459／0.029375 | 59,952 B |
| Snapshot | 0.009292／0.009333／0.006583 | 0.009792／0.009792／0.007375 | 20,792 B |
| Evaluate | 0.514542／0.509084／0.513125 | 0.634625／0.644875／0.614000 | **1,031,280 B；N04 分配失败** |

Evaluate 的延迟三轮均通过，分配仍为 512 KiB 门槛的约 1.97 倍，较旧 9EC 的 1,607,344 B 下降约 35.8%。
Snapshot 从 594,512 B 降至 20,792 B，时间轴优化已生效；剩余完整候选分配不能以单项快照下降代替验收。
该 run 的 N03 缺诊断数据，N05／N06 未运行；共同候选冻结后须同机串行复测，不能与主线程 Unity 构建或 Player 采样并行。

## 冻结前夹具交回

2026-11-11 本地仅执行普通／诊断构建、两分支 CodeStyle 及一次性夹具审计，没有启动新的正式 CPU、分配或保留内存长跑。
两种构建均为 0 warning／0 error；Program 在普通和 `BATTLE_NUMERICS_DIAGNOSTICS` 两分支各 0 项格式问题。

| 原始目录 | 已验证内容 | 边界 |
| --- | --- | --- |
| `results/20261110T164707841Z` | L0—L3 精确活动数量、完整反应和隔离全部通过；AI16／64 的新判定均通过 | 每种 AI 各一次；无 N05 分位数或分配放行 |
| `results/20261110T164828866Z` | 同源诊断 L0—L3 审计通过；真实 L1 刷新成功、权威不变 | 单次 NUM 探针；无完整三轮 N03 合并 |

AI16 实际 49 生成／16 合法移动／32 有效目标／81 次 Evaluate，查询 130；AI64 实际 51／35／70／121，查询 226。
两者 `evaluation_count_exact=true`、无回退、默认预算有界、规划隔离通过，按值去重的选中意图均已在同初态真实 Runtime 提交成功。
AI64 的合法点仍只有 35，此边界没有隐藏，也不再作为额外的 64 合法点失败门槛。

NUM 刷新探针记录实际重算 1 次、完成属性 11 个、Int64→BigInteger 提升 1 次、大整数属性 1 个，
最大分子 117 位／分母 110 位／中间 117 位。攻击候选在该初态命中缓存，重算及提升为 0、最大中间 7 位；两种真实路径均保留。
完整攻击／刷新诊断各需三轮 1000 预热＋10000 正式；与普通同源 L1 门槛连接后才能形成 N03 结论。

上述两个短审计的编译输入完全相同，运行起止 Core 均与编译摘要一致：

```text
Core    061080BB6EA3B532241C5A8E650E11A20EE12C808F692A42AA045D5DF3DD3D66
Program 9AB1CAD39198DEB13EB0951C4D410829A27DDBC2E4BFC4E23DD6EB4BABE28AFB
csproj  3F3BD4CDA4CD634CF385DC5A1DCCC0C2326D402112B8E3430B063D1A44DE77CB
```

这些摘要只绑定上述短审计，不代表后续 AttachFact 修改已完成性能复测。当前入口可交回冻结；
N04 的最新完整 L1 见下节 AttachFact 补丁预检，N03 完整同源统计、N05 正式三轮和 N06 的 10k／20k／30k 检查点均待共同冻结后的串行窗口。
复跑使用“Step 4”固定命令及新输出目录；不要将旧版 64 额外条件失败或这两次短审计写成最终性能证据。

## AttachFact 补丁后的 L1 预检

2026-11-11 本地经主释放 Unity 窗口后，普通 Release 无 hook 重建并运行：

```sh
cd /Users/wepie/UnityProjects/ATFramework
dotnet build Tests/Standalone/Battle.Performance.Tests/Battle.Performance.Tests.csproj -c Release --nologo --no-incremental -p:NumericsDiagnostics=false
dotnet Tests/Standalone/Battle.Performance.Tests/bin/Release/net9.0/Battle.Performance.Tests.dll --suite micro --load L1
```

全部 CSV 保存在 `results/20261110T165433868Z`。四项各三轮、每轮 1000 预热＋10000 正式，
共 120000 正式和 12000 预热样本，操作失败 0；L1 仍为四角色、每人 8 Buff／24 层／32 Modifier／8 binding。

| 操作 | 三轮 P95 ms | 三轮 P99 ms | 正式单次最大分配 |
| --- | --- | --- | --- |
| Fork | 0.003334／0.003167／0.003209 | 0.006833／0.003500／0.003875 | 14,480 B；N04 通过 |
| 重算 | 0.019334／0.018666／0.018667 | 0.031250／0.026583／0.024875 | 59,952 B |
| Snapshot | 0.009458／0.009417／0.006667 | 0.011041／0.010875／0.007250 | 20,792 B |
| Evaluate | 0.436084／0.430167／0.434959 | 0.511459／0.499958／0.510792 | **926,640 B；N04 分配失败** |

Evaluate 延迟三轮通过，但分配仍为 512 KiB 的约 1.767 倍，较 E91 的 1,031,280 B 下降 10.15%，尚未回到门槛内。
N03 因普通 N04 已失败继续 FAIL，进程完整结束并保留退出码 1；本轮不扩展 AI、保留内存或诊断长跑。

编译 Core、运行前 Core、运行后 Core 的摘要一致，均为：

```text
DCA0428487E73A8DDFD541551F04FBDB14AF64ADBD0B2E0B40905321428CD0D4
```

`environment.csv` 两端 `core_matches_compiled=True`；Program／csproj 仍为上节 9AB1／3F3B 输入，完整摘要见该 run 的 `candidate-inputs.csv`。
这是允许其他 writer 继续修改期间的预检；起止摘要一致只绑定该次编译及采样，不代表共同候选已冻结，不能作为最终全矩阵证据。

## 旧 DCA 源码分配诊断

2026-11-11 本地完成普通分拆 `results/20261110T172336790Z`（396000 原始样本）及调用归因
`results/20261110T172423511Z`（33000 完整 Evaluate）。均仍编译旧 DCA Core；未修改任何生产文件。
普通分拆起止 Core 都为 DCA；插桩运行开始为 DCA、结束文件已变为下节 6838，但正在执行的程序集仍为 DCA。
因此本节只描述旧编译输入，不能与新 View 缓存结果拼接或作为最终候选放行证据。

计数器在 PERF 的 `obj/allocations/core/` 生成原始 Core 的方法体作用域版本，清单含 466 个方法体，其中 464 个插桩、2 个迭代器跳过；
原同步语句、绑定考察和事件捕获均保留。值类型 scope 与数组计数器在热区不创建堆对象；异步／迭代器体显式标为跳过。
方法体内字节记录到唯一最内层的独占槽，全部样本都满足独占字节之和等于整个 Evaluate。
构造器调用方分配的对象本体属于调用方，不能把构造器体内部字节称为整个对象成本。
三轮都完成 1 个根攻击＋8 个反应、9 个事实、32 次 `Inspect`，权威摘要不变。

插桩与同源普通构建的正式最大／总分配，只有第三轮两者均逐字节相等：最大 926640 B，
10000 次总计 9262772064 B，均值 926277.2064 B。第一轮总量差 896 B、最大差 80 B，第二轮总量差 408 B；
这两条 parity 保留 FAIL、诊断进程退出 1，原因未证实，不能宣称三轮全同。
下表只使用第三轮平均每候选字节，占比以该轮平均完整候选为分母。

| 方法／入口 | 每候选次数 | 包含子调用的 B／候选 | 占完整候选 | 说明 |
| --- | --- | --- | --- | --- |
| `BattleActorComponent.View` | 196 | 854560 | 92.26% | 只读 Actor／Buff／标签／技能列表重建总量，含状态改变后合理重建，不能全称为冗余 |
| `BattleReadContext.Actor` | 97 | 422920 | 45.66% | 全部进入 View；已包含在上一行 |
| `BattleReadContext.TryActor` | 29 | 126440 | 13.65% | 成功获取同样进入 View；已包含在上一行 |
| `BattleReadContext.Actors` | 11 | 192808 | 20.82% | 共创建 44 个角色 View，含集合本身；有一处来自 Snapshot |
| `BattleReadContext.Snapshot` | 1 | 20856 | 2.25% | Evaluate 中由 `Step` 获取；也包含 Actors／View |
| `BattleReactionRuntime.CaptureBefore` | 9 | 178560 | 19.28% | 36 次 Actor／156960 B；另有 288 个绑定候选等分配 |
| `BattleReactionRuntime.SelectTargets` | 8 | 140800 | 15.20% | Self 目标仍 8 次 Actors、32 个角色 View；其中 Actors 为 140224 B |
| `BattleReactionRuntime.AttachFact` | 9 | 35024 | 3.78% | 8 次匹配后 Actor，共 34880 B；32 次绑定考察保留 |
| `BattleReactionRuntime.Admit` | 2 | 182728 | 19.73% | 包含上面的 SelectTargets，以及另 8 次 Actor／34880 B |

上述父子行不能相加。按互不重叠的独占归因，前三项为 View 方法体 271264 B（29.29%）、
`Frozen.Copy` 264488 B（28.55%）、`BattleActorFeatureState.Abilities` 189728 B（20.48%）；
`Tags` 另为 127008 B（13.71%）。完整候选构造 1568 个 BuffSnapshot 和 197 个 ActorViewSnapshot（含一次 Project）；
只读快照复制是主热点，具体调用边与源码行号见 map／methods／edges CSV。

普通未插桩分拆：单个 BuffSnapshot 232 B，Actor／TryActor 各 4400 B，直接 View 4360 B，
Actors 与 `foreach Actors()` 都为 17568 B，CaptureBefore 为 19904 B，ReadSnapshot／Snapshot 均为 20792 B，
时间轴有效性一遍仅 40 B（读取上下文）。完整 Evaluate 内没有独立调用公开 ReadSnapshot；其 Snapshot 已单列。

保持冻结语义的切口依优先级为：按完整可见状态验证后共享不可变 ActorView；在同一事实的 before／after 时点复用对应视图；
Self／EventSource／EventTarget 仅查询该目标而保留原排序、存活门禁和预算考察。CaptureBefore 当前已经在同一批内按角色共享
OwnerBefore，余量来自不同调用反复重建同值视图，不能误报为每绑定都创建一个 OwnerBefore。
共享不可变值只替换当前数据版本的缓存引用，不能跨 Fork 共享可变缓存、用 AttributeRevision 单独代表 HP／位置／周期，
或删除绑定考察、事实、事件。主已实现第一项，下节测量它的实际效果；PERF 未实现第二套生产缓存。

复现诊断入口只在 PERF 中生成插桩版本，必须先构建普通与诊断两个同源程序集；生成器需要已安装 .NET 10 SDK，
两种被测程序都为 .NET 9。以下命令会针对执行时源码创建新结果，不会重现旧 DCA 的源码内容：

```sh
cd /Users/wepie/UnityProjects/ATFramework
dotnet build Tests/Standalone/Battle.Performance.Tests/Battle.Performance.Tests.csproj -c Release --nologo --no-incremental -p:NumericsDiagnostics=false -p:AllocationDiagnostics=false
dotnet build Tests/Standalone/Battle.Performance.Tests/Battle.Performance.Tests.csproj -c Release --nologo --no-incremental -p:NumericsDiagnostics=false -p:AllocationDiagnostics=true
dotnet Tests/Standalone/Battle.Performance.Tests/bin/Release/net9.0/Battle.Performance.Tests.dll --suite diagnostics --output Tests/Standalone/Battle.Performance.Tests/results/ordinary-allocation-baseline
dotnet Tests/Standalone/Battle.Performance.Tests/bin/allocations/net9.0/Battle.Performance.Tests.dll --suite allocations --baseline Tests/Standalone/Battle.Performance.Tests/results/ordinary-allocation-baseline
```

本轮归因已交回，按主要求停止扩展和重跑插桩；该入口不参与普通性能构建。

## 完整 ActorView 缓存后的 L1／AI16 预检

2026-11-11 本地经主确认 Buff 64／64 预检通过并释放 CPU 后，仅重建普通 Release，串行执行 L1 micro 与 AI16。
没有启动 L0／L2／L3 micro、AI64、保留内存或新的数值／分配诊断采样。
机器与运行时见前文，普通编译的 NUM／allocation hook 均为 false。

固定命令如下；输出默认使用新的时间戳目录。micro 退出 2 是 N03 缺同源 NUM 统计，不应通过 `&&` 跳过 AI16。

```sh
cd /Users/wepie/UnityProjects/ATFramework
dotnet build Tests/Standalone/Battle.Performance.Tests/Battle.Performance.Tests.csproj -c Release --nologo --no-incremental -p:NumericsDiagnostics=false -p:AllocationDiagnostics=false
dotnet Tests/Standalone/Battle.Performance.Tests/bin/Release/net9.0/Battle.Performance.Tests.dll --suite micro --load L1
dotnet Tests/Standalone/Battle.Performance.Tests/bin/Release/net9.0/Battle.Performance.Tests.dll --suite ai --ai-candidates 16
```

| 原始目录 | 样本与实际工作量 | 结果 |
| --- | --- | --- |
| `results/20261110T172627730Z` | 4 项各 1000 预热＋10000 正式×3，共 132000 样本；L1 每角色仍 8／24／32／8 | N04 Fork／Evaluate 三轮均 PASS；N03 BLOCKED，退出 2 |
| `results/20261110T172740588Z` | 100 预热＋1000 正式×3，共 3300 决策；全部 49 生成／16 合法移动／32 目标／81 Evaluate／130 查询 | N05 AI16 三轮 PASS，零回退／失败，退出 0 |

AI 全部样本 `evaluation_count_exact`、`planning_bounded`、`plan_submittable`、`authority_unchanged` 为 true；
完成根效果评估数为 48，包含其余失败移动尝试后的实际 Evaluate 为 81。原默认时钟／查询预算保持，按值去重的选中意图
在计时、分配区间外用同初态真实 Runtime 提交成功；没有以减少候选、绑定考察或事件捕获过关。

| 操作 | 三轮 P95 ms | 三轮 P99 ms | 三轮正式单次最大分配 B |
| --- | --- | --- | --- |
| Fork | 0.003292／0.003250／0.003208 | 0.003833／0.003541／0.003666 | 14512／14512／14544 |
| 重算 | 0.019625／0.018875／0.018750 | 0.033250／0.030917／0.025834 | 59952／59952／59952 |
| Snapshot | 0.005958／0.005792／0.005708 | 0.007125／0.008417／0.006792 | 3352／3352／3352 |
| Evaluate | 0.043542／0.043250／0.045083 | 0.247583／0.260250／0.251125 | **120072／120072／120072** |
| AI16 整决策 | 2.224250／2.043708／2.041542 | 2.533000／2.451917／2.512959 | **5272528／5272952／5272528** |

Evaluate 相对旧 926640 B 最大分配下降 87.04%，低于 512 KiB（524288 B）；这是真实新版本的总体变化，
不把旧 View 累计占比 92.26% 全部等同于可删除的冗余。AI16 最坏 5272952 B（5.03 MiB）低于 16777216 B。
81 次 Evaluate 共享 AI 总预算，约 207126 B／次只是未计 Planner 开销的平均分摊，不能用 81 倍攻击候选成本替代整决策实测。
两项预检支持进入共同冻结复测；N03 完整数值统计、N04 其余负载、N05 AI64 新源观测、N06 与 Player 均未由本轮完成。

两组编译输入完全相同，运行起止 Core 均与编译 hash 相同：

```text
Core    68380B27434CE6FB7DCF4E670AEA94998F236C1550604DAFD547C2D5B119E09D
Program E3988F5CDB8DE1ED1B504E594D6461FE3830C4A9877982FCF6555F27A9E63F62
csproj  43A6D49D76CA9A1681E4E2C9D5057DFA0CBE073049E970526A16F456230BAA16
```

`candidate-inputs.csv`、`compiled-core-sources.csv`、`environment.csv`、`start-sources.csv`、`end-sources.csv`、
`run-status.csv` 连同逐次 `latency.csv`、逐轮 `summary.csv` 和 `gates.csv` 全部保留。核查 54 个当前 Core 文件仍与新源采样清单一致。
采样已结束，无 PERF 测量进程；交回后停止写入，最终共同候选由主冻结并排定串行全矩阵。

## 最佳实践

1. 固定同一 build，再依次执行实验；用 Core hash 联结结果，保留 Program／csproj hash。
2. 核对实际生成点、合法移动、有效目标、Evaluate、反应和失败，禁止用请求规模或回退耗时替代。
3. 保留旧 CSV。核心或夹具变化后使用新目录，不拼接不同编译输入的分位数。
4. 区分独立数学审计、缓存命中和真实候选重算；缺失的证明保持 BLOCKED，已知失败明确 FAIL。
5. 让主线程修生产热点，PERF 只测量并报告；不要在夹具中模拟复制、放宽 C13 或降低门槛。
