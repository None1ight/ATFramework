# C# 规范检查工具

## 概述

此工具读取 `scope.json` 指定的自有 C# 源码，检查可机械验证的排版、声明与 XML 文档规则。它使用 .NET SDK 自带的 Roslyn，不依赖外部 NuGet 包，不加载 Unity 或业务程序集，不修改源文件。

需要 **.NET SDK 10.0**；本项目目标为 `net10.0`，Roslyn 引用来自 `$(MSBuildSDKsPath)/../Roslyn/bincore`。SDK 8/9 单独安装时不能构建此目标。

## 架构

| 位置 | 职责 |
| --- | --- |
| `scope.json` | 显式目录、文件和精确排除边界 |
| `exceptions.json` | 路径、行号、完整原文和原因共同锁定的长行例外 |
| `StyleChecker*.cs` | 语法、排版、中文覆盖、XML 标签检查 |
| `Snapshots.cs` | 不含文件坐标的 API 声明清单和机械展开语法快照 |
| `SelfTests.cs` | 无第三方框架的固定正反样例 |

## 使用

### Step 1: 构建并自检

在仓库根目录执行：

```sh
# 首次运行需要本机安装 .NET SDK 10.0。
dotnet build Tools/CodeStyle/CodeStyle.csproj

dotnet run --no-build --project Tools/CodeStyle/CodeStyle.csproj -- self-test
```

没有 `PackageReference`，构建仅使用已安装的 SDK 和其框架引用。`bin/`、`obj/` 由本目录 `.gitignore` 排除。

### Step 2: 按阶段检查

```sh
# 排版阶段：跳过 XML 文档和中文覆盖。
dotnet run --no-build --project Tools/CodeStyle/CodeStyle.csproj -- \
  check . --scope Tools/CodeStyle/scope.json --layout-only \
  --json /tmp/battle-layout.json

# 注释阶段：执行全部规则。
dotnet run --no-build --project Tools/CodeStyle/CodeStyle.csproj -- \
  check . --scope Tools/CodeStyle/scope.json \
  --json /tmp/battle-style.json
```

`repo` 省略时，从当前目录向上寻找 `Tools/CodeStyle/scope.json`。所有相对参数路径以目标仓库为基准，绝对路径也可使用。只有明确指定 `--json` 时写报告；该路径不能覆盖范围配置、例外配置或被检查的源码。

`--define SYMBOL` 可重复使用，指定当前要检查的预处理分支。默认没有预定义的 `UNITY_EDITOR` 等符号。语法树只覆盖当前激活分支；需要按实际构建符号分别运行，不能把一次扫描当成全部平台检查。

### Step 3: 比较 API 与机械展开

```sh
# 每个签名一行；JSON 是稳定排序的字符串数组。
dotnet run --no-build --project Tools/CodeStyle/CodeStyle.csproj -- \
  api-manifest . --scope Tools/CodeStyle/scope.json \
  --json /tmp/battle-api.json

# JSON 包含 API 清单、每个文件的规范化 token 文本与 SHA-256。
dotnet run --no-build --project Tools/CodeStyle/CodeStyle.csproj -- \
  snapshot . --scope Tools/CodeStyle/scope.json \
  --json /tmp/battle-syntax.json
```

`api-manifest` 保留 public/protected/internal 类型和成员的声明语法、属性访问器访问级别、参数默认值、常量和枚举声明。它忽略执行体、普通字段初始值、注释、格式和文件路径；命名空间不变的拆文件可直接比较。字段多变量声明展开与只读属性表达式体展开不会改变清单。

`snapshot` 统一字段/局部变量独立声明、控制流完整大括号、方法/构造器/运算符表达式体到块的机械写法，然后剥离格式和注释。它保留标识符、字面量原文、原语句顺序、对象初始化器、显式作用域和条件表达式。不同文件仍分别记录，可按 `syntax[].path` 与 `sha256` 比较；文件移动需要人工对应。

> 两种输出均为语法证据。它们不解析跨文件类型绑定、using 别名、基类继承和隐式生成的成员，不能证明完整二进制 API 或运行时语义等价。条件编译只比较本次激活分支。局部函数、析构器等未列出的表达式体写法不会额外规范化。

### Step 4: 配合 .NET Formatter

检查器覆盖明确规则，Formatter 负责运算符空格、续行、缩进层级等细粒度布局。只对同一范围执行，勿向第三方或已有 dirty 代码扩展。

根目录执行下面的只读命令：脚本按同一 scope 展开实际文件，通过参数数组传入精确 `--include`，不依赖 shell 展开。

```sh
python3 - <<'PY_FORMAT'
import json
import subprocess
from pathlib import Path

repo = Path.cwd()
scope = json.loads((repo / "Tools/CodeStyle/scope.json").read_text())
paths = {repo / path for path in scope["files"]}
for directory in scope["directories"]:
    paths.update((repo / directory).rglob("*.cs"))
excluded = [repo / path for path in scope["exclude"]]
paths = sorted(path.resolve() for path in paths if not any(
    path == exclusion or exclusion in path.parents for exclusion in excluded))
if not paths:
    raise SystemExit("scope 为空，拒绝调用 Formatter")
subprocess.run([
    "dotnet", "format", "whitespace", "--folder", "Assets/unPack/Script",
    "--include", *map(str, paths), "--verify-no-changes"
], cwd=repo, check=True)
PY_FORMAT
```

