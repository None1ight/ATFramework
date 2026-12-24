# C# 代码规范检查工具

本工具用于对 `scope.json` 指定的自有 C# 源码执行自动化排版、声明和中文 XML 文档检查。基于 .NET SDK 自带的 Roslyn 实现，不依赖外部 NuGet 包，不加载 Unity 程序集，也不会修改任何源文件。

完整规范与人工审查要求见 [自有 C# 代码规范](../../docs/csharp-code-style.md)。

## 环境要求

需要 **.NET SDK 8.0 及以上**（项目源码使用 C# 11/12 语法，`CodeStyle.csproj` 会按本机 SDK 主版本自动选择 `net8.0` / `net9.0` / `net10.0`，并直接引用 `$(MSBuildSDKsPath)/../Roslyn/bincore` 中的 Roslyn 程序集；仅安装 .NET 6 SDK 无法编译本工具）。

## 目录结构

| 文件 | 说明 |
|---|---|
| `scope.json` / `test-scope.json` | 生产脚本与测试脚本的显式检查目录、文件及排除清单 |
| `exceptions.json` | 按精确路径、行号、完整原文和原因锁定的长行例外 |
| `StyleChecker.cs` / `StyleChecker.Documentation.cs` | 排版、语法与中文 XML 注释检查逻辑 |
| `Snapshots.cs` | 生成公开 API 声明清单与机械展开语法快照（用于比对纯格式整理是否改坏结构） |
| `SelfTests.cs` | 内置正反例自检 |

## 常用命令

以下命令均在仓库根目录执行：

### 1. 编译与工具自检

```bash
dotnet build Tools/CodeStyle/CodeStyle.csproj
dotnet run --no-build --project Tools/CodeStyle/CodeStyle.csproj -- self-test
```

### 2. 检查源码规范

```bash
# 仅检查排版（跳过 XML 文档和中文覆盖）
dotnet run --no-build --project Tools/CodeStyle/CodeStyle.csproj -- \
  check . --scope Tools/CodeStyle/scope.json --layout-only

# 完整检查（排版 + 中文 XML 文档），可选 --json 输出报告
dotnet run --no-build --project Tools/CodeStyle/CodeStyle.csproj -- \
  check . --scope Tools/CodeStyle/scope.json

# 检查测试脚本范围（显式激活 UNITY_EDITOR 条件编译分支）
dotnet run --no-build --project Tools/CodeStyle/CodeStyle.csproj -- \
  check . --scope Tools/CodeStyle/test-scope.json --define UNITY_EDITOR
```

退出码含义：`0` 通过，`1` 存在规范问题或自检失败，`2` 参数、配置或文件读写错误。注意默认不定义 `UNITY_EDITOR` 等预处理符号，条件编译分支需按需通过 `--define` 分别扫描。

### 3. 导出 API 清单与机械展开快照

在做纯格式整理前后，可用这两个子命令辅助核对没有意外改变成员签名或执行流：

```bash
dotnet run --no-build --project Tools/CodeStyle/CodeStyle.csproj -- \
  api-manifest . --scope Tools/CodeStyle/scope.json --json <输出路径>

dotnet run --no-build --project Tools/CodeStyle/CodeStyle.csproj -- \
  snapshot . --scope Tools/CodeStyle/scope.json --json <输出路径>
```

两者均为语法层证据（不做跨文件语义符号解析），不能替代实际编译与回归测试。

### 4. 配合 `dotnet format` 校验空白与缩进

在仓库根目录用 Python 展开同一份 `scope.json` 文件列表并做只读空白校验：

```bash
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

工具自身格式校验：`dotnet format whitespace Tools/CodeStyle/CodeStyle.csproj --no-restore --verify-no-changes`。

## 自动检查规则速查

| 编号 | 检查内容 |
|---|---|
| `SYN001` | Roslyn 语法错误 |
| `LAY001` | LF 换行、末尾换行、无行尾空白、4 空格缩进倍数 |
| `LAY002` | 字段、事件字段、局部变量独立声明 |
| `LAY003` | `if / else / for / foreach / while / do / using / lock / fixed` 完整大括号 |
| `LAY004` | 一行一条带分号的执行语句 |
| `LAY005` | 行宽超过 140 个 UTF-16 字符（120 为建议目标） |
| `LAY006` | 方法、构造器、运算符、局部函数使用完整块体 |
| `LAY007` | 禁止嵌套三元表达式 |
| `LAY008` | 对象 / `with` 初始化器一项一行 |
| `LAY009` | Allman 风格大括号 |
| `LAY010` | 方法与相邻成员间至少保留一空行 |
| `DOC001` | 类型、委托、方法、构造器、运算符及可见属性有中文 XML `<summary>`（重写可用 `<inheritdoc/>`） |
| `DOC002` | 非 `const` 字段具备中文 XML、紧邻行注释或行尾注释 |
| `DOC004` | XML 文档格式合法（禁止 DTD） |
| `DOC005` | `param` / `typeparam` / `returns` 标签名称与完整性校验 |
| `CFG001` | 检查 `exceptions.json` 中的长行例外是否仍命中真实超长原文，防止过期例外残留 |

## 长行例外配置（`exceptions.json`）

仅在存在不可合理拆分的字符串、URL 或外部固定签名时登记例外，每条对象必须同时提供 `path`、`line`（从 1 开始）、`text`（含缩进的完整原文）和 `reason` 四个字段；可通过 `--exceptions <path>` 指定自定义例外文件。
