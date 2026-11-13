# BattleContent LuBan 开发指南

## 概述

`Content/Battle/Data/*.xlsx` 经真实 LuBan 4.5.0 导出，生成 C#、二进制及审查 JSON，再由 `BattleContentLoader` 校验并深度复制为纯 C# 的冻结目录。生产默认遭遇为 `demo.2v2`；Unity 提供 TextAsset 字节，Core 只接收领域定义。

## 架构

```text
Content/Battle/Schemas/battle.xml + Data/*.xlsx + luban.conf
    → Tools/BattleContent/export.sh
    → 结构校验 / LuBan cs-bin + bin / LuBan json
    → 独立程序集编译 / 真实 Loader 准备校验
    → Generated/{Code,Bin,Review,Resources/BattleContent}
    → BattleContentLoader.Load(readBytes)
    → BattleFrozenContent.CreateInitial("demo.2v2")
    → BattleRuntime / Unity 中的 Run 适配器
```

| 程序集 | 直接依赖 | 职责 |
| --- | --- | --- |
| `ATFramework.Battle.Core` | 无内容库依赖 | 不可变领域定义与战斗运行时 |
| `ATFramework.Actors.Core` | 无 Unity/战斗依赖 | 通用角色模板、实例身份与控制租约 |
| `ATFramework.Battle.Content.LubanRuntime` | 无 Core 依赖 | 与生成器匹配的 ByteBuf、BeanBase、StringUtil；开启 unsafe |
| `ATFramework.Battle.Content.LubanGenerated` | LubanRuntime | 真实生成的 Tables、Bean、内容身份和坐标 |
| `ATFramework.Battle.Content.Luban` | Battle.Core、Actors.Core、Generated、LubanRuntime | 加载、语义校验和冻结适配 |

`Tests/Standalone/Battle.Content.Tests/Assemblies/` 中的五个独立项目均以 C# 9、.NET Standard 2.1 编译，与上述程序集名称及依赖方向对应。测试可执行程序目标为 .NET 9。导出候选也必须经过这五库编译，禁止用同程序集源码合并掩盖可见性问题。

## 导出与接入

### Step 1: 准备本地工具

导表使用 Python 3.9+、.NET 8 运行时及已锁定的 LuBan 副本；候选编译和运行需要支持 .NET 9 的 SDK/运行时。完整验证中的 CodeStyle 项目需要 .NET SDK 10。

```sh
cd /Users/wepie/UnityProjects/ATFramework
dotnet --list-sdks
dotnet --list-runtimes
python3 --version
```

LuBan 的来源是 `/Users/wepie/UnityProjects/Weplay/hwgamemain/Tools/Luban`，本工程使用 `Vendor/Luban/` 的独立副本。锁定版本为 `4.5.0+998c69c83bb8a8df8d4d7ee8b8856adef9281772`；工具和匹配 C# 运行库的逐文件 SHA256、来源路径记录在 `Vendor/toolchain-lock.json`，MIT 许可证保存在 `Vendor/LICENSE`。导出不执行其他工程的业务脚本。

### Step 2: 修改工作簿后真实重导

```sh
Tools/BattleContent/export.sh
```

脚本非交互执行；失败返回非零，结果写入 `Tools/BattleContent/Results/export.json`。诊断包含 `Code / Table / RecordId / FieldPath / ReferenceChain / Message / Workbook / Worksheet / Cell`。例如 `Ability/bolt/effects[0].amount` 对应 `Data/Ability技能配置表.xlsx` 的 `Ability!O8`。

每张表的第三行 `##desc` 用来写字段说明。说明会在导出时写入生成 C# 字段的 XML 注释，方便在代码提示和 IDE 中直接查看字段含义。修改说明后需要重新执行 `Tools/BattleContent/export.sh`；`Generated/Code/` 下的文件是导出产物，不要直接手改。

自定义输入和输出：

```sh
Tools/BattleContent/export.sh \
  --input /absolute/path/to/Battle \
  --output /absolute/path/to/Generated \
  --result /absolute/path/to/export-result.json
```

可通过 `BATTLE_CONTENT_PYTHON`、`BATTLE_CONTENT_DOTNET` 指定解释器。运行日志保存在独占目录 `Tools/BattleContent/.cache/export.log`。

