#!/usr/bin/env python3
"""在隔离目录运行真实 LuBan；校验通过后一次发布整个内容目录。"""

import argparse
import csv
import html
import hashlib
import io
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
import zipfile

import platform_fs


ROOT = Path(__file__).resolve().parents[2]
CONTRACT = "battle-content-c02-timeline-param-v2"
DERIVED_FILES = {"manifest.json", "source-workbooks.json", "Bin/contentidentity.bytes", "Code/GeneratedContentIdentity.cs",
                 "Resources/BattleContent/contentidentity.bytes"}
XML_NS = {"s": "http://schemas.openxmlformats.org/spreadsheetml/2006/main"}


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def write_json(path, value):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, ensure_ascii=False, sort_keys=True, indent=2) + "\n", encoding="utf-8", newline="\n")


def files_digest(directory, pattern="*"):
    return {path.relative_to(directory).as_posix(): digest(path)
            for path in sorted(directory.rglob(pattern)) if path.is_file() and not path.name.endswith(".meta")}


def cell_column(address):
    value = 0
    for char in re.match(r"[A-Z]+", address)[0]:
        value = value * 26 + ord(char) - 64
    return value


def read_sheet(path):
    with zipfile.ZipFile(path) as archive:
        shared = []
        if "xl/sharedStrings.xml" in archive.namelist():
            shared = ["".join(item.itertext()) for item in ET.fromstring(archive.read("xl/sharedStrings.xml")).findall("s:si", XML_NS)]
        workbook = ET.fromstring(archive.read("xl/workbook.xml"))
        sheet = workbook.find("s:sheets/s:sheet", XML_NS)
        relationships = ET.fromstring(archive.read("xl/_rels/workbook.xml.rels"))
        relation_id = sheet.attrib["{http://schemas.openxmlformats.org/officeDocument/2006/relationships}id"]
        target = next(item.attrib["Target"] for item in relationships if item.attrib["Id"] == relation_id)
        member = target.lstrip("/") if target.startswith("/") else "xl/" + target
        rows = []
        for row in ET.fromstring(archive.read(member)).findall("s:sheetData/s:row", XML_NS):
            values = {}
            for cell in row.findall("s:c", XML_NS):
                address = cell.attrib["r"]
                text = cell.findtext("s:v", "", XML_NS)
                kind = cell.attrib.get("t")
                if kind == "s":
                    text = shared[int(text)]
                elif kind == "inlineStr":
                    text = "".join(cell.find("s:is", XML_NS).itertext())
                values[cell_column(address)] = (address, text)
            rows.append(values)
        return sheet.attrib["name"], rows


def parse_var_columns(rows):
    """解析单行或多行 ##var 表头（支持 *list 字段与子列展开）。"""
    var_rows = [row for row in rows if row.get(1, ("", ""))[1] == "##var"]
    if not var_rows:
        raise ValueError("工作表缺少 ##var 行")
    primary = var_rows[0]
    secondary = var_rows[1] if len(var_rows) > 1 else {}
    max_col = max((max(row.keys()) for row in var_rows if row), default=1)
    flat_fields = {}
    expanded_groups = {}  # field -> [(col, sub_field), ...]
    active_star = None
    for column in range(2, max_col + 1):
        top = primary.get(column, ("", ""))[1].strip()
        sub = secondary.get(column, ("", ""))[1].strip()
        if top.startswith("*"):
            active_star = top[1:]
            expanded_groups.setdefault(active_star, []).append((column, sub))
        elif top:
            active_star = None
            flat_fields[column] = top
        elif active_star and sub:
            expanded_groups.setdefault(active_star, []).append((column, sub))
    return flat_fields, expanded_groups


