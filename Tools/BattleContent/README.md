# BattleContent LuBan 导表工具说明

`Content/Battle/Data/` 下的 11 张 Excel 配置表经锁定版本的 **LuBan 4.5.0** 导出为 C# 代码、二进制 `.bytes` 与审阅 JSON，再由 `BattleContentLoader` 校验内容哈希并冻结成纯 C# 的只读目录（`BattleFrozenContent`）。

默认战斗遭遇 ID 为 `demo.2v2`。Unity 侧仅提供 `TextAsset` 字节，`ATFramework.Battle.Core` 只接收冻结后的领域定义。

## 管线与程序集划分

```text
Content/Battle/Schemas/battle.xml + Data/*.xlsx + luban.conf
    │  Tools/BattleContent/export.sh
    ▼
结构校验 → LuBan 导出 (cs-bin / bin / json) → 独立五程序集编译 → Loader 冻结预检
    │
    ▼
Assets/unPack/Script/BattleContent/Generated/{Code, Bin, Review, Resources/BattleContent}
    │  BattleContentLoader.Load(readBytes)
    ▼
BattleFrozenContent.CreateInitial("demo.2v2") → BattleRuntime / RunState
```

| 程序集 | 直接依赖 | 职责 |
|---|---|---|
| `ATFramework.Battle.Core` | 无 | 战斗核心领域定义与运行时 |
| `ATFramework.Actors.Core` | 无 | 通用角色模板、实例身份与控制租约 |
| `ATFramework.Battle.Content.LubanRuntime` | 无 | 与 LuBan 4.5.0 匹配的 `ByteBuf` / `BeanBase` / `StringUtil`（开启 `unsafe`） |
| `ATFramework.Battle.Content.LubanGenerated` | `LubanRuntime` | 生成的 `Tables`、Bean、内容哈希常量和 Excel 坐标映射 |
| `ATFramework.Battle.Content.Luban` | `Battle.Core`、`Actors.Core`、`Generated`、`LubanRuntime` | 加载字节、语义校验与冻结适配 |

`Tests/Standalone/Battle.Content.Tests/Assemblies/` 中包含与上述五个程序集一一对应的 `.NET Standard 2.1`（C# 9）独立编译项目；每次导出都会编译它们以防跨程序集可见性错误。

## 1. 环境准备

- **Python 3.9+**
- **.NET 8 运行时**（运行 LuBan 4.5.0 导出器）与 **.NET SDK（6 / 8 / 9 / 10）**（编译独立验证程序集与运行纯 C# 测试；`Tests/Standalone/Directory.Build.props` 会按本机 SDK 主版本自动选择 `TargetFramework`）
- **.NET 8+ SDK**（仅 `Tools/CodeStyle` 静态风格检查工具需要）

锁定版本的 LuBan 位于 `Tools/BattleContent/Vendor/Luban/`（版本 `4.5.0+998c69c83bb8a8df8d4d7ee8b8856adef9281772`），文件哈希清单见 `Vendor/toolchain-lock.json`，MIT 许可证见 `Vendor/LICENSE`。

## 2. 修改表格并重新导出

在仓库根目录执行：

```bash
# macOS / Linux
Tools/BattleContent/export.sh

# Windows PowerShell
powershell -ExecutionPolicy Bypass -File Tools/BattleContent/export.ps1
```

- 导出失败会返回非零退出码并保留上一次可用的产物；结果与错误诊断写入 `Tools/BattleContent/Results/export.json`，诊断信息精确到 `Table / RecordId / FieldPath / ReferenceChain / Workbook / Worksheet / Cell`（例如 `Data/Ability技能配置表.xlsx` 的 `Ability!O8`）。
- 每张表第 3 行 `##desc` 会被写入生成 C# 属性的 XML 注释，修改表结构或说明后必须重跑导出脚本，**不要直接手改 `Generated/Code/`**。
- 可通过环境变量 `BATTLE_CONTENT_PYTHON`、`BATTLE_CONTENT_DOTNET` 指定解释器路径，也支持自定义参数（`--input` / `--output` / `--result`）。
- **跨平台发布与哈希一致**：macOS 使用 `renameatx_np`、Linux 使用 `renameat2`、Windows 通过 `platform_fs.py` 使用同卷备份与回滚切换（备份落在 `Assets/` 外部，不产生多余 `.meta`），并统一将生成 C# 与审阅 JSON 换行规范为 LF，保证 Windows 与 macOS 产出完全一致的 `ContentHash`。

### 默认输出产物

| 路径 | 用途 |
|---|---|
| `Assets/unPack/Script/BattleContent/Generated/Code/` | LuBan 生成的 C# 代码及 `GeneratedContentIdentity` / `GeneratedContentCoordinates` |
| `Generated/Bin/*.bytes` | 全部表二进制与 `contentidentity.bytes` |
| `Generated/Review/*.json` | 逐表审阅用 JSON |
| `Generated/Resources/BattleContent/*.bytes` | 供 Unity `Resources.Load<TextAsset>` 直接读取的同批字节 |
| `Generated/manifest.json` | 规范内容哈希与逐文件 SHA-256 清单 |
| `Generated/source-map.json` / `.csv` | 记录与字段到 Excel 单元格坐标的映射 |
| `Generated/source-workbooks.json` | 原始 xlsx 摘要，供追溯审计 |

## 3. 在 Unity 中加载冻结内容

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

加载回调按无扩展名 key 读取以下 12 个字节资源：`contentidentity`、`tbactor`、`tbactorprofile`、`tbability`、`tbspawn`、`tbencounter`、`tbbattlerules`、`tbmodifier`、`tbbuff`、`tbcontextrule`、`tbreactionrule`、`tbrelic`。

