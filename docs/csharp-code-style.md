# 自有 C# 代码规范

## 概述

以人能顺着读懂的业务代码为标准。采用微软 C# 的基础排版与文档注释约定，结合捣蛋鹅的 Data / Component / Bean / Processor 组织方式，保留 AT 战斗的纯 C#、事务和表现边界。

规则分为必须执行的格式/契约要求、依语义判断的阅读要求和有依据的例外。检查器负责能可靠检测的部分；中文说明是否准确、职责是否清晰由 CR 核对。不得以行数或注释比例代替质量判断。

## 架构与适用范围

| 层次 | 规范与责任 |
| --- | --- |
| 自有 C# | 新增及本次修改遵守本规范；.editorconfig 提供编辑器基础约束 |
| 本轮自动检查 | Battle、BattleContent，以及 Controller / Interaction / Encounter / TurnInteraction / TurnDraft；精确范围见 Tools/CodeStyle/scope.json；新增回归单列 test-scope.json 并启用 UNITY_EDITOR |
| 核心 | World 组装，WorldData 存放事实，领域组件操作当前事务，Processor 只读计算 |
| 应用与表现 | Session 管生命周期和门禁，Unity 消费事实；公开/序列化契约保持 |
| 排除 | 第三方、生成代码、已有 dirty Exploration / FollowerTests / 渲染和项目设置 |

## Step 1: 排版规范化

| 编号 | 必须遵守的规则 |
| --- | --- |
| F01 | 使用四个空格、Allman 大括号、LF、末尾换行，不保留行尾空白 |
| F02 | 一行一条执行语句；字段和局部变量各自声明。for 头部和语言必需语法除外 |
| F03 | if / else / for / foreach / while / do / using / lock / fixed 的执行体使用完整大括号；else if 保持可直接阅读的分支链 |
| F04 | 方法之间空一行；同一方法按验证、读取、计算、写入、发布、清理分段，不连续堆积空行 |
| F05 | 普通代码以 120 字符为换行目标，超过 140 必须整理；不可拆字符串、URL、外部固定签名等例外须在范围配置中逐行说明原因 |
| F06 | 方法、构造器和运算符使用完整方法体；表达式体只用于一眼能理解的简单属性、纯转发属性和简单访问器 |
| F07 | 长参数列表、复合条件、初始化器按语义换行；对象初始化器一项一行，禁止嵌套三元表达式承载业务流程 |

无需为了短行改变字符串内容、计算结合顺序、异常边界或 checked 范围。格式整理不得更改玩法、求值顺序和事件捕获时机。

## Step 2: 注释与命名完善

| 编号 | 必须说明的内容 |
| --- | --- |
| C01 | 每个类/结构/接口/枚举/委托有中文 XML summary；核心脚本说明职责、调用方、数据归属和生命周期 |
| C02 | 非显然的状态字段逐项说明含义、单位/作用域、更新者和失效条件；ID、Token、Revision、Generation、时间单位不得合并解释 |
| C03 | 关键方法使用多行 XML summary，说明用途、前提、修改状态、返回或发布的事实；有歧义的参数/返回值/异常使用 param / returns / exception / remarks |
| C04 | 非关键字段和简单查询/转发可以简短说明；明确的 override 用 inheritdoc，不能只写“执行/设置/获取”或重复方法名 |
| C05 | 代码段注释解释原因、顺序、单位、所有权和边界；事务接纳、同 AT 排序、最后一跳、死亡取消、Retry、移动凭证、迟到回调必须就地说明 |
| C06 | 注释描述当前事实；不写虚假线程安全/确定性承诺、历史计划、作者自评或无事实支持的验证结论 |

命名规则：

- 类型、方法、属性和常量使用 PascalCase；参数和局部变量使用 camelCase；接口使用 I 前缀。
- 私有字段沿用所在类型已有的 camelCase 或 _camelCase，不在阅读整理中全量翻新。相邻新增字段保持一致。
- 用 ActorId / AbilityId / DecisionToken / StateRevision / EntryGeneration 等完整业务名；Seconds / At / Metres 等单位明确写在名称或注释中。
- 局部名字跟随业务阶段，例如 actorBeforeMovement、pendingCast、currentTimelineEntry；短小数学比较器可用 left / right，不将缩写扩散到业务过程。
- Processor 类型带 Processor 后缀。Data/State/Definition/Spec 体现含义，不为模仿风格改写所有公开类型。
- XML API、序列化字段、稳定 ID、反射名、Unity 消息和对外协议默认保持；必要更名须完整更新消费者并保留兼容证据。

## Step 3: 少量结构整理