def field_descriptions(input_root, schema):
    descriptions = {}
    for table in schema.findall("table"):
        bean_name = table.attrib["value"]
        workbook = input_root / "Data" / table.attrib["input"]
        unused_sheet, rows = read_sheet(workbook)
        flat_fields, expanded_groups = parse_var_columns(rows)
        desc_row = next((row for row in rows if row.get(1, ("", ""))[1] in ("##desc", "##")), {})
        mapping = {
            field: desc_row.get(column, ("", ""))[1].strip()
            for column, field in flat_fields.items()
        }
        for field, sub_cols in expanded_groups.items():
            sub_labels = [desc_row.get(column, ("", ""))[1].strip() or sub for column, sub in sub_cols]
            mapping[field] = f"内联列表（{' / '.join(sub_labels)}）"
        descriptions[bean_name] = mapping
    return descriptions


def annotate_generated_fields(generated, input_root, schema):
    descriptions = field_descriptions(input_root, schema)
    field_pattern = re.compile(r"^(\s*)public readonly (?P<type>.+?) (?P<name>[A-Za-z_][A-Za-z0-9_]*);$")
    annotated = 0
    for source in sorted((generated / "Code").glob("*.cs")):
        field_descriptions_for_bean = descriptions.get(source.stem)
        if not field_descriptions_for_bean:
            continue
        lines = source.read_text(encoding="utf-8-sig").splitlines(keepends=True)
        output = []
        seen = set()
        for line in lines:
            match = field_pattern.match(line.rstrip("\r\n"))
            if match and match["name"] in {
                field[:1].upper() + field[1:] for field in field_descriptions_for_bean
            }:
                property_name = match["name"]
                field_name = next(
                    field for field in field_descriptions_for_bean
                    if field[:1].upper() + field[1:] == property_name
                )
                comment = field_descriptions_for_bean[field_name]
                if comment:
                    indent = match[1]
                    output.extend([
                        f"{indent}/// <summary>\n",
                        f"{indent}/// {html.escape(comment, quote=False)}\n",
                        f"{indent}/// </summary>\n",
                    ])
                    annotated += 1
                    seen.add(field_name)
            output.append(line)
        missing = [field for field, comment in field_descriptions_for_bean.items() if comment and field not in seen]
        if missing:
            raise RuntimeError(f"生成 C# 缺少字段：{source.name}/{','.join(missing)}")
        source.write_text("".join(output), encoding="utf-8", newline="\n")
    return annotated


def normalize_generated_line_endings(generated):
    """统一 Luban 生成的 C# 与审阅 JSON 为 LF，保证跨平台内容哈希一致。"""
    for folder, pattern in (("Code", "*.cs"), ("Review", "*.json")):
        for path in sorted((generated / folder).rglob(pattern)):
            if path.is_file():
                raw = path.read_bytes()
                normalized = raw.replace(b"\r\n", b"\n")
                if normalized != raw:
                    path.write_bytes(normalized)