`--folder` 不加载 Unity 业务 csproj，`--verify-no-changes` 仅检查。同一目录新增源码会自动进入目录范围，不会扩大到其他自有模块或预存 dirty 文件。

工具自身可直接按其独立项目验证：

```sh
dotnet format whitespace Tools/CodeStyle/CodeStyle.csproj \
  --no-restore --verify-no-changes
```

## 规则速查

| 编号 | 自动检查内容 | 边界 |
| --- | --- | --- |
| `SYN001` | Roslyn 语法错误 | 不进行业务程序集的类型检查或编译 |
| `LAY001` | LF、末尾换行、行尾空白、缩进空格倍数 | 跨行字面量内部不按缩进或尾空白处理；具体缩进层级交给 Formatter |
| `LAY002` | 字段、事件字段、局部变量独立声明 | `for` 头部可多变量；解构保持语言原语法 |
| `LAY003` | if/else、循环、using、lock、fixed 主体完整大括号 | 保留 else-if；using 声明没有独立主体 |
| `LAY004` | 一行一条带结束分号的执行语句 | for 头部和字面量中的分号不计入 |
| `LAY005` | 超过 140 个 UTF-16 字符的行 | 120 是人工换行目标；不可拆内容也需精确例外 |
| `LAY006` | 方法、构造器、运算符、局部函数使用完整块 | 无实现的接口、abstract、extern 声明可保留分号；属性表达式体交给 CR |
| `LAY007` | 禁止语法上的嵌套三元表达式 | 不推断分支的业务含义 |
| `LAY008` | 对象/with 初始化器一项一行 | 数组和集合初始化器不套用此规则 |
| `LAY009` | 类型、命名空间、块、switch、访问器、对象初始化器的 Allman 大括号 | 自动属性可紧凑书写；不约束插值字符串的花括号 |
| `LAY010` | 方法与相邻成员之间至少一空行 | 说明注释随其所属声明一起定位 |
| `DOC001` | 类型、委托、方法/构造器/运算符、局部函数及可见属性/索引器有中文 XML summary | override 或显式接口实现可用 inheritdoc；只检测汉字覆盖 |
| `DOC002` | 所有非 const 字段有中文 XML、紧邻行注释或行尾注释 | 这是保守覆盖边界，不宣称机器能判断“关键状态”；常量、枚举成员由 CR 决定说明 |
| `DOC004` | 所有范围内 XML 文档结构合法，禁止 DTD | 不解析外部实体，不验证 cref 能否绑定真实符号 |
| `DOC005` | param/paramref/typeparam/typeparamref 名称、重复声明标签、非法 returns | 开始写 param/typeparam 后要求同组完整；不强制每个方法都有这些标签 |
| `CFG001` | 精确长行例外仍命中本次范围的超长原文 | 不允许过期例外静默保留 |

退出码：`0` 通过，`1` 发现规范问题或自检失败，`2` 参数、配置、输入或报告读写错误。JSON 与终端使用相同问题集合。

## 范围与例外

`scope.json` 的 `directories` 递归包含 `.cs`，`files` 逐项包含文件，`exclude` 只接受精确文件或目录；三组值必须是仓库相对路径，不接受通配符或越过仓库根目录。缺失目录、缺失显式文件、未知 JSON 字段和空范围直接报错。目录内不会按 generated 标记、文件名或第三方注释静默跳过。

本轮范围是 Battle、BattleContent 和列出的五个 Demo 文件，当前共 29 文件。第三方、生成源码及既有 dirty Exploration/FollowerTests、渲染和项目设置不在本轮范围内；该范围不代表其他自有代码免于人工规范。

`exceptions.json` 默认是空列表。确有不可拆的字符串/URL/外部固定签名时，在 `lineLength` 增加对象，四个键必须同时存在：

| 键 | 内容 |
| --- | --- |
| `path` | 精确仓库相对文件路径 |
| `line` | 从 1 开始的实际行号 |
| `text` | 包含缩进的完整源码行原文 |
| `reason` | 为什么此行无法合理拆分及其外部约束 |

路径、行号和原文必须全部匹配，且原文长度确实超过 140。字符串也不会自动豁免。内容或位置变化后更新例外并重新审查；不得通过排除整个文件替代逐行说明。`--exceptions path` 可指定另一份同结构配置。

## 最佳实践

1. 先排版，再补注释和局部命名，最后进行必要的小结构调整；每步保留 API/语法快照与适当回归证据。
2. 用自检验证工具行为，不通过扩大 scope 排除或降低规则门槛制造绿灯。
3. 逐项人工审查注释是否说明前提、单位、更新者、失效时机、所有权、排序和迟到回调；中文覆盖通过不代表说明准确。
4. 人工判断属性表达式是否足够简单、方法是否需分段、命名是否贴合职责；工具不自动改名或评分。
5. 单独验证性能、Unity 编译、场景/Prefab/meta 引用和真实运行结果；本工具通过不等于这些关卡通过。

## 本轮新增回归脚本

生产范围仍使用 `scope.json`，以便与原始 825 条 API 声明比较。新增回归用独立 `test-scope.json`，显式激活 Editor 分支：

```sh
dotnet run --project Tools/CodeStyle/CodeStyle.csproj -- check . \
  --scope Tools/CodeStyle/test-scope.json --define UNITY_EDITOR
```

未显式定义时，预处理关闭的代码不参与语法与声明检查；不能把它的零诊断当成已检查测试正文。