| 默认输出 | 用途 |
| --- | --- |
| `Assets/unPack/Script/BattleContent/Generated/Code/` | LuBan cs-bin 和两个身份/来源辅助类型 |
| `Generated/Bin/*.bytes` | 12 表二进制以及 `contentidentity.bytes` |
| `Generated/Review/*.json` | LuBan 直接导出的逐表审查数据 |
| `Generated/Resources/BattleContent/*.bytes` | 与 Bin 完全一致的 12 个 TextAsset |
| `Generated/manifest.json` | 规范内容身份及逐文件 SHA256 |
| `Generated/source-map.json`、`source-map.csv` | 稳定记录、完整字段路径与 Excel 坐标 |
| `Generated/source-workbooks.json` | 原始 xlsx 文件摘要，供审计追溯 |

Resources 位于独占 Generated 目录内；Unity 可从嵌套 `Resources` 目录加载。工程中不需要另一份顶层 `Assets/Resources/BattleContent`。

### Step 3: 在 Unity 接入显式字节提供器

以下代码放在引用 Luban 适配程序集的 Unity/Adapter 层：

```csharp
using System;
using ATFramework.Battle.Content;
using UnityEngine;

var content = BattleContentLoader.Load(name =>
{
    var asset = Resources.Load<TextAsset>("BattleContent/" + name);
    if (asset == null)
    {
        throw new InvalidOperationException("缺少内容资源：BattleContent/" + name);
    }

    return asset.bytes;
});
var initial = content.CreateInitial("demo.2v2");
```

加载回调接收无扩展名 key。全部 key 为：

```text
contentidentity
tbactor
tbability
tbstatus
tbspawn
tbencounter
tbbattlerules
tbmodifier
tbbuff
tbcontextrule
tbreactionrule
tbrelic
```

`contentidentity` 是含 64 位小写 SHA256 和换行的 UTF-8 TextAsset，必须随表一起发布。`Load` 对照生成代码内的内容身份和表摘要，复制调用者字节后才反序列化。缺表、错误版本、尾部未消费字节或非法内容均拒绝加载。

`GeneratedContentIdentity`、`GeneratedContentCoordinates` 及 Loader 所需成员由 `export.py` 生成成 `public`。修复或新增公开成员必须修改该权威脚本后重导，禁止直接编辑 `Generated/Code/`。

### Step 4: 捕获冻结目录并接入新 Features

| 入口 | 使用方式 |
| --- | --- |
| `BattleContentLoader.Load(Func<string, byte[]>)` | 生产二进制加载与身份校验入口 |
| `BattleContentLoader.Freeze(Tables, string)` | 已反序列化生成对象的校验与冻结；用于工具及契约测试 |
| `BattleFrozenContent.CreateInitial(encounterId)` | 返回指定遭遇的初态容器，不重新读表 |
| `BattleFrozenContent.ContentHash` | 当前目录身份，随 Run 一次捕获 |
| `BattleFrozenContent.Buffs` | 冻结的 Buff 目录；已通过 `BattleDefinition.Features` 接入 |
| `BattleFrozenContent.GetRelicLevel(relicId, level)` | 获取指定遗物等级的冻结定义 |
| `BattleContentRelicLevel.CreateContribution(actorId, persistentActorId, instanceId)` | 创建来源稳定、集合独立的遗物贡献 |
| `BattleFrozenContent.ActorIdentities[encounterId][actorId]` | 模板 ID、表现 ID 和本场角色的映射 |
| `BattleFrozenContent.FindSource(table, recordId, fieldPath)` | 查询字段及 Bean 子字段的 Excel 来源 |

遗物使用示例：

```csharp
var level = content.GetRelicLevel("attack.charm", 1);
var contribution = level.CreateContribution(2, "hero.mage", "owned-charm-01");
```

Run 适配器捕获整个 `content`，将贡献交给 Core；Application 层保持只依赖 Core。现有 Run 的遭遇、下一场与重试应复用已捕获目录，新 Run 才加载新目录。来源选择由主会话的 `Configuration.UseLubanContent` 显式控制；Loader 内没有 C# 内容回退。

## 表格与行为速查

| 表 | 主要内容 |
| --- | --- |
| Actor | 模板 ID、基础属性、能力授权、表现 ID |
| Ability、Status | 目标/时机与按表内顺序执行的多态 Effect |
| Spawn、Encounter、BattleRules | 本场 ActorId、阵营/AI/位置、遭遇与规则 |
| Modifier | 整数/BP/米/派生修饰，属性依赖检查 |
| Buff | 持续/叠层/来源策略、Mods、Tags、GrantAbility、OnApply、Tick、Reactions、ContextRules |
| ContextRule、ReactionRule | 类型化条件、伤害修饰、事件/概率/次数/冷却与效果 |
| Relic | 等级、修饰、规则、能力授权和稳定来源贡献 |

