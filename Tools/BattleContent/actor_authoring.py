#!/usr/bin/env python3
"""Actor 工作台的工作簿桥接器；唯一数值源仍为 Content/Battle/Data 的 Excel。"""

import argparse
import ctypes
import errno
import fcntl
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


ROOT = Path(__file__).resolve().parents[2]
SHEET_NS = "http://schemas.openxmlformats.org/spreadsheetml/2006/main"
NS = {"s": SHEET_NS}
PROFILE_FIELDS = (
    "id", "name", "kind", "faction", "defaultControl", "movement", "combat", "interaction",
    "presentationId", "battleTemplateId", "aiStrategy", "walkSpeedMetersPerSecond", "interactionKey",
)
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
            "Code": code, "Message": message, "Table": "ActorProfile", "RecordId": record,
            "FieldPath": field, "Workbook": "Data/ActorProfile角色档案配置表.xlsx", "Worksheet": "ActorProfile",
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
    fields = {column: text for column, (unused_address, text) in headers.items() if column > 1 and text}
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
    return revision, inputs["data/ActorProfile角色档案配置表.xlsx"]


def source_revision(input_root):
    return source_state(input_root)[0]


def read_profiles(source):
    profiles = table_records(source)
    for profile in profiles:
        for field in BOOLEAN_FIELDS:
            token = profile[field].lower()
            if token not in ("true", "false", "1", "0"):
                raise AuthoringFailure("InvalidBoolean", "布尔值必须是 true/false", profile["id"], field)
            profile[field] = token in ("true", "1")
        profile["walkSpeedMetersPerSecond"] = float(profile["walkSpeedMetersPerSecond"])
    return profiles


def snapshot(input_root, message="已读取角色配置源"):
    # 前后摘要一致才返回快照，避免外部 Excel 正在保存时混合两批依赖。
    before = source_revision(input_root)
    profiles = read_profiles(input_root / "Data/ActorProfile角色档案配置表.xlsx")
    battle_templates = table_records(input_root / "Data/Actor角色配置表.xlsx")
    after = source_revision(input_root)
    if before != after:
        raise AuthoringFailure("SourceChanged", "读取期间配置源变化，请重新读取")
    return {
        "success": True, "message": message, "revision": after, "profiles": profiles,
        "battleTemplates": battle_templates,
        "presentations": sorted({record["presentationId"] for record in profiles + battle_templates}),
        "diagnostics": [],
    }


def validate_profiles(profiles, battle_ids):
    if not isinstance(profiles, list) or len(profiles) > 10000:
        raise AuthoringFailure("InvalidProfiles", "角色记录必须是数组，最多 10000 条")
    known = set()
    for record in profiles:
        if not isinstance(record, dict) or set(record) != set(PROFILE_FIELDS):
            raise AuthoringFailure("InvalidFields", "ActorProfile 字段与当前 schema 不一致")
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


def write_profiles(source, destination, profiles):
    """只替换 ActorProfile 首表的数据块；保留其他 ZIP 成员、三行表头和首条记录的单元格样式。"""
    unused_sheet, rows = battle_export.read_sheet(source)
    headers = next(row for row in rows if row.get(1, ("", ""))[1] == "##var")
    columns = [(column, text) for column, (unused_address, text) in headers.items() if column > 1 and text]
    fields = [field for unused_column, field in columns]
    if len(fields) != len(PROFILE_FIELDS) or set(fields) != set(PROFILE_FIELDS):
        raise AuthoringFailure("InvalidFields", "ActorProfile 的 ##var 必须完整且不重复地列出当前字段")
    with zipfile.ZipFile(source) as original:
        member = first_sheet_member(original)
        sheet = ET.fromstring(original.read(member))
        data = sheet.find("s:sheetData", NS)
        styles = {}
        for row in list(data):
            row_number = int(row.attrib["r"])
            if row_number <= 3:
                continue
            for cell in row:
                if cell.find("s:f", NS) is not None:
                    raise AuthoringFailure("FormulaSource", "配置数据块含公式，请在 Excel 中确认后再编辑")
                column = battle_export.cell_column(cell.attrib["r"])
                styles.setdefault(column, cell.attrib.get("s"))
            data.remove(row)
        for row_number, profile in enumerate(profiles, 4):
            row = ET.SubElement(data, "{" + SHEET_NS + "}row", {"r": str(row_number)})
            inline_cell(row, 1, row_number, "", styles.get(1))
            for column, field in sorted(columns):
                inline_cell(row, column, row_number, profile[field], styles.get(column))
        dimension = sheet.find("s:dimension", NS)
        if dimension is not None:
            dimension.attrib["ref"] = "A1:" + column_name(max(column for column, unused_field in columns)) + str(max(3, len(profiles) + 3))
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
        for field in PROFILE_FIELDS:
            if actual[field] != expected[field]:
                raise AuthoringFailure("WriteVerification", "工作簿往返字段值不一致，旧文件保留", expected["id"], field)


