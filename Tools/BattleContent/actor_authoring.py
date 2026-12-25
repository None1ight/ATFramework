#!/usr/bin/env python3
"""Actor 工作台的工作簿桥接器；唯一权威源为 Content/Battle/Data/Actor角色配置表.xlsx。"""

import argparse
import hashlib
import io
import json
import math
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
import zipfile

import export as battle_export
import platform_fs


ROOT = Path(__file__).resolve().parents[2]
SHEET_NS = "http://schemas.openxmlformats.org/spreadsheetml/2006/main"
NS = {"s": SHEET_NS}
ACTOR_WORKBOOK_NAME = "Actor角色配置表.xlsx"
ACTOR_WORKBOOK_REL = "Data/" + ACTOR_WORKBOOK_NAME
PROFILE_SHEET_FIELDS = (
    "id", "name", "kind", "faction", "defaultControl", "movement", "combat", "interaction",
    "presentationId", "aiStrategy", "walkSpeedMetersPerSecond", "interactionKey",
)
COMBAT_SHEET_FIELDS = (
    "maxHp", "maxEp", "attack", "magicAttack", "defense", "magicDefense", "speed",
    "movementMeters", "attackRangeMeters", "radiusMeters", "abilities",
)
ALL_SHEET_FIELDS = PROFILE_SHEET_FIELDS + COMBAT_SHEET_FIELDS
PROFILE_FIELDS = (
    "id", "name", "kind", "faction", "defaultControl", "movement", "combat", "interaction",
    "presentationId", "battleTemplateId", "aiStrategy", "walkSpeedMetersPerSecond", "interactionKey",
)
DEFAULT_NON_COMBAT_VALUES = {
    "maxHp": "0",
    "maxEp": "0",
    "attack": "0",
    "magicAttack": "0",
    "defense": "0",
    "magicDefense": "0",
    "speed": "0",
    "movementMeters": "0",
    "attackRangeMeters": "0",
    "radiusMeters": "0",
    "abilities": "",
}
BOOLEAN_FIELDS = {"movement", "combat", "interaction"}
ENUM_FIELDS = {
    "kind": ("Character", "Npc", "Enemy", "Boss"),
    "faction": ("Player", "Neutral", "Enemy"),
    "defaultControl": ("None", "Player", "Follow", "AI"),
    "aiStrategy": ("FullCandidates", "StationaryFirst"),
}
ET.register_namespace("", SHEET_NS)


class AuthoringFailure(ValueError):
    def __init__(self, code, message, record="", field="", recovery_paths=None):
        super().__init__(message)
        self.recovery_paths = list(recovery_paths or [])
        self.diagnostic = {
            "Code": code, "Message": message, "Table": "Actor", "RecordId": record,
            "FieldPath": field, "Workbook": ACTOR_WORKBOOK_REL, "Worksheet": "Actor",
        }


def column_name(index):
    name = ""
    while index:
        index, remainder = divmod(index - 1, 26)
        name = chr(65 + remainder) + name
    return name


def table_records(path):
    unused_sheet, rows = battle_export.read_sheet(path)
    headers = next(row for row in rows if row.get(1, ("", ""))[1] == "##var")
    columns = [(column, text) for column, (unused_address, text) in headers.items() if column > 1 and text]
    field_names = [field for unused_column, field in columns]
    if len(field_names) != len(ALL_SHEET_FIELDS) or set(field_names) != set(ALL_SHEET_FIELDS):
        raise AuthoringFailure("InvalidFields", "Actor 的 ##var 必须完整且不重复地列出当前字段")
    fields = dict(columns)
    id_column = next(column for column, field in fields.items() if field == "id")
    records = []
    for row in rows:
        if row.get(1, ("", ""))[1].startswith("##") or not row.get(id_column, ("", ""))[1]:
            continue
        records.append({field: row.get(column, ("", ""))[1] for column, field in fields.items()})
    return records