1. 先展开原流程，再判断方法边界。提取对应业务阶段的小方法，保持原拒绝优先级和执行顺序。
2. 可独立维护的领域类型优先独立脚本，文件名匹配主要类型。私有辅助类型可以嵌套；既有聚合协议文件作为明确兼容分组保留。
3. 组件通过当前上下文访问数据，不保存 Actor、可变集合或事务上下文。Get<T> 的使用保持清楚，不引入全局 World 或 Shortcut。
4. 依赖较多的构造器触发人工审查，先解释各依赖的职责、调用和释放责任；不能为了减少参数增加包罗全部服务的 Context。
5. 调用可能同步通知观察者的外部端口后，复核会话、绑定及本次对象身份；旧调用不得清空或覆盖重入中新建的状态。
6. 内部数据写入和对外快照读取区分说明。性能疑问先测量，不在代码规范任务中顺手改变复制或缓存策略。
7. 删除确无消费者的私有转发/using；公开外观保留兼容。接口调整、缓存策略和玩法修改另列目标，不混入格式提交。

## 标准代码示例

以下方法来自 `Assets/unPack/Script/Battle/World/BattleMath.cs`。注释交代单位、取整原因与异常，方法体按校验、计算和返回分段。

```csharp
/// <summary>
/// 按速度基准折算基础 AT，向上取整且至少为 1 AT。
/// 使用整数余数处理进位，避免零代价产生零 AT 的排程。
/// </summary>
/// <param name="baseCost">非负基础 AT，尚未按速度折算。</param>
/// <param name="speed">必须大于零的角色速度。</param>
/// <exception cref="ArgumentOutOfRangeException">基础 AT 为负或速度不为正。</exception>
/// <exception cref="OverflowException">整数乘法或进位溢出。</exception>
internal static long SpeedAdjusted(long baseCost, int speed)
{
    if (baseCost < 0 || speed <= 0)
    {
        throw new ArgumentOutOfRangeException();
    }

    var scaled = checked(baseCost * BattleRuleConstants.SpeedReference);
    var quotient = scaled / speed;
    if (scaled % speed != 0)
    {
        quotient = checked(quotient + 1);
    }

    return Math.Max(1L, quotient);
}
```

简单属性允许 `ActorId => definition.ActorId`；包含多层分支的提示文本、目标关系和恢复状态必须展开。私有空校验方法也应解释“当前类型没有静态参数需要校验”，而不留下含义不明的空实现。

## 代码审查速查

| 关卡 | 验收 |
| --- | --- |
| 排版 | 检查器无错误；语法规范化比较表明仅括号/声明/表达式体展开；现有独立回归通过 |
| 注释与命名 | XML 结构合法且覆盖关键声明；人工逐项核对单位、所有权、异常和事件时机；公开 API 不变 |
| 少量结构 | 改名/拆文件后的引用和 meta 闭合；无全局服务包；同候选 Unity 与独立回归通过 |

检查命令及实际实现位置见 Tools/CodeStyle/README.md。机器检查只覆盖可检测形态，不能代替业务说明准确性的 CR。

## 最佳实践

1. 把单一业务阶段写成可直接阅读的连续语句，减少读者同时记忆的状态。
2. 给规则写就地说明。例如“末跳先结算，死亡清理可能已经移除状态，因此先检查实例仍存在”。
3. 将注释与对应状态/方法一起维护。规则变化时同时更新代码、调用方与说明。
4. 格式、注释/局部命名、结构整理分阶段留证，不将测试通过等同于可读性达标。

## 参考依据

- Microsoft C# Common Coding Conventions：https://learn.microsoft.com/en-us/dotnet/csharp/fundamentals/coding-style/coding-conventions
- Microsoft C# formatting options：https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/style-rules/csharp-formatting-options
- Microsoft IDE0011 / braces：https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/style-rules/ide0011
- Microsoft XML documentation recommended tags：https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/xmldoc/recommended-tags
- Unity naming and code style tips：https://unity.com/how-to/naming-and-code-style-tips-c-scripting-unity
捣蛋鹅参考 checkout：`/Users/wepie/UnityProjects/Weplay/hwgamemain/Assets/LocalResources/UntitledGoose`。以下路径相对该根目录：

| 参考脚本 | 借鉴内容 |
| --- | --- |
| `unPack/Script/Game/DataCenter/Bean/Game/ActorData.cs` | 数据字段逐项解释实例 ID、表 ID、拥有者和状态含义 |
| `unPack/Script/Game/Core/Components/ActorComponent.cs` | 初始化/释放分段、关键依赖顺序就地说明 |
| `unPack/Script/Game/Buff/CustomEffects/CustomEffectProcessorFactory.cs` | 类型职责、注册路径、方法 XML 说明 |
| `unPack/Script/Game/FrameSync/Handle/FrameSyncHandlers/FrameSyncHandlerHonk.cs` | 守卫分支和关键兼容/音效所有权说明 |

微软规则是基础参考；中文覆盖、120/140 字符目标、关键方法注释和本轮范围是本项目选择。捣蛋鹅现有缩写、单行判断、全局状态等不自动成为本工程规则。