共享引用使用 LuBan `ref`；效果列表以 `|` 分隔，各 Bean 参数以 `,` 分隔，例如 `DirectDamage,10`、`ApplyBuff,sample.vigor,1`。

| 能力 | 当前适配边界 |
| --- | --- |
| Effect | PhysicalDamage、MagicDamage、DirectDamage、Heal、Defend、ApplyStatus、ApplyBuff、RemoveBuff |
| Condition | Always、HasTag、Hp ResourceThreshold；All 递归展开为核心合取 |
| 尚未适配的 Condition | AttributeThreshold、EventAmount、Any、Not 明确拒绝，不近似执行 |
| 上下文观察 | 仅本波 Before；`healBp` 必须为 10000，当前只修饰伤害 |
| 共享层池 | 仅 PerSource；其他来源合并方式报告 UnsupportedMergeScope |
| Relic OnEnter | 当前缺执行入口，非空即 UnsupportedRelicOnEnter |
| 其他未支持 Bean/预算/单位 | 在结构或适配阶段返回具体错误，阻止发布/开局 |

Condition 列的类型元数据为 `Condition#(sep=,)`。嵌套 All/Any 的列表用 `}` 终止，例如：

```text
All,HasTag,burning,Target,Before,ResourceThreshold,Hp,10000,Target,Before,}
```

`All` 的上述两个叶条件同时生效；Any/Not 虽可由 schema 生成，当前适配器仍拒绝加载。

### Vigor 临时生命上限内容

| 记录 | 正式配置 |
| --- | --- |
| `Actor/hero.mage` | 基础 MaxHp=110，保留原能力并追加 `vigor` |
| `Ability/vigor` | Self；`ApplyBuff,sample.vigor,1`；恢复 40 AT |
| `Buff/sample.vigor` | Infinite、Refresh、MaxStacks=1；Mods=`maxhp.flat.50`；无 OnApply 治疗 |
| `Modifier/maxhp.flat.50` | MaxHp Flat +50 |

独立内容运行测试验证 HP110 → 有效 MaxHp160 且 HP110 → 现有 heal35 后 HP145 → 再次 vigor 仍为 MaxHp160/HP145/一层。冻结基础 MaxHp 保持110。胜利持久化夹回110属于主会话的 Run 集成验收。

### RemoveBuff 显式移除

`RemoveBuff,buffId,requiredTag,sourceKey` 原样适配为 `BattleRemoveBuffSpec`；至少填写一个选择器，所有非空选择器按 AND 匹配。未填写的字符串参数必须写成两个双引号 `""`，保留逗号参数位置；裸空参数会被 LuBan 跳过，结构校验因此拒绝。

| 正式能力（均授予 `hero.mage`） | effects 单元格 |
| --- | --- |
| `remove.fury` | `RemoveBuff,sample.fury,"",""` |
| `remove.empowered` | `RemoveBuff,"",empowered,""` |
| `remove.fury.source` | `RemoveBuff,sample.fury,empowered,0:1:24:fury` |

`buffId` 使用可选引用 `ref=TbBuff?`，空字符串表示不按 ID 筛选；非空 ID 仍须存在于 Buff 表。缺引用在导出结构校验和直接 `Freeze` 校验中都会报错。三个参数全空时报告 `InvalidBuffSelector`，错误包含效果字段路径和实际工作簿坐标。

`0:1:24:fury` 是本例 `BattleSourceIdentity.Ability(2, "fury").Key`，只匹配 ActorId=2 的该能力来源。变更角色或能力时须使用对应来源键。双来源重导夹具另外验证 `RemoveBuff,"","",0:1:24:fury` 的 source-only 选择，移除后另一来源的同 Buff、属性和标签仍保留。

```sh
Tools/BattleContent/verify.sh --only missing-remove-buff
Tools/BattleContent/verify.sh --only empty-remove-selector
Tools/BattleContent/verify.sh --only remove-buff-sources
Tools/BattleContent/verify.sh --only remove-buff-source-only
```

## 验证与结果

```sh
Tools/BattleContent/verify.sh
dotnet run --configuration Release \
  --project Tests/Standalone/Battle.Content.Tests/Battle.Content.Tests.csproj -- \
  test Assets/unPack/Script/BattleContent/Generated \
  Tools/BattleContent/Results/content-tests.json
```

完整验证涵盖真实重复导出和逐文件摘要、失败保留旧产物/meta、结构及适配错误坐标、条件组合、设计师复制记录、生产 Resources 一致性、独立程序集、冻结隔离及自有适配器风格。