def source_map(input_root, schema):
    def col_label(column):
        label = ""
        remaining = column
        while remaining:
            remaining, digit = divmod(remaining - 1, 26)
            label = chr(65 + digit) + label
        return label

    entries = []
    raw_records = {}
    for table in schema.findall("table"):
        table_name = table.attrib["name"][2:]
        workbook_name = table.attrib["input"]
        sheet, rows = read_sheet(input_root / "Data" / workbook_name)
        fields, expanded_groups = parse_var_columns(rows)
        id_column = next(column for column, field in fields.items() if field == "id")
        table_records = []
        current_record = None
        current_expanded_counts = {}
        for row in rows:
            marker = row.get(1, ("", ""))[1]
            if marker.startswith("##"):
                continue
            record_id = row.get(id_column, ("", ""))[1]
            if not record_id:
                # 处理 *list 多行子记录
                if current_record is not None and expanded_groups:
                    any_cell = next((addr for addr, val in row.values() if addr and val != ""), "")
                    row_number = re.search(r"[0-9]+", any_cell)[0] if any_cell else ""
                    for field, sub_cols in expanded_groups.items():
                        sub_vals = {sub: row.get(col, ("", ""))[1] for col, sub in sub_cols}
                        if any(v != "" for v in sub_vals.values()):
                            idx = current_expanded_counts.get(field, 0)
                            current_expanded_counts[field] = idx + 1
                            current_record.setdefault(field, []).append(sub_vals)
                            first_col = sub_cols[0][0]
                            first_addr = row.get(first_col, ("", ""))[0] or (col_label(first_col) + row_number)
                            entries.append(dict(Table=table_name, RecordId=current_record["id"],
                                                FieldPath=f"{field}[{idx}]", Workbook="Data/" + workbook_name,
                                                Worksheet=sheet, Cell=first_addr))
                            for col, sub in sub_cols:
                                if not sub:
                                    continue
                                c_addr = row.get(col, ("", ""))[0] or (col_label(col) + row_number)
                                entries.append(dict(Table=table_name, RecordId=current_record["id"],
                                                    FieldPath=f"{field}[{idx}].{sub}", Workbook="Data/" + workbook_name,
                                                    Worksheet=sheet, Cell=c_addr))
                continue
            values = {field: row.get(column, ("", ""))[1] for column, field in fields.items()}
            for field in expanded_groups:
                values[field] = []
            table_records.append(values)
            current_record = values
            current_expanded_counts = {}
            row_number = re.search(r"[0-9]+", row[id_column][0])[0]
            for column, field in fields.items():
                address, value = row.get(column, ("", ""))
                if not address:
                    address = col_label(column) + row_number
                base = dict(Table=table_name, RecordId=record_id, FieldPath=field,
                            Workbook="Data/" + workbook_name, Worksheet=sheet, Cell=address)
                entries.append(base)
                if field in ("effects", "onApply", "tick", "onEnter"):
                    for index, effect in enumerate(value.split("|") if value else []):
                        entries.append(dict(base, FieldPath=f"{field}[{index}]"))
                        bean_name = effect.split(",")[0]
                        bean = next((item for item in schema.findall("bean") if item.attrib["name"] == bean_name), None)
                        nested = ["$type"] + ([item.attrib["name"] for item in bean.findall("var")] if bean is not None else [])
                        for child in nested:
                            entries.append(dict(base, FieldPath=f"{field}[{index}].{child}"))
                elif field == "inlineMods":
                    inline_bean = next((item for item in schema.findall("bean") if item.attrib["name"] == "InlineModifier"), None)
                    nested = [item.attrib["name"] for item in inline_bean.findall("var")] if inline_bean is not None else []
                    for index, unused in enumerate(value.split("|") if value else []):
                        entries.append(dict(base, FieldPath=f"{field}[{index}]"))
                        for child in nested:
                            entries.append(dict(base, FieldPath=f"{field}[{index}].{child}"))
                elif field in ("abilities", "spawns", "mods", "reactions", "contextRules", "grantAbilities", "dependencies", "tags", "blockedByTags"):
                    for index, unused in enumerate(value.split(",") if value else []):
                        entries.append(dict(base, FieldPath=f"{field}[{index}]"))
                elif field == "condition":
                    condition_paths(value, "condition", base, schema, entries)
            for field, sub_cols in expanded_groups.items():
                first_col = sub_cols[0][0]
                first_addr = row.get(first_col, ("", ""))[0] or (col_label(first_col) + row_number)
                entries.append(dict(Table=table_name, RecordId=record_id, FieldPath=field,
                                    Workbook="Data/" + workbook_name, Worksheet=sheet, Cell=first_addr))
                sub_vals = {sub: row.get(col, ("", ""))[1] for col, sub in sub_cols}
                if any(v != "" for v in sub_vals.values()):
                    current_expanded_counts[field] = 1
                    values[field].append(sub_vals)
                    entries.append(dict(Table=table_name, RecordId=record_id, FieldPath=f"{field}[0]",
                                        Workbook="Data/" + workbook_name, Worksheet=sheet, Cell=first_addr))
                    for col, sub in sub_cols:
                        if not sub:
                            continue
                        c_addr = row.get(col, ("", ""))[0] or (col_label(col) + row_number)
                        entries.append(dict(Table=table_name, RecordId=record_id, FieldPath=f"{field}[0].{sub}",
                                            Workbook="Data/" + workbook_name, Worksheet=sheet, Cell=c_addr))
        raw_records[table_name] = table_records
    return sorted(entries, key=lambda entry: (entry["Table"], entry["RecordId"], entry["FieldPath"])), raw_records


