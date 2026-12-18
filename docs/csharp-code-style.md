# 自有 C# 代码规范

核心目标只有一条：**让熟悉 Unity 和 C# 的开发者能顺着代码从上到下直接读懂业务**。

基础排版与文档注释遵循 Microsoft C# 约定（配合仓库根目录 `.editorconfig`），领域代码沿用 `World / Data / Component / Spec / Processor` 的职责划分。规则中能用机器稳定检测的部分交给 `Tools/CodeStyle`，注释准确度与方法边界仍由人工 CR 把关，不以行数或注释率代替可读性。

## 适用范围

- **所有自有 C# 新增及修改代码**均应遵守本规范。
- 自动检查器的当前配置范围见 `Tools/CodeStyle/scope.json`（生产脚本）和 `Tools/CodeStyle/test-scope.json`（测试脚本，启用 `UNITY_EDITOR`）；未列入自动检查范围的自有目录同样按人工规范审查。
- 第三方源码（`Assets/unPack/ThirdParty/`）和自动生成代码（`BattleContent/Generated/`、`LubanRuntime/`）保持上游原样，不套用本规范。

## 一、排版规则

| 编号 | 规则 |
|---|---|
| F01 | 4 空格缩进、Allman 大括号、LF 换行、文件末尾保留换行、无行尾空白 |
| F02 | 一行一条执行语句；字段和局部变量各自独立声明（`for` 头部和解构语法除外） |
| F03 | `if / else / for / foreach / while / do / using / lock / fixed` 执行体一律使用完整大括号；保留直观的 `else if` 链 |
| F04 | 方法之间空一行；方法内部按校验、读取、计算、写入、发布、清理自然分段，不连续堆空行 |
| F05 | 普通代码行目标 120 字符内，超过 140 必须换行；确不可拆的字符串/URL/外部签名在 `Tools/CodeStyle/exceptions.json` 逐行登记原因 |
| F06 | 方法、构造器和运算符使用完整块体；表达式体只用于一眼能看懂的简单属性和纯转发访问器 |
| F07 | 长参数列表、复合条件按语义换行；对象初始化器一项一行；禁止用嵌套三元表达式承载业务分支 |

格式整理不得顺带改动求值顺序、异常边界、`checked` 范围或玩法逻辑。

## 二、中文注释与命名规则

| 编号 | 规则 |
|---|---|
| C01 | 每个类、结构、接口、枚举和委托写中文 XML `<summary>`；核心脚本说明职责、调用方、数据归属与生命周期 |
| C02 | 状态字段逐项说明含义、单位/作用域、由谁更新及何时失效；ID、Token、Revision、Generation 和时间单位不混着解释 |
| C03 | 关键方法写多行 XML `<summary>`，交代前提、写入了什么状态以及返回值或发布的事实；有歧义的参数和异常补 `<param>` / `<returns>` / `<exception>` |
| C04 | 简单查询或转发可简短说明，重写成员用 `<inheritdoc/>`；不要写“获取/设置 XXX”式的废话注释 |
| C05 | 在关键业务段就地解释原因和边界：事务接纳、同 AT 排序、末跳结算、死亡取消、Retry、已呈现移动凭证、迟到回调等 |
| C06 | 注释只描述当前真实行为，不写未来计划、无实测依据的性能承诺或一次性任务记录 |

命名约定：

- 类型、方法、属性、常量用 `PascalCase`；参数、局部变量用 `camelCase`；接口带 `I` 前缀。
- 私有字段沿用所在文件已有风格（`camelCase` 或 `_camelCase`），同文件保持一致，不为了统一前缀批量翻新无关代码。
- 业务标识符使用完整词并明确单位，如 `ActorId`、`AbilityId`、`DecisionToken`、`StateRevision`、`MovementAtPerMetre`、`SmoothTimeSeconds`。
- 局部命名贴合业务阶段（如 `actorBeforeMovement`、`pendingCast`、`currentTimelineEntry`），避免无意义缩写。
- 效果处理器以 `Processor` 结尾；公开 API、序列化字段、稳定 ID、反射入口和 Unity 生命周期消息名默认保持稳定。

## 三、结构与审查原则

1. 拆分长方法时先按自然业务阶段展开，保持原有拒绝优先级和执行顺序不变。
2. 独立维护的领域类型优先单文件存放，文件名与主类型一致；私有辅助类型可嵌套。
3. 战斗领域组件只通过传入的上下文读写当前事务数据，不缓存角色引用或事务上下文，不引入全局静态 World。
4. 调用外部回调或可能同步触发观察者的端口后，必须复核当前会话、绑定和对象身份，防止重入覆盖新建状态。
5. 排版、注释/命名与结构整理尽量分步处理，不把玩法改动或缓存策略重构混进纯格式提交。

## 参考示例

以下摘自 `Assets/unPack/Script/Battle/World/BattleMath.cs`，展示清晰的单位说明、分段校验与异常契约：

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

## 自动检查命令

工具构建、检查、`api-manifest` / `snapshot` 比对以及配合 `dotnet format` 的完整用法，见 [C# 规范检查工具说明](../Tools/CodeStyle/README.md)。