def source_state(input_root):
    inputs = {"data/" + key: value for key, value in battle_export.files_digest(input_root / "Data", "*.xlsx").items()}
    inputs.update({"schema/" + key: value for key, value in battle_export.files_digest(input_root / "Schemas").items()})
    inputs["luban.conf"] = battle_export.digest(input_root / "luban.conf")
    revision = hashlib.sha256(json.dumps(inputs, sort_keys=True).encode()).hexdigest()
    return revision, inputs["data/" + ACTOR_WORKBOOK_NAME]


def source_revision(input_root):
    return source_state(input_root)[0]


def read_profiles(source):
    rows = table_records(source)
    profiles = []
    for raw in rows:
        profile = {}
        for field in PROFILE_SHEET_FIELDS:
            value = raw[field]
            if field in BOOLEAN_FIELDS:
                token = value.lower()
                if token not in ("true", "false", "1", "0"):
                    raise AuthoringFailure("InvalidBoolean", "布尔值必须是 true/false", raw["id"], field)
                profile[field] = token in ("true", "1")
            elif field == "walkSpeedMetersPerSecond":
                profile[field] = float(value)
            else:
                profile[field] = value
        profile["battleTemplateId"] = profile["id"] if profile["combat"] else ""
        profiles.append(profile)
    return profiles


def snapshot(input_root, message="已读取角色配置源"):
    # 前后摘要一致才返回快照，避免外部 Excel 正在保存时混合两批依赖。
    before = source_revision(input_root)
    actor_path = input_root / ACTOR_WORKBOOK_REL
    profiles = read_profiles(actor_path)
    battle_templates = [
        {"id": row["id"], "name": row["name"], "presentationId": row["presentationId"]}
        for row in profiles if row["combat"]
    ]
    after = source_revision(input_root)
    if before != after:
        raise AuthoringFailure("SourceChanged", "读取期间配置源变化，请重新读取")
    return {
        "success": True, "message": message, "revision": after, "profiles": profiles,
        "battleTemplates": battle_templates,
        "presentations": sorted({record["presentationId"] for record in profiles}),
        "diagnostics": [],
    }


def validate_profiles(profiles, battle_ids):
    if not isinstance(profiles, list) or len(profiles) > 10000:
        raise AuthoringFailure("InvalidProfiles", "角色记录必须是数组，最多 10000 条")
    known = set()
    for record in profiles:
        if not isinstance(record, dict) or set(record) != set(PROFILE_FIELDS):
            raise AuthoringFailure("InvalidFields", "Actor 协议字段与当前 schema 不一致")
        identity = record["id"]
        for field in PROFILE_FIELDS:
            value = record[field]
            if field in BOOLEAN_FIELDS:
                if not isinstance(value, bool):
                    raise AuthoringFailure("InvalidBoolean", "能力开关必须为布尔值", str(identity), field)
            elif field == "walkSpeedMetersPerSecond":
                if isinstance(value, bool) or not isinstance(value, (float, int)) or not math.isfinite(value) or value < 0:
                    raise AuthoringFailure("InvalidSpeed", "速度必须为有限非负数", str(identity), field)
            elif not isinstance(value, str) or value != value.strip():
                raise AuthoringFailure("InvalidText", "文本必须是字符串且不能包含首尾空白", str(identity), field)
        for field in ("id", "name", "presentationId"):
            if not record[field]:
                raise AuthoringFailure("MissingValue", "角色 ID、名称和表现 ID 不能为空", identity, field)
        if identity in known:
            raise AuthoringFailure("DuplicateRecord", "角色 ID 重复", identity, "id")
        known.add(identity)
        for field, choices in ENUM_FIELDS.items():
            if record[field] not in choices:
                raise AuthoringFailure("InvalidEnum", "未知枚举值：" + record[field], identity, field)
        if record["combat"] != bool(record["battleTemplateId"]):
            raise AuthoringFailure("InvalidCombat", "战斗能力与战斗模板必须同时启用或同时为空", identity, "battleTemplateId")
        if record["combat"] and record["battleTemplateId"] not in battle_ids:
            raise AuthoringFailure("MissingReference", "战斗模板不存在", identity, "battleTemplateId")
        if record["interaction"] != bool(record["interactionKey"]):
            raise AuthoringFailure("InvalidInteraction", "交互能力与内容键必须同时启用或同时为空", identity, "interactionKey")
        if record["movement"] and record["walkSpeedMetersPerSecond"] <= 0:
            raise AuthoringFailure("InvalidSpeed", "移动角色的速度必须大于零", identity, "walkSpeedMetersPerSecond")
        if record["defaultControl"] == "Follow" and not record["movement"]:
            raise AuthoringFailure("InvalidControl", "Follow 控制需要移动能力", identity, "defaultControl")
        if record["defaultControl"] == "AI" and not (record["movement"] or record["combat"]):
            raise AuthoringFailure("InvalidControl", "AI 控制需要移动或战斗能力", identity, "defaultControl")