def condition_fields(value, prefix, schema):
    beans = {item.attrib["name"]: item for item in schema.findall("bean")}
    tokens = value.split(",")
    cursor = 0
    fields = []
    errors = []

    def visit(path, depth):
        nonlocal cursor
        fields.append((path + ".$type", "", ""))
        if cursor >= len(tokens) or depth > 32:
            errors.append(("InvalidBeanShape", path, "Condition 数据不足或嵌套超过 32 层"))
            return False
        name = tokens[cursor]
        cursor += 1
        bean = beans.get(name)
        if bean is None or bean.attrib.get("parent") != "Condition":
            errors.append(("UnknownBean", path + ".$type", "未知 Condition Bean：" + name))
            return False
        for child in bean.findall("var"):
            field = path + "." + child.attrib["name"]
            data_type = child.attrib["type"]
            fields.append((field, "", ""))
            if data_type == "Condition":
                if not visit(field, depth + 1):
                    return False
            elif data_type.endswith(",Condition"):
                index = 0
                while cursor < len(tokens) and tokens[cursor] != "}":
                    if not visit(field + f"[{index}]", depth + 1):
                        return False
                    index += 1
                if cursor >= len(tokens):
                    errors.append(("InvalidBeanShape", field, "Condition 列表缺少结束标记 }"))
                    return False
                cursor += 1
            elif cursor < len(tokens) and tokens[cursor] != "}":
                fields.append((field, data_type, tokens[cursor]))
                cursor += 1
            else:
                errors.append(("InvalidBeanShape", field, "Condition 参数数量不匹配"))
                return False
        return True

    if visit(prefix, 0) and cursor != len(tokens):
        errors.append(("InvalidBeanShape", prefix, "Condition 参数数量不匹配"))
    return fields, errors


def condition_paths(value, prefix, base, schema, entries):
    fields, unused = condition_fields(value, prefix, schema)
    for field in sorted({field for field, data_type, token in fields}):
        entries.append(dict(base, FieldPath=field))


def diagnostic(code, table, record, field, message, sources, chain=None):
    location = next((entry for entry in sources if entry["Table"] == table and entry["RecordId"] == record and entry["FieldPath"] == field), {})
    return dict(Code=code, Table=table, RecordId=record, FieldPath=field,
                ReferenceChain=chain or [f"{table}/{record}/{field}"], Message=message,
                Workbook=location.get("Workbook", ""), Worksheet=location.get("Worksheet", ""), Cell=location.get("Cell", ""))