def atomic_exchange(candidate, source):
    """只使用内核的双路径交换；平台、libc 或文件系统不支持时拒绝覆盖。"""
    library = ctypes.CDLL(None, use_errno=True)
    if sys.platform == "darwin":
        function = getattr(library, "renameatx_np", None)
        directory_fd = -2
    elif sys.platform.startswith("linux"):
        function = getattr(library, "renameat2", None)
        directory_fd = -100
    else:
        function = None
    if function is None:
        raise OSError(errno.ENOTSUP, "此平台没有可用的原子文件交换，拒绝覆盖")
    function.argtypes = [ctypes.c_int, ctypes.c_char_p, ctypes.c_int, ctypes.c_char_p, ctypes.c_uint]
    function.restype = ctypes.c_int
    result = function(directory_fd, os.fsencode(candidate), directory_fd, os.fsencode(source), 2)
    if result:
        raise OSError(ctypes.get_errno(), "原子文件交换失败，拒绝回落到覆盖写入")


def save(input_root, request):
    """交换后永久保留 displaced 路径；冲突不回滚，不承诺与外部编辑器组成 CAS。"""
    input_root = input_root.resolve()
    revision, expected_digest = source_state(input_root)
    if not isinstance(request, dict) or request.get("revision") != revision:
        raise AuthoringFailure("SourceConflict", "Excel 或 schema 已被外部修改，请重新读取并合并草稿后保存")
    profiles = request.get("profiles")
    battle_ids = {record["id"] for record in table_records(input_root / "Data/Actor角色配置表.xlsx")}
    validate_profiles(profiles, battle_ids)
    source = input_root / "Data/ActorProfile角色档案配置表.xlsx"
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
        result = subprocess.run(command, cwd=ROOT, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        report = json.loads(result_file.read_text()) if result_file.exists() else {}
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


def create_seed_workbook(destination, schema_path, profiles):
    """仅用于首次建立新表，不覆盖已有设计师工作簿。"""
    schema = ET.parse(schema_path).getroot()
    fields = schema.find("bean[@name='ActorProfileRecord']").findall("var")
    worksheet = ET.Element("{" + SHEET_NS + "}worksheet")
    views = ET.SubElement(worksheet, "{" + SHEET_NS + "}sheetViews")
    view = ET.SubElement(views, "{" + SHEET_NS + "}sheetView", {"workbookViewId": "0"})
    ET.SubElement(view, "{" + SHEET_NS + "}pane", {"ySplit": "3", "topLeftCell": "B4", "state": "frozen"})
    data = ET.SubElement(worksheet, "{" + SHEET_NS + "}sheetData")
    matrix = [["##var"] + [field.attrib["name"] for field in fields],
              ["##type"] + [field.attrib["type"] for field in fields],
              ["##desc"] + [field.attrib["name"] for field in fields]]
    matrix += [[""] + [profile[field] for field in PROFILE_FIELDS] for profile in profiles]
    for row_number, values in enumerate(matrix, 1):
        row = ET.SubElement(data, "{" + SHEET_NS + "}row", {"r": str(row_number)})
        for column, value in enumerate(values, 1):
            inline_cell(row, column, row_number, value)
    with zipfile.ZipFile(destination, "x", zipfile.ZIP_DEFLATED) as output:
        output.writestr("[Content_Types].xml", '<?xml version="1.0"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/></Types>')
        output.writestr("_rels/.rels", '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>')
        output.writestr("xl/workbook.xml", '<workbook xmlns="' + SHEET_NS + '" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="ActorProfile" sheetId="1" r:id="rId1"/></sheets></workbook>')
        output.writestr("xl/_rels/workbook.xml.rels", '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>')
        output.writestr("xl/worksheets/sheet1.xml", ET.tostring(worksheet, encoding="utf-8", xml_declaration=True))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=("read", "save", "validate", "export"))
    parser.add_argument("--input", type=Path, default=ROOT / "Content/Battle")
    parser.add_argument("--output", type=Path, default=ROOT / "Assets/unPack/Script/BattleContent/Generated")
    options = parser.parse_args()
    cache = ROOT / "Tools/BattleContent/.cache"
    cache.mkdir(parents=True, exist_ok=True)
    try:
        with (cache / "actor-authoring.lock").open("a") as lock:
            # 非阻塞抢占；工作台显示明确繁忙错误，不与另一个 writer 交错保存。
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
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