2026-11-11 的 RemoveBuff 交接结果为：全量验证38/38、内容运行测试23/23、自有适配器6文件/0风格问题。测试采用四个独立程序集，并覆盖双来源及 source-only 的真实重导和运行结算。首轮夹具数据完整性失败保存在 `Results/remove-buff-verification-first.json`、`.csv`；修复后完整重验为38/38。Unity真实导入与 U02 独立使用验收由主会话继续执行。

设计师复制能力的独立复现：

```sh
Tools/BattleContent/verify.sh --only designer-copy
```

该 fixture 只覆盖临时输入中的 Actor/Ability 工作簿，将 `bolt` 复制为 `bolt.designer`，直伤由10改13并授权 Mage；真实导出后用实际 Runtime 结算13。可审查 `Tools/BattleContent/.cache/verify/designer-copy/{Input,Generated}`。正式工作簿保持不变。

如需重新编译临时生成物并手动复跑：

```sh
dotnet run --configuration Release \
  --project Tests/Standalone/Battle.Content.Tests/Battle.Content.Tests.csproj \
  --property:BattleGeneratedDirectory="$PWD/Tools/BattleContent/.cache/verify/designer-copy/Generated" \
  --property:BattleContentBuildRoot="$PWD/Tools/BattleContent/.cache/manual-designer-build" -- \
  smoke Tools/BattleContent/.cache/verify/designer-copy/Generated \
  Tools/BattleContent/Results/designer-copy.json bolt.designer 13
```

| 结果文件（位于 `Tools/BattleContent/Results/`） | 证据 |
| --- | --- |
| `verification.json`、`verification.csv` | 全量用例结果、复现命令和权威工作簿摘要 |
| `content-tests.json`、`content-tests.csv` | 运行结算、四库名称、冻结隔离、vigor 精确数值 |
| `designer-copy.json` | 实际伤害13及 Actor → Ability → Effect 来源链 |
| `conditions.json` | All 的两个条件共同命中，先10再15伤害 |
| `exports/*.json` | 每个真实导出/失败 fixture 的阶段、诊断和内容身份 |
| `style-check.json` | 只覆盖六个自有 Luban C# 文件的风格报告 |
| `assembly-build.txt` | 四个 .NET Standard 2.1 库及 .NET 9 测试程序的独立重编译结果 |

风格 scope 由验证器写到 `.cache/verify/luban-style-scope.json`，不改全局 scope。Generated/LubanRuntime 保持上游生成和运行库格式。

## 最佳实践

1. 直接编辑设计师工作簿并重导；`seed_workbooks.mjs` 仅为初始 authoring 源，遇到已有工作簿拒绝覆盖，避免丢失设计师修改。
2. 同时发布 Code、Bin、Resources 和身份；不要混用不同导出的生成代码与字节。
3. 修改 schema 后同步工作簿 `##type`；用负例确认完整 Bean 字段路径与单元格坐标。
4. 把缺引用、未知 Bean、负间隔、非法 BP、依赖环及未支持行为作为准备错误处理，不忽略记录。
5. 从 `manifest.json` 读取当前内容 hash。身份覆盖 schema/config、生成代码/数据、来源坐标、工具、运行库和自有适配器；原始 xlsx ZIP 摘要另存，避免 ZIP 元数据影响语义身份。
6. 使用成功后的原子目录交换发布，保留旧 GUID。当前已实现 macOS `renamex_np(RENAME_SWAP)` 和 Linux `renameat2(RENAME_EXCHANGE)`；不支持的覆盖平台明确失败。
7. 将独立库编译/内容测试与 Unity 导入、Demo/Run、Player 和设备验证分别记录。本目录结果不代替后四项验收。

### 关键文件索引

| 文件 | 职责 |
| --- | --- |
| `Content/Battle/Schemas/battle.xml` | 12表（含 ActorProfile）与 Effect/Condition 多态 schema |
| `Tools/BattleContent/export.py` | 真实导出、辅助类模板、身份和原子发布 |
| `Tools/BattleContent/verify.py` | 重跑、失败保护、fixture、Resources、style 验证 |
| `Tools/BattleContent/seed_workbooks.mjs` | 初始 xlsx authoring 源；需要 artifact-tool |
| `Tools/BattleContent/make_fixtures.mjs` | 使用真实工作簿生成验证 fixture；需要 artifact-tool |
| `Assets/unPack/Script/BattleContent/Luban/BattleContentLoader.cs` | 固定生产加载和冻结入口 |
| `Assets/unPack/Script/BattleContent/Luban/BattleContentFeatures.cs` | Buff/Modifier/Context/Reaction/Relic 冻结转换 |
| `Tests/Standalone/Battle.Content.Tests/Assemblies/` | 与真实 asmdef 对齐的独立库编译图 |