`BattleContentLoader.Load` 会校验 `contentidentity`（64 位小写 SHA-256）与生成代码一致，并检查表完整性、尾部多余字节和跨表引用；任何校验失败直接抛异常，没有静默回退。

常用冻结接口：

- `content.CreateInitial(encounterId)`：构造指定遭遇的开战初态快照
- `content.ContentHash`：当前目录内容哈希
- `content.Actors` / `content.Buffs`：冻结的 Actor 档案与 Buff 目录
- `content.GetRelicLevel(relicId, level).CreateContribution(...)`：构造遗物来源贡献
- `content.FindSource(table, recordId, fieldPath)`：反查某个配置字段的 Excel 坐标

## 4. 11 张配置表与 v2 填表规则

| 表 | 内容 |
|---|---|
| `ActorProfile` | 统一 Actor 档案（种类、阵营、默认控制、能力开关、表现 ID、探索移速） |
| `Actor` | 战斗角色基础属性与已授予能力 ID 列表 |
| `Ability` | 目标规则、AT 时机、纯行为 Effect 列表与宿主数值参数（`baseValue` / `scaleBp` / `stacks` / `extraParams`） |
| `Spawn` / `Encounter` / `BattleRules` | 本场角色出生、阵营/AI 策略、遭遇组合与全局战斗规则（含 `timelineMode`） |
| `Modifier` | 共享/米制/派生属性修改器 |
| `Buff` | 双轨持续（`durationMode` / `durationSignal`）、叠层/来源策略、内联或外联属性修改（`inlineMods` / `mods`）、标签、临时授予技能、施加/周期效果及宿主数值参数 |
| `ContextRule` / `ReactionRule` | 类型化条件、伤害倍率修饰、触发事件、概率/次数/双轨冷却与追加效果及宿主数值参数 |
| `Relic` | 遗物等级、内联或外联属性修饰（`inlineMods` / `mods`）、规则与能力授予 |

填表要点：

- **纯行为 Effect 与宿主数值分离**：`effects` / `onApply` / `tick` 中只写行为类型与引用标识，不再填数值，例如 `DirectDamage`、`MagicDamage`、`ApplyBuff,sample.vigor`（多项用 `|` 分隔）；具体伤害/治疗基值、万分比倍率、施加层数统一填在宿主表的 `baseValue`、`scaleBp`、`stacks`（或 `onApply*` / `tick*`）列中；多效果技能可用 `extraParams`（`key=value;...`）配合具名参数键。
- **统一表格样式（绿/粉多行表头）**：全部 11 张表采用标准 LuBan 表头配色（`##var` 与中文说明行 `##` 为浅绿底深绿字，`##type` 与 `##group` 为柔粉底暗红字，开启网格线、自适应列宽并冻结表头与前两列）；`Buff` 与 `Relic` 的 `*inlineMods` 展开为 `attribute / operation / value / unit` 四个子列。新增列或外部改乱格式后，可执行 `python Tools/BattleContent/excel_style.py --format-all` 一键恢复统一样式（无损保留数据）。
- **内联属性修改（`*inlineMods`）**：`Buff` 与 `Relic` 表的简单属性修饰直接填在 `*inlineMods` 展开的 `修改属性 / 修改操作 / 修改数值 / 数值单位` 四个子列中；同一条记录需配置多项时，在下方新增一行留空 `id` 并续填该四列即可。
- **`RemoveBuff` 空参数写法**：格式为 `RemoveBuff,buffId,requiredTag,sourceKey`，至少填写一个选择器，多条件按 AND 匹配；留空的字符串参数必须写为 `""`（如 `RemoveBuff,sample.fury,"",""`），不能直接裸空，否则 LuBan 会跳过参数占位。
- **Condition 嵌套语法**：`All` 列表使用 `}` 闭合，例如 `All,HasTag,burning,Target,Before,ResourceThreshold,Hp,10000,Target,Before,}`。
- **当前适配器支持范围**：
  - Effect：`PhysicalDamage`、`MagicDamage`、`DirectDamage`、`Heal`、`Defend`、`ApplyBuff`、`RemoveBuff`
  - Condition：`Always`、`HasTag`、HP `ResourceThreshold`、`All`（`AttributeThreshold`、`EventAmount`、`Any`、`Not` 当前会明确拒绝）
  - ContextRule：仅观察 `Before` 且仅修饰伤害（`healBp` 须为 `10000`）
  - 层池合并范围仅支持 `PerSource`；`Relic.OnEnter` 当前须留空

## 5. 校验与测试命令

```bash
# 运行完整导表与 31 组负例/正例夹具验证（或用 --only <case> 跑单项）
# macOS / Linux
Tools/BattleContent/verify.sh
Tools/BattleContent/verify.sh --only designer-copy

# Windows PowerShell
powershell -ExecutionPolicy Bypass -File Tools/BattleContent/verify.ps1
powershell -ExecutionPolicy Bypass -File Tools/BattleContent/verify.ps1 --only designer-copy

# 单独运行纯 C# 内容与运行结算测试
dotnet run --configuration Release \
  --project Tests/Standalone/Battle.Content.Tests/Battle.Content.Tests.csproj -- \
  test Assets/unPack/Script/BattleContent/Generated \
  Tools/BattleContent/Results/content-tests.json
```

> `seed_workbooks.mjs` 仅用于初始化空工作簿，遇到已有 Excel 会拒绝覆盖，日常调参请直接修改 `Content/Battle/Data/*.xlsx` 后重跑 `export.sh`。