def structural_errors(schema, records, sources):
    errors = []
    beans = {item.attrib["name"]: item for item in schema.findall("bean")}
    tables = {item.attrib["name"]: item for item in schema.findall("table")}
    enums = {item.attrib["name"]: {child.attrib["name"] for child in item.findall("var")} for item in schema.findall("enum")}
    known_ids = {"Tb" + table: {record["id"] for record in entries} for table, entries in records.items()}
    for table_name, entries in records.items():
        seen = set()
        field_schema = beans[tables["Tb" + table_name].attrib["value"]].findall("var")
        for record in entries:
            identity = record["id"]
            if identity in seen:
                errors.append(diagnostic("DuplicateRecord", table_name, identity, "id", "记录 ID 重复", sources))
            seen.add(identity)
            for definition in field_schema:
                field = definition.attrib["name"]
                value = record.get(field, "")
                data_type = definition.attrib["type"]
                reference = field_reference(definition)
                if reference:
                    reference_table, allow_empty = reference
                    values = (value.split(",") if value else []) if "list" in data_type else [value]
                    for index, target in enumerate(values):
                        if target == "" and allow_empty:
                            continue
                        if target not in known_ids[reference_table]:
                            field_path = f"{field}[{index}]" if "list" in data_type else field
                            errors.append(diagnostic("MissingReference", table_name, identity, field_path,
                                                     f"引用不存在：{reference_table[2:]}/{target}", sources,
                                                     [f"{table_name}/{identity}/{field_path}", f"{reference_table[2:]}/{target}"]))
                if field in ("effects", "onApply", "tick", "onEnter") and value:
                    for index, effect in enumerate(value.split("|")):
                        tokens = effect.split(",")
                        bean = beans.get(tokens[0])
                        prefix = f"{field}[{index}]"
                        if bean is None or bean.attrib.get("parent") != "Effect":
                            errors.append(diagnostic("UnknownBean", table_name, identity, prefix + ".$type", f"未知 Effect Bean：{tokens[0]}", sources))
                            continue
                        children = bean.findall("var")
                        if len(tokens) != len(children) + 1:
                            errors.append(diagnostic("InvalidBeanShape", table_name, identity, prefix, "Bean 参数数量不匹配", sources))
                            continue
                        for child, token in zip(children, tokens[1:]):
                            child_type = child.attrib["type"]
                            if child_type.split("#", 1)[0] == "string":
                                if token == "":
                                    errors.append(diagnostic("InvalidBeanShape", table_name, identity,
                                                             prefix + "." + child.attrib["name"],
                                                             'Bean 字符串空值必须显式填写双引号 ""，不得省略参数', sources))
                                elif token == '""':
                                    token = ""
                            reference = field_reference(child)
                            if reference:
                                reference_table, allow_empty = reference
                                if not (token == "" and allow_empty) and token not in known_ids[reference_table]:
                                    child_path = prefix + "." + child.attrib["name"]
                                    errors.append(diagnostic("MissingReference", table_name, identity, child_path,
                                                             f"引用不存在：{reference_table[2:]}/{token}", sources,
                                                             [f"{table_name}/{identity}/{child_path}", f"{reference_table[2:]}/{token}"]))
                            scalar_error(child.attrib["type"], token, table_name, identity, prefix + "." + child.attrib["name"], sources, errors)
                if field == "inlineMods" and value:
                    inline_bean = beans.get("InlineModifier")
                    children = inline_bean.findall("var") if inline_bean is not None else []
                    if isinstance(value, list):
                        for index, item in enumerate(value):
                            prefix = f"{field}[{index}]"
                            for child in children:
                                token = item.get(child.attrib["name"], "")
                                if token == "":
                                    errors.append(diagnostic("InvalidBeanShape", table_name, identity, prefix + "." + child.attrib["name"], "InlineModifier 子列缺少必填值", sources))
                                else:
                                    scalar_error(child.attrib["type"], token, table_name, identity, prefix + "." + child.attrib["name"], sources, errors)
                    else:
                        for index, item in enumerate(value.split("|")):
                            tokens = item.split(",")
                            prefix = f"{field}[{index}]"
                            if len(tokens) != len(children):
                                errors.append(diagnostic("InvalidBeanShape", table_name, identity, prefix, "InlineModifier 参数数量不匹配", sources))
                                continue
                            for child, token in zip(children, tokens):
                                scalar_error(child.attrib["type"], token, table_name, identity, prefix + "." + child.attrib["name"], sources, errors)
                if data_type.split("#", 1)[0] == "Condition":
                    condition_errors(value, table_name, identity, field, schema, sources, errors)
                scalar_error(data_type, value, table_name, identity, field, sources, errors)
                if data_type in enums and value not in enums[data_type]:
                    errors.append(diagnostic("InvalidEnum", table_name, identity, field, f"未知 {data_type}：{value}", sources))
    return errors