def inline_cell(parent, column, row, value, style=None):
    attributes = {"r": column_name(column) + str(row), "t": "inlineStr"}
    if style is not None:
        attributes["s"] = style
    cell = ET.SubElement(parent, "{" + SHEET_NS + "}c", attributes)
    text = ET.SubElement(ET.SubElement(cell, "{" + SHEET_NS + "}is"), "{" + SHEET_NS + "}t")
    text.text = str(value).lower() if isinstance(value, bool) else str(value)


def first_sheet_member(archive):
    workbook = ET.fromstring(archive.read("xl/workbook.xml"))
    first = workbook.find("s:sheets/s:sheet", NS)
    relation_id = first.attrib["{http://schemas.openxmlformats.org/officeDocument/2006/relationships}id"]
    relations = ET.fromstring(archive.read("xl/_rels/workbook.xml.rels"))
    target = next(item.attrib["Target"] for item in relations if item.attrib["Id"] == relation_id)
    return target.lstrip("/") if target.startswith("/") else "xl/" + target


def resolve_combat_columns(profile, existing_by_id):
    """在写回统一 Actor 表时无损保留既有战斗数值列；新增战斗行从指定模板复制战斗列。"""
    if not profile["combat"]:
        return dict(DEFAULT_NON_COMBAT_VALUES)
    template_id = profile.get("battleTemplateId", "")
    own = existing_by_id.get(profile["id"])
    source_row = None
    if template_id and template_id in existing_by_id:
        source_row = existing_by_id[template_id]
    elif own is not None:
        source_row = own
    if source_row is None:
        raise AuthoringFailure("MissingReference", "战斗模板不存在", profile["id"], "battleTemplateId")
    return {field: source_row.get(field, DEFAULT_NON_COMBAT_VALUES[field]) for field in COMBAT_SHEET_FIELDS}


def write_profiles(source, destination, profiles):
    """只替换 Actor 首表的数据块；保留其他 ZIP 成员、全部 ## 表头行、既有战斗数值列与单元格样式。"""
    raw_bytes = source.read() if hasattr(source, "read") else Path(source).read_bytes()
    existing_rows = table_records(io.BytesIO(raw_bytes))
    existing_by_id = {row["id"]: row for row in existing_rows}

    unused_sheet, rows = battle_export.read_sheet(io.BytesIO(raw_bytes))
    headers = next(row for row in rows if row.get(1, ("", ""))[1] == "##var")
    columns = [(column, text) for column, (unused_address, text) in headers.items() if column > 1 and text]
    fields = [field for unused_column, field in columns]
    if len(fields) != len(ALL_SHEET_FIELDS) or set(fields) != set(ALL_SHEET_FIELDS):
        raise AuthoringFailure("InvalidFields", "Actor 的 ##var 必须完整且不重复地列出当前字段")
    header_row_count = 0
    for row in rows:
        if row.get(1, ("", ""))[1].startswith("##"):
            header_row_count += 1
        else:
            break
    header_row_count = max(header_row_count, 3)
    with zipfile.ZipFile(io.BytesIO(raw_bytes)) as original:
        member = first_sheet_member(original)
        sheet = ET.fromstring(original.read(member))
        data = sheet.find("s:sheetData", NS)
        styles = {}
        data_row_height = None
        for row in list(data):
            row_number = int(row.attrib["r"])
            if row_number <= header_row_count:
                continue
            if data_row_height is None and "ht" in row.attrib:
                data_row_height = row.attrib["ht"]
            for cell in row:
                if cell.find("s:f", NS) is not None:
                    raise AuthoringFailure("FormulaSource", "配置数据块含公式，请在 Excel 中确认后再编辑")
                column = battle_export.cell_column(cell.attrib["r"])
                styles.setdefault(column, cell.attrib.get("s"))
            data.remove(row)
        for row_number, profile in enumerate(profiles, header_row_count + 1):
            merged = {field: profile[field] for field in PROFILE_SHEET_FIELDS}
            merged.update(resolve_combat_columns(profile, existing_by_id))
            row_attrs = {"r": str(row_number)}
            if data_row_height is not None:
                row_attrs["ht"] = data_row_height
                row_attrs["customHeight"] = "1"
            row = ET.SubElement(data, "{" + SHEET_NS + "}row", row_attrs)
            inline_cell(row, 1, row_number, "", styles.get(1))
            for column, field in sorted(columns):
                inline_cell(row, column, row_number, merged[field], styles.get(column))
        dimension = sheet.find("s:dimension", NS)
        if dimension is not None:
            dimension.attrib["ref"] = "A1:" + column_name(max(column for column, unused_field in columns)) + str(max(header_row_count, len(profiles) + header_row_count))
        with zipfile.ZipFile(destination, "w", zipfile.ZIP_DEFLATED) as output:
            for entry in original.infolist():
                output.writestr(entry, ET.tostring(sheet, encoding="utf-8", xml_declaration=True)
                                if entry.filename == member else original.read(entry.filename))