def scalar_error(data_type, value, table, identity, field, sources, errors):
    if data_type not in ("int", "long", "double", "bool"):
        return
    try:
        if data_type == "bool":
            if value.lower() not in ("true", "false", "0", "1"):
                raise ValueError()
        elif data_type == "double":
            float(value)
        else:
            parsed = int(value)
            bound = 2 ** (31 if data_type == "int" else 63)
            if not -bound <= parsed < bound:
                raise ValueError()
    except ValueError:
        errors.append(diagnostic("InvalidScalar", table, identity, field, f"无法解析 {data_type}：{value}", sources))


def condition_errors(value, table, identity, prefix, schema, sources, errors):
    fields, problems = condition_fields(value, prefix, schema)
    for code, field, message in problems:
        errors.append(diagnostic(code, table, identity, field, message, sources))
    for field, data_type, token in fields:
        scalar_error(data_type, token, table, identity, field, sources, errors)


def field_reference(definition):
    match = re.search(r"ref=([A-Za-z0-9_.]+)(\?)?", definition.attrib["type"])
    return (match[1], bool(match[2])) if match else None


def run(command, cwd, log):
    result = subprocess.run(command, cwd=cwd, text=True, encoding="utf-8", errors="replace",
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    log.write(result.stdout)
    log.flush()
    if result.returncode:
        raise RuntimeError(result.stdout[-10000:])
    return result.stdout


def coordinates_code(generated, sources):
    quote = lambda value: json.dumps(value, ensure_ascii=True)
    rows = ["            new[] { " + ", ".join(quote(entry[key]) for key in ("Table", "RecordId", "FieldPath", "Workbook", "Worksheet", "Cell")) + " }," for entry in sources]
    hashes = ["            { " + quote(path.stem) + ", " + quote(digest(path)) + " }," for path in sorted((generated / "Bin").glob("*.bytes"))]
    code = "using System.Collections.Generic;\n\nnamespace ATFramework.Battle.Content.Generated\n{\n    public static class GeneratedContentCoordinates\n    {\n        public static readonly string[][] Rows =\n        {\n" + "\n".join(rows) + "\n        };\n        public static readonly IReadOnlyDictionary<string, string> DataHashes = new Dictionary<string, string>\n        {\n" + "\n".join(hashes) + "\n        };\n    }\n}\n"
    (generated / "Code/GeneratedContentCoordinates.cs").write_text(code, encoding="utf-8", newline="\n")


def identity_code(generated, content_hash):
    (generated / "Code/GeneratedContentIdentity.cs").write_text(
        'namespace ATFramework.Battle.Content.Generated\n{\n    public static class GeneratedContentIdentity\n    {\n        public const string ContentHash = "' + content_hash + '";\n    }\n}\n', encoding="utf-8", newline="\n")
    (generated / "Bin/contentidentity.bytes").write_text(content_hash + "\n", encoding="utf-8", newline="\n")
    (generated / "Resources/BattleContent/contentidentity.bytes").write_text(content_hash + "\n", encoding="utf-8", newline="\n")


def preserve_meta(generated, previous):
    for path in sorted(generated.rglob("*")):
        if path.name.endswith(".meta"):
            continue
        relative = path.relative_to(generated)
        meta = path.with_name(path.name + ".meta")
        old = previous / (str(relative) + ".meta")
        if old.is_file():
            shutil.copyfile(old, meta)
        else:
            guid = hashlib.sha256(("ATFramework.BattleContent.Generated/" + relative.as_posix()).encode()).hexdigest()[:32]
            meta.write_text("fileFormatVersion: 2\nguid: " + guid + ("\nfolderAsset: yes" if path.is_dir() else "") + "\n", encoding="utf-8", newline="\n")


def atomic_publish(generated, destination):
    platform_fs.publish_directory(generated, destination)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--input", type=Path, default=ROOT / "Content/Battle")
    parser.add_argument("--output", type=Path, default=ROOT / "Assets/unPack/Script/BattleContent/Generated")
    parser.add_argument("--result", type=Path)
    options = parser.parse_args()
    input_root = options.input.resolve()
    output_root = options.output.resolve()
    result_file = options.result or ROOT / "Tools/BattleContent/Results/export.json"
    vendor = Path(__file__).parent / "Vendor/Luban"
    sources = []
    try:
        lock = json.loads((vendor.parent / "toolchain-lock.json").read_text(encoding="utf-8"))
        if files_digest(vendor) != lock["Tool"] or files_digest(ROOT / "Assets/unPack/Script/BattleContent/LubanRuntime", "*.cs") != lock["Runtime"]:
            raise RuntimeError("工具或配套运行库 SHA256 与 toolchain-lock.json 不一致")
        schema = ET.parse(input_root / "Schemas/battle.xml").getroot()
        sources, records = source_map(input_root, schema)
        errors = structural_errors(schema, records, sources)
    except (RuntimeError, OSError, ValueError, KeyError, ET.ParseError, StopIteration, zipfile.BadZipFile) as error:
        write_json(result_file, {"Success": False, "Diagnostics": [diagnostic("ExportFailure", "", "", "", str(error), sources)]})
        print(str(error), file=sys.stderr)
        return 1
    if errors:
        write_json(result_file, {"Success": False, "Stage": "Structure", "Diagnostics": errors})
        print(json.dumps(errors, ensure_ascii=False, indent=2), file=sys.stderr)
        return 1
    output_root.parent.mkdir(parents=True, exist_ok=True)
    stage_parent = platform_fs.staging_parent_for(ROOT / "Tools/BattleContent", output_root)
    stage = Path(tempfile.mkdtemp(prefix=".staging-", dir=stage_parent))
    try:
        stage_input = stage / "Input"
        shutil.copytree(input_root, stage_input)
        generated = stage / "Generated"
        generated.mkdir()
        log_path = ROOT / "Tools/BattleContent/.cache/export.log"
        log_path.parent.mkdir(parents=True, exist_ok=True)
        dotnet = os.environ.get("BATTLE_CONTENT_DOTNET", "dotnet")
        with log_path.open("w", encoding="utf-8", newline="\n") as log:
            version = subprocess.run([dotnet, str(vendor / "Luban.dll"), "--version"], cwd=vendor,
                                     text=True, encoding="utf-8", errors="replace",
                                     stdout=subprocess.PIPE, stderr=subprocess.STDOUT).stdout.strip()
            log.write(version + "\n")
            if lock["Version"] not in version:
                raise RuntimeError("需要已锁定的 LuBan 4.5.0")
            for format_name, directory, extra in [("bin", "Bin", ["-c", "cs-bin"]), ("json", "Review", [])]:
                run([dotnet, str(vendor / "Luban.dll"), "--conf", str(stage_input / "luban.conf"),
                     "-t", "battle", *extra, "-d", format_name, "--validationFailAsError",
                     "-x", "outputCodeDir=" + str(generated / "Code"),
                     "-x", "outputDataDir=" + str(generated / directory)], vendor, log)
            normalize_generated_line_endings(generated)
            annotate_generated_fields(generated, stage_input, schema)
            shutil.copytree(generated / "Bin", generated / "Resources/BattleContent")
            coordinates_code(generated, sources)
            identity_code(generated, "0" * 64)
            write_json(generated / "ATFramework.Battle.Content.LubanGenerated.asmdef", {
                "name": "ATFramework.Battle.Content.LubanGenerated",
                "rootNamespace": "ATFramework.Battle.Content.Generated",
                "references": ["ATFramework.Battle.Content.LubanRuntime"],
                "autoReferenced": False, "noEngineReferences": True,
            })
            write_json(generated / "source-map.json", {"ContractVersion": CONTRACT, "Entries": sources})
            buffer = io.StringIO()
            writer = csv.DictWriter(buffer, fieldnames=["Table", "RecordId", "FieldPath", "Workbook", "Worksheet", "Cell"])
            writer.writeheader()
            writer.writerows(sources)
            (generated / "source-map.csv").write_text(buffer.getvalue(), encoding="utf-8", newline="")
            validation_file = stage / "adapter-validation.json"
            app_dir = stage / "build" / "app"
            build_command = [
                dotnet, "build", "--configuration", "Release", "--nologo", "-nodeReuse:false",
                "-p:UseSharedCompilation=false",
                str(ROOT / "Tests/Standalone/Battle.Content.Tests/Battle.Content.Tests.csproj"),
                "-p:BattleGeneratedDirectory=" + str(generated),
                "-p:BattleContentBuildRoot=" + str(stage / "build"),
                "--output", str(app_dir),
            ]
            build_result = subprocess.run(build_command, cwd=ROOT, text=True, encoding="utf-8", errors="replace",
                                          stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
            log.write(build_result.stdout)
            if build_result.returncode:
                raise RuntimeError(build_result.stdout[-12000:])
            command = [dotnet, str(app_dir / "Battle.Content.Tests.dll"), "validate", str(generated), str(validation_file)]
            result = subprocess.run(command, cwd=ROOT, text=True, encoding="utf-8", errors="replace",
                                    stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
            log.write(result.stdout)
            if not validation_file.exists():
                raise RuntimeError(result.stdout[-12000:])
            validation = json.loads(validation_file.read_text(encoding="utf-8"))
            if result.returncode or not validation["Success"]:
                validation["Stage"] = "Adapter"
                write_json(result_file, validation)
                print(json.dumps(validation, ensure_ascii=False, indent=2), file=sys.stderr)
                return 1
            identity = {
                "ContractVersion": CONTRACT,
                "Schema": files_digest(stage_input / "Schemas"),
                "Configuration": digest(stage_input / "luban.conf"),
                "Generated": {name: value for name, value in files_digest(generated).items() if name not in DERIVED_FILES},
                "Tool": lock["Tool"],
                "Runtime": lock["Runtime"],
                "Adapter": files_digest(ROOT / "Assets/unPack/Script/BattleContent/Luban", "*.cs"),
                "Actors": files_digest(ROOT / "Assets/unPack/Script/Actors", "*.cs"),
            }
            content_hash = hashlib.sha256(json.dumps(identity, sort_keys=True, separators=(",", ":")).encode()).hexdigest()
            identity_code(generated, content_hash)
            write_json(generated / "manifest.json", {"ContentHash": content_hash, "Identity": identity, "DerivedFiles": sorted(DERIVED_FILES)})
            write_json(generated / "source-workbooks.json", {"Workbooks": files_digest(stage_input / "Data", "*.xlsx")})
            preserve_meta(generated, output_root)
            if files_digest(input_root / "Data", "*.xlsx") != files_digest(stage_input / "Data", "*.xlsx"):
                raise RuntimeError("导出期间源 Excel 变化，本次结果不发布")
            atomic_publish(generated, output_root)
        write_json(result_file, {"Success": True, "ContentHash": content_hash, "Diagnostics": [], "Tables": len(records)})
        print("LuBan export OK " + content_hash)
        return 0
    except (RuntimeError, OSError) as error:
        errors = [diagnostic("ExportFailure", "", "", "", str(error), sources)]
        write_json(result_file, {"Success": False, "Diagnostics": errors})
        print(str(error), file=sys.stderr)
        return 1
    finally:
        shutil.rmtree(stage)


if __name__ == "__main__":
    sys.exit(main())