def verify_roundtrip(candidate, profiles):
    reread = read_profiles(candidate)
    if len(reread) != len(profiles):
        raise AuthoringFailure("WriteVerification", "工作簿往返记录数量不一致，旧文件保留")
    for expected, actual in zip(profiles, reread):
        if set(actual) != set(expected):
            raise AuthoringFailure("WriteVerification", "工作簿往返字段集合不一致，旧文件保留", expected["id"])
        for field in PROFILE_SHEET_FIELDS:
            if actual[field] != expected[field]:
                raise AuthoringFailure("WriteVerification", "工作簿往返字段值不一致，旧文件保留", expected["id"], field)
        expected_bt = expected["id"] if expected["combat"] else ""
        if actual["battleTemplateId"] != expected_bt:
            raise AuthoringFailure("WriteVerification", "工作簿往返战斗模板衍生值不一致，旧文件保留", expected["id"], "battleTemplateId")


def atomic_exchange(candidate, source):
    """原子交换 candidate 与 source，并保留被替换下来的原文件字节；平台不支持时拒绝覆盖。"""
    platform_fs.atomic_exchange_file(candidate, source)


def save(input_root, request):
    """交换后永久保留 displaced 路径；冲突不回滚，不承诺与外部编辑器组成 CAS。"""
    input_root = input_root.resolve()
    revision, expected_digest = source_state(input_root)
    if not isinstance(request, dict) or request.get("revision") != revision:
        raise AuthoringFailure("SourceConflict", "Excel 或 schema 已被外部修改，请重新读取并合并草稿后保存")
    profiles = request.get("profiles")
    source = input_root / ACTOR_WORKBOOK_REL
    existing_profiles = read_profiles(source)
    battle_ids = {record["id"] for record in existing_profiles if record["combat"]}
    validate_profiles(profiles, battle_ids)
    original = source.read_bytes()
    if hashlib.sha256(original).hexdigest() != expected_digest:
        raise AuthoringFailure("SourceConflict", "读取期间工作簿变化，旧文件保留")
    temporary = Path(tempfile.mkdtemp(prefix=".actor-save-", dir=input_root.parent))
    displaced = temporary / source.name
    exchange_started = False
    try:
        write_profiles(io.BytesIO(original), displaced, profiles)
        verify_roundtrip(displaced, profiles)
        if request["revision"] != source_revision(input_root):
            raise AuthoringFailure("SourceConflict", "保存期间源文件变化，旧工作簿保留")
        exchange_started = True
        try:
            atomic_exchange(displaced, source)
        except OSError as error:
            raise AuthoringFailure("AtomicExchangeFailed", "原子交换未完成，未回落到覆盖写入；候选保留于：" + str(displaced)
                                   + "；" + str(error), recovery_paths=[str(displaced)]) from error
        if battle_export.digest(displaced) != expected_digest:
            raise AuthoringFailure("SourceConflict", "交换时发现外部修改；草稿已进入源路径，不自动回滚。实际被替换的工作簿保留于："
                                   + str(displaced), recovery_paths=[str(displaced)])
        result = snapshot(input_root, "已保存配置源；请导出后创建新预览或新开局")
        result["displacedPath"] = str(displaced)
        return result
    except AuthoringFailure as error:
        if exchange_started and not error.recovery_paths:
            raise AuthoringFailure(error.diagnostic["Code"], "交换后的检查失败，源路径可能已更新；交换路径保留于："
                                   + str(displaced) + "；" + str(error), error.diagnostic["RecordId"],
                                   error.diagnostic["FieldPath"], recovery_paths=[str(displaced)]) from error
        raise
    except (OSError, ValueError, KeyError, StopIteration, ET.ParseError, zipfile.BadZipFile) as error:
        if exchange_started:
            raise AuthoringFailure("SaveVerification", "交换后的检查未完成，源路径可能已更新；交换路径保留于："
                                   + str(displaced) + "；" + str(error), recovery_paths=[str(displaced)]) from error
        raise
    finally:
        if not exchange_started:
            shutil.rmtree(temporary)


def run_export(input_root, output_root, publish):
    with tempfile.TemporaryDirectory(prefix="actor-check-") as directory:
        temporary = Path(directory)
        result_file = temporary / "result.json"
        destination = output_root if publish else temporary / "Generated"
        command = [sys.executable, str(Path(__file__).with_name("export.py")), "--input", str(input_root),
                   "--output", str(destination), "--result", str(result_file)]
        result = subprocess.run(command, cwd=ROOT, text=True, encoding="utf-8", errors="replace",
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        report = json.loads(result_file.read_text(encoding="utf-8")) if result_file.exists() else {}
        success = result.returncode == 0 and report.get("Success") is True
        response = snapshot(input_root) if success else {"success": False}
        response.update({
            "success": success,
            "message": ("正式导出成功，请等待 Unity 重新编译" if publish else "临时真实导表与冻结校验通过")
                       if success else "导出校验失败；已发布内容保持不变",
            "diagnostics": report.get("Diagnostics", []), "contentHash": report.get("ContentHash", ""),
            "log": result.stdout[-16000:],
        })
        return response


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=("read", "save", "validate", "export"))
    parser.add_argument("--input", type=Path, default=ROOT / "Content/Battle")
    parser.add_argument("--output", type=Path, default=ROOT / "Assets/unPack/Script/BattleContent/Generated")
    options = parser.parse_args()
    cache = ROOT / "Tools/BattleContent/.cache"
    cache.mkdir(parents=True, exist_ok=True)
    try:
        # 非阻塞抢占；工作台显示明确繁忙错误，不与另一个 writer 交错保存。
        with platform_fs.exclusive_lock(cache / "actor-authoring.lock"):
            if options.command == "read":
                result = snapshot(options.input)
            elif options.command == "save":
                result = save(options.input, json.load(sys.stdin))
            else:
                result = run_export(options.input, options.output, options.command == "export")
        print(json.dumps(result, ensure_ascii=False, allow_nan=False))
        return 0 if result["success"] else 1
    except BlockingIOError:
        result = {"success": False, "message": "另一个 Actor 配置操作正在运行，请完成后重试", "diagnostics": []}
    except (OSError, ValueError, KeyError, StopIteration, ET.ParseError, zipfile.BadZipFile) as error:
        result = {"success": False, "message": str(error),
                  "diagnostics": [error.diagnostic] if isinstance(error, AuthoringFailure) else []}
        if isinstance(error, AuthoringFailure) and error.recovery_paths:
            result["recoveryPaths"] = error.recovery_paths
    print(json.dumps(result, ensure_ascii=False))
    return 1


if __name__ == "__main__":
    sys.exit(main())
