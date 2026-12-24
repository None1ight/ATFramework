#!/usr/bin/env python3
"""统一美化与生成 Content/Battle/Data 下全部 LuBan 配置表（参照标准绿/粉多行表头样式）。

样式规范：
- Row 1..N (##var)：薄荷浅绿底 (#BCEBC1) + 深绿字 (#006100) + 四边细实线，支持 *list 多列合并展开
- ##type：柔粉红底 (#FAC5CE) + 暗红字 (#9C0006) + 四边细实线，子列上方横向合并
- ##group：柔粉红底 (#FAC5CE) + 暗红字 (#9C0006) + 四边细实线
- ##：薄荷浅绿底 (#BCEBC1) + 深绿字 (#006100) + 四边细实线，全中文可读列标题
- 数据行：纯白底 + 显示 Excel 原生网格线 + 微软雅黑 10pt + 合理行高与自适应列宽 + 冻结表头与前两列
"""

import argparse
import json
import os
import re
import shutil
import sys
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SHEET_NS = "http://schemas.openxmlformats.org/spreadsheetml/2006/main"
REL_NS = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
PKG_REL_NS = "http://schemas.openxmlformats.org/package/2006/relationships"
CT_NS = "http://schemas.openxmlformats.org/package/2006/content-types"

ET.register_namespace("", SHEET_NS)

# 样式索引（对应 STYLES_XML 中的 cellXfs 顺序，0 为内置默认样式）
STYLE_HEADER_GREEN = "1"       # ##var / ## 绿底深绿字，居中，四边细框
STYLE_HEADER_PINK = "2"        # ##type / ##group 粉底暗红字，居中，四边细框
STYLE_DATA_CENTER = "3"        # 常规数据：白底黑字，水平+垂直居中
STYLE_DATA_LEFT = "4"          # 长文本/列表数据：白底黑字，左对齐+垂直居中
STYLE_HEADER_GREEN_MARKER = "5"  # A 列 ##var / ## 标记：绿底深绿加粗，居中，四边细框
STYLE_HEADER_PINK_MARKER = "6"   # A 列 ##type / ##group 标记：粉底暗红加粗，居中，四边细框

# 哪些列表字段展开为多列子表头（*field + 子字段列）
EXPANDED_LIST_FIELDS = {
    ("Buff", "inlineMods"): "InlineModifier",
    ("Relic", "inlineMods"): "InlineModifier",
}

# 长字符串字段（数据行左对齐更易读）
LEFT_ALIGN_FIELDS = {
    "abilities", "effects", "onApply", "tick", "onEnter", "condition",
    "spawns", "mods", "tags", "grantAbilities", "reactions", "contextRules",
    "blockedByTags", "dependencies", "extraParams",
}

# 全部 11 张表的完整中文列标题（供 ## 行与 C# XML 注释共用）
FIELD_ZH = {
    "ActorProfile": {
        "id": "角色档案ID",
        "name": "显示名称",
        "kind": "角色类别",
        "faction": "所属阵营",
        "defaultControl": "默认控制",
        "movement": "允许移动",
        "combat": "参与战斗",
        "interaction": "允许交互",
        "presentationId": "表现资源ID",
        "battleTemplateId": "战斗模板ID",
        "aiStrategy": "AI策略",
        "walkSpeedMetersPerSecond": "探索移速(m/s)",
        "interactionKey": "交互内容键",
    },
    "Actor": {
        "id": "战斗模板ID",
        "name": "战斗名称",
        "maxHp": "生命上限",
        "maxEp": "能量上限",
        "attack": "物理攻击",
        "magicAttack": "魔法攻击",
        "defense": "物理防御",
        "magicDefense": "魔法防御",
        "speed": "速度",
        "movementMeters": "移动预算(m)",
        "attackRangeMeters": "攻击射程(m)",
        "radiusMeters": "占位半径(m)",
        "abilities": "已授予技能列表",
        "presentationId": "表现资源ID",
    },
    "Ability": {
        "id": "技能ID",
        "name": "技能名称",
        "targetKind": "目标形状",
        "relations": "目标关系掩码",
        "rangeMeters": "施法射程(m)",
        "radiusMeters": "范围半径(m)",
        "useActorAttackRange": "沿用普攻射程",
        "requiresLineOfSight": "需要视线",
        "requireWalkableGround": "地面须可行走",
        "recoveryAt": "恢复代价(AT)",
        "castAt": "吟唱时间(AT)",
        "delayed": "是否延迟落地",
        "epCost": "EP消耗",
        "effects": "纯行为效果列表",
        "presentationKey": "表现键",
        "baseValue": "基础数值",
        "scaleBp": "倍率(万分比)",
        "stacks": "施加层数",
        "extraParams": "扩展具名参数",
    },
    "Spawn": {
        "id": "出场ID",
        "actorId": "角色序号",
        "templateId": "战斗模板ID",
        "team": "参战队伍",
        "xMeters": "出生X(m)",
        "zMeters": "出生Z(m)",
        "hp": "初始HP",
        "ep": "初始EP",
        "readyAt": "初始就绪(AT)",
        "facingX": "朝向X",
        "facingZ": "朝向Z",
        "aiStrategy": "AI策略",
    },
    "Encounter": {
        "id": "遭遇ID",
        "rulesId": "战斗规则ID",
        "opening": "开场方式",
        "leaderActorId": "领队序号",
        "at": "起始刻度(AT)",
        "spawns": "出场单位列表",
        "runSeed": "随机种子",
        "encounterOrdinal": "遭遇场次号",
    },
    "BattleRules": {
        "id": "规则ID",
        "timelineMode": "时间线模式",
        "initialReadyBase": "初始就绪基数",
        "movementAtPerMeter": "移动代价(AT/m)",
        "defenseDamageDivisor": "防御减伤除数",
        "featureProfile": "特性配置档",
        "maxWaves": "最大波次",
        "maxWorkItems": "最大工作项",
        "maxReactionDepth": "最大反应深度",
    },
    "Modifier": {
        "id": "修改器ID",
        "attribute": "目标属性",
        "operation": "修改操作",
        "value": "数值",
        "dependencies": "依赖修改器列表",
        "unit": "数值单位",
        "metresValue": "米制数值(m)",
        "sourceAttribute": "派生源属性",
        "coefficientBp": "派生系数(万分比)",
        "priority": "排序优先级",
    },
    "Buff": {
        "id": "BuffID",
        "durationAt": "持续时长",
        "intervalAt": "周期跳间隔",
        "maxStacks": "最大层数",
        "mergeScope": "层池合并范围",
        "sourceRead": "来源属性读取",
        "mods": "引用修改器列表",
        "tags": "附带标签",
        "grantAbilities": "临时授予技能",
        "onApply": "施加时效果",
        "tick": "周期触发效果",
        "reactions": "关联反应规则",
        "contextRules": "关联上下文规则",
        "durationKind": "持续类型",
        "stackPolicy": "叠层策略",
        "exclusiveGroup": "互斥组",
        "priority": "互斥优先级",
        "tickCount": "周期总次数",
        "eventUses": "反应可用次数",
        "blockedByTags": "免疫阻止标签",
        "durationMode": "计时轨道",
        "durationSignal": "到期信号",
        "onApplyBaseValue": "施加基础值",
        "onApplyScaleBp": "施加倍率(万分比)",
        "onApplyStacks": "施加子层数",
        "tickBaseValue": "周期基础值",
        "tickScaleBp": "周期倍率(万分比)",
        "inlineMods": "内联属性修改",
        "inlineMods.attribute": "修改属性",
        "inlineMods.operation": "修改操作",
        "inlineMods.value": "修改数值",
        "inlineMods.unit": "数值单位",
    },
    "ContextRule": {
        "id": "上下文规则ID",
        "condition": "生效条件",
        "priority": "优先级",
        "damageBp": "伤害倍率(万分比)",
        "healBp": "治疗倍率(万分比)",
        "incoming": "作用于承伤方",
        "abilityId": "限定技能ID",
    },
    "ReactionRule": {
        "id": "反应规则ID",
        "eventKind": "触发事件类型",
        "condition": "触发条件",
        "probabilityBp": "触发概率(万分比)",
        "maximumCount": "最大触发次数",
        "cooldownAt": "冷却时长",
        "target": "效果目标",
        "effects": "纯行为效果列表",
        "allowChain": "允许链式触发",
        "priority": "优先级",
        "oncePerRoot": "同根行动限一次",
        "radiusMeters": "范围半径(m)",
        "baseValue": "基础数值",
        "scaleBp": "倍率(万分比)",
        "stacks": "施加层数",
        "cooldownMode": "冷却轨道",
        "cooldownSignal": "冷却信号",
    },
    "Relic": {
        "id": "遗物等级ID",
        "level": "等级",
        "mods": "引用修改器列表",
        "contextRules": "关联上下文规则",
        "reactions": "关联反应规则",
        "onEnter": "入场触发效果",
        "grantAbilities": "授予技能列表",
        "relicId": "遗物系列ID",
        "tags": "附带标签",
        "inlineMods": "内联属性修改",
        "inlineMods.attribute": "修改属性",
        "inlineMods.operation": "修改操作",
        "inlineMods.value": "修改数值",
        "inlineMods.unit": "数值单位",
    },
}

STYLES_XML = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
  <fonts count="6">
    <font>
      <sz val="10"/>
      <color rgb="FF1F1F1F"/>
      <name val="Microsoft YaHei"/>
    </font>
    <font>
      <sz val="10"/>
      <color rgb="FF006100"/>
      <name val="Microsoft YaHei"/>
    </font>
    <font>
      <sz val="10"/>
      <color rgb="FF9C0006"/>
      <name val="Microsoft YaHei"/>
    </font>
    <font>
      <sz val="10"/>
      <color rgb="FF1F1F1F"/>
      <name val="Microsoft YaHei"/>
    </font>
    <font>
      <b/>
      <sz val="10"/>
      <color rgb="FF006100"/>
      <name val="Microsoft YaHei"/>
    </font>
    <font>
      <b/>
      <sz val="10"/>
      <color rgb="FF9C0006"/>
      <name val="Microsoft YaHei"/>
    </font>
  </fonts>
  <fills count="4">
    <fill><patternFill patternType="none"/></fill>
    <fill><patternFill patternType="gray125"/></fill>
    <fill>
      <patternFill patternType="solid">
        <fgColor rgb="FFBCEBC1"/>
        <bgColor indexed="64"/>
      </patternFill>
    </fill>
    <fill>
      <patternFill patternType="solid">
        <fgColor rgb="FFFAC5CE"/>
        <bgColor indexed="64"/>
      </patternFill>
    </fill>
  </fills>
  <borders count="2">
    <border><left/><right/><top/><bottom/><diagonal/></border>
    <border>
      <left style="thin"><color rgb="FF595959"/></left>
      <right style="thin"><color rgb="FF595959"/></right>
      <top style="thin"><color rgb="FF595959"/></top>
      <bottom style="thin"><color rgb="FF595959"/></bottom>
      <diagonal/>
    </border>
  </borders>
  <cellStyleXfs count="1">
    <xf numFmtId="0" fontId="0" fillId="0" borderId="0"/>
  </cellStyleXfs>
  <cellXfs count="7">
    <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
    <xf numFmtId="0" fontId="1" fillId="2" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1">
      <alignment horizontal="center" vertical="center"/>
    </xf>
    <xf numFmtId="0" fontId="2" fillId="3" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1">
      <alignment horizontal="center" vertical="center"/>
    </xf>
    <xf numFmtId="0" fontId="3" fillId="0" borderId="0" xfId="0" applyFont="1" applyAlignment="1">
      <alignment horizontal="center" vertical="center"/>
    </xf>
    <xf numFmtId="0" fontId="3" fillId="0" borderId="0" xfId="0" applyFont="1" applyAlignment="1">
      <alignment horizontal="left" vertical="center"/>
    </xf>
    <xf numFmtId="0" fontId="4" fillId="2" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1">
      <alignment horizontal="center" vertical="center"/>
    </xf>
    <xf numFmtId="0" fontId="5" fillId="3" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1">
      <alignment horizontal="center" vertical="center"/>
    </xf>
  </cellXfs>
  <cellStyles count="1">
    <cellStyle name="Normal" xfId="0" builtinId="0"/>
  </cellStyles>
</styleSheet>
""".encode("utf-8")


def col_name(col_idx):
    text = ""
    while col_idx > 0:
        col_idx, rem = divmod(col_idx - 1, 26)
        text = chr(65 + rem) + text
    return text


def col_index(ref):
    letters = "".join(ch for ch in ref if ch.isalpha())
    idx = 0
    for ch in letters:
        idx = idx * 26 + (ord(ch) - 64)
    return idx


def visual_width(text):
    """估算单元格文本在 Excel 微软雅黑 10pt 下的显示列宽。"""
    s = str(text or "")
    width = 0.0
    for ch in s:
        if ord(ch) > 127:
            width += 2.05
        else:
            width += 1.12
    return width


def load_schema(schema_path):
    root = ET.parse(schema_path).getroot()
    beans = {}
    for bean in root.findall("bean"):
        beans[bean.attrib["name"]] = [(v.attrib["name"], v.attrib["type"]) for v in bean.findall("var")]
    tables = {}
    for tbl in root.findall("table"):
        tname = tbl.attrib["name"][2:]
        tables[tname] = (tbl.attrib["value"], tbl.attrib["input"])
    return root, beans, tables


def build_column_layout(table_name, beans, tables):
    """返回列布局：列表项为 (field, sub_field_or_None, display_type, scalar_type, parent_span)。"""
    bean_name, _ = tables[table_name]
    fields = beans[bean_name]
    has_sub_row = any((table_name, fname) in EXPANDED_LIST_FIELDS for fname, _ in fields)
    columns = []
    col_cursor = 2  # A 列为 ##var / ##type / ##group / ##
    merges = []
    for fname, ftype in fields:
        sub_bean = EXPANDED_LIST_FIELDS.get((table_name, fname))
        if sub_bean:
            sub_fields = beans[sub_bean]
            start_col = col_cursor
            end_col = col_cursor + len(sub_fields) - 1
            for idx, (sfname, sftype) in enumerate(sub_fields):
                columns.append({
                    "col": col_cursor,
                    "field": fname,
                    "sub_field": sfname,
                    "var_row1": f"*{fname}" if idx == 0 else "",
                    "var_row2": sfname,
                    "type_cell": ftype if idx == 0 else "",
                    "scalar_type": sftype,
                    "zh": FIELD_ZH.get(table_name, {}).get(f"{fname}.{sfname}", sfname),
                    "is_expanded": True,
                })
                col_cursor += 1
            merges.append((start_col, end_col))
        else:
            columns.append({
                "col": col_cursor,
                "field": fname,
                "sub_field": None,
                "var_row1": fname,
                "var_row2": "",
                "type_cell": ftype,
                "scalar_type": ftype,
                "zh": FIELD_ZH.get(table_name, {}).get(fname, fname),
                "is_expanded": False,
            })
            col_cursor += 1
    return columns, has_sub_row, merges


def first_sheet_member(zf):
    """通过 workbook.xml 与 workbook.xml.rels 解析首个工作表路径，避免硬编码 sheet1.xml。"""
    workbook = ET.fromstring(zf.read("xl/workbook.xml"))
    sheet = workbook.find(f"{{{SHEET_NS}}}sheets/{{{SHEET_NS}}}sheet")
    if sheet is None:
        raise ValueError("工作簿缺少 sheet 节点")
    rel_id = sheet.attrib[f"{{{REL_NS}}}id"]
    rels = ET.fromstring(zf.read("xl/_rels/workbook.xml.rels"))
    target = next(
        rel.attrib["Target"]
        for rel in rels.findall(f"{{{PKG_REL_NS}}}Relationship")
        if rel.attrib["Id"] == rel_id
    )
    target = target.lstrip("/")
    return target if target.startswith("xl/") else f"xl/{target}"


def read_existing_records(xlsx_path, table_name, beans, tables):
    """兼容读取旧 3 行表头或新 4/5 行多列展开表头的记录列表，保证数据无损转换。"""
    with zipfile.ZipFile(xlsx_path, "r") as zf:
        shared = []
        if "xl/sharedStrings.xml" in zf.namelist():
            sr = ET.fromstring(zf.read("xl/sharedStrings.xml"))
            for si in sr.findall(f"{{{SHEET_NS}}}si"):
                shared.append("".join(t.text or "" for t in si.iter(f"{{{SHEET_NS}}}t")))
        sh = ET.fromstring(zf.read(first_sheet_member(zf)))

    raw_rows = []
    for row in sh.findall(f".//{{{SHEET_NS}}}sheetData/{{{SHEET_NS}}}row"):
        rmap = {}
        for c in row.findall(f"{{{SHEET_NS}}}c"):
            ci = col_index(c.attrib["r"])
            t = c.attrib.get("t")
            if t == "s":
                v = shared[int(c.find(f"{{{SHEET_NS}}}v").text)]
            elif t == "inlineStr":
                isel = c.find(f"{{{SHEET_NS}}}is")
                v = "".join(x.text or "" for x in isel.iter(f"{{{SHEET_NS}}}t")) if isel is not None else ""
            elif t == "b":
                v = "true" if c.find(f"{{{SHEET_NS}}}v").text == "1" else "false"
            else:
                vel = c.find(f"{{{SHEET_NS}}}v")
                v = vel.text if vel is not None else ""
            rmap[ci] = v
        raw_rows.append(rmap)

    var_rows = [r for r in raw_rows if r.get(1, "") == "##var"]
    if not var_rows:
        raise ValueError(f"{xlsx_path} 缺少 ##var 行")
    primary_var = var_rows[0]
    sub_var = var_rows[1] if len(var_rows) > 1 else {}

    # 识别每个列对应的 (field, sub_field)
    col_map = {}
    active_star = None
    max_col = max((max(r.keys()) for r in var_rows if r), default=1)
    for c in range(2, max_col + 1):
        top = primary_var.get(c, "").strip()
        sub = sub_var.get(c, "").strip()
        if top.startswith("*"):
            active_star = top[1:]
            col_map[c] = (active_star, sub or None)
        elif top:
            active_star = None
            col_map[c] = (top, None)
        elif active_star and sub:
            col_map[c] = (active_star, sub)

    id_col = next(c for c, (f, sf) in col_map.items() if f == "id" and sf is None)
    bean_name, _ = tables[table_name]
    field_order = [f for f, _ in beans[bean_name]]

    records = []
    for rmap in raw_rows:
        marker = rmap.get(1, "")
        if marker.startswith("##"):
            continue
        rec_id = rmap.get(id_col, "")
        has_any = any(str(v) != "" for k, v in rmap.items() if k >= 2)
        if not has_any:
            continue
        if rec_id != "":
            rec = {f: "" for f in field_order}
            expanded_groups = {}
            for c, (f, sf) in col_map.items():
                val = rmap.get(c, "")
                if sf is None:
                    if (table_name, f) in EXPANDED_LIST_FIELDS:
                        # 旧格式：单单元格竖线分隔 -> 转为字典列表
                        sub_bean = EXPANDED_LIST_FIELDS[(table_name, f)]
                        sub_names = [sn for sn, _ in beans[sub_bean]]
                        items = []
                        if val:
                            for seg in str(val).split("|"):
                                parts = seg.split(",")
                                item = {sub_names[i]: (parts[i] if i < len(parts) else "") for i in range(len(sub_names))}
                                items.append(item)
                        rec[f] = items
                    else:
                        rec[f] = val
                else:
                    expanded_groups.setdefault(f, {})[sf] = val
            for f, item in expanded_groups.items():
                if any(str(v) != "" for v in item.values()):
                    rec[f] = [item]
                else:
                    rec[f] = []
            records.append(rec)
        else:
            # 多行子记录（追加到上一条记录的 *list 字段）
            if not records:
                continue
            prev = records[-1]
            expanded_groups = {}
            for c, (f, sf) in col_map.items():
                if sf is not None:
                    expanded_groups.setdefault(f, {})[sf] = rmap.get(c, "")
            for f, item in expanded_groups.items():
                if any(str(v) != "" for v in item.values()):
                    prev.setdefault(f, []).append(item)
    return records


def add_cell(row_el, col_idx, row_num, value, style_id, prefer_number=False):
    ref = f"{col_name(col_idx)}{row_num}"
    if value is None or value == "":
        ET.SubElement(row_el, f"{{{SHEET_NS}}}c", {"r": ref, "s": style_id})
        return
    if prefer_number and not isinstance(value, bool):
        text = str(value).strip()
        if re.fullmatch(r"-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?", text):
            cel = ET.SubElement(row_el, f"{{{SHEET_NS}}}c", {"r": ref, "s": style_id})
            vel = ET.SubElement(cel, f"{{{SHEET_NS}}}v")
            vel.text = text
            return
    cel = ET.SubElement(row_el, f"{{{SHEET_NS}}}c", {"r": ref, "t": "inlineStr", "s": style_id})
    isel = ET.SubElement(cel, f"{{{SHEET_NS}}}is")
    tel = ET.SubElement(isel, f"{{{SHEET_NS}}}t")
    if isinstance(value, bool):
        tel.text = "true" if value else "false"
    else:
        tel.text = str(value)


def write_styled_workbook(dst_path, table_name, records, beans, tables):
    """按参考图统一绿/粉多行表头样式写出标准 xlsx。"""
    columns, has_sub_row, merges = build_column_layout(table_name, beans, tables)
    total_cols = 1 + len(columns)
    header_rows = 5 if has_sub_row else 4

    # 展开数据行（支持 *list 多行子项），并记录每条主记录对应的首行号
    data_rows = []
    record_row_map = {}
    for rec in records:
        record_row_map[str(rec.get("id", ""))] = header_rows + 1 + len(data_rows)
        max_sub = 1
        for col in columns:
            if col["is_expanded"]:
                items = rec.get(col["field"], [])
                if isinstance(items, list) and len(items) > max_sub:
                    max_sub = len(items)
        for sub_idx in range(max_sub):
            row_cells = {}
            for col in columns:
                if col["is_expanded"]:
                    items = rec.get(col["field"], [])
                    if isinstance(items, list) and sub_idx < len(items):
                        row_cells[col["col"]] = items[sub_idx].get(col["sub_field"], "")
                    else:
                        row_cells[col["col"]] = ""
                else:
                    row_cells[col["col"]] = rec.get(col["field"], "") if sub_idx == 0 else ""
            data_rows.append(row_cells)

    # 计算自适应列宽
    col_widths = {1: 10.5}
    for col in columns:
        candidates = [col["var_row1"], col["var_row2"], col["zh"]]
        # 对非合并列考虑 type 宽度，合并列 type 跨多列平摊
        if not col["is_expanded"]:
            candidates.append(col["type_cell"])
        for row_cells in data_rows:
            candidates.append(row_cells.get(col["col"], ""))
        best = max((visual_width(x) for x in candidates), default=8.0) + 3.5
        col_widths[col["col"]] = round(max(10.0, min(42.0, best)), 2)

    ws = ET.Element(f"{{{SHEET_NS}}}worksheet")
    total_rows = header_rows + len(data_rows)
    ET.SubElement(ws, f"{{{SHEET_NS}}}dimension", {"ref": f"A1:{col_name(total_cols)}{total_rows}"})

    # 视图：开启网格线 + 冻结全部表头行与 A:B 列
    views = ET.SubElement(ws, f"{{{SHEET_NS}}}sheetViews")
    view = ET.SubElement(views, f"{{{SHEET_NS}}}sheetView", {
        "showGridLines": "1",
        "tabSelected": "1",
        "workbookViewId": "0",
    })
    ET.SubElement(view, f"{{{SHEET_NS}}}pane", {
        "xSplit": "2",
        "ySplit": str(header_rows),
        "topLeftCell": f"C{header_rows + 1}",
        "activePane": "bottomRight",
        "state": "frozen",
    })

    ET.SubElement(ws, f"{{{SHEET_NS}}}sheetFormatPr", {"defaultRowHeight": "21"})

    cols_el = ET.SubElement(ws, f"{{{SHEET_NS}}}cols")
    for ci in range(1, total_cols + 1):
        ET.SubElement(cols_el, f"{{{SHEET_NS}}}col", {
            "min": str(ci),
            "max": str(ci),
            "width": str(col_widths[ci]),
            "customWidth": "1",
        })

    sdata = ET.SubElement(ws, f"{{{SHEET_NS}}}sheetData")

    def make_row(rnum, height):
        return ET.SubElement(sdata, f"{{{SHEET_NS}}}row", {
            "r": str(rnum),
            "ht": str(height),
            "customHeight": "1",
        })

    r = 1
    # Row 1: ##var (绿)
    r_var1 = make_row(r, 22)
    add_cell(r_var1, 1, r, "##var", STYLE_HEADER_GREEN_MARKER)
    for col in columns:
        add_cell(r_var1, col["col"], r, col["var_row1"], STYLE_HEADER_GREEN)
    r += 1

    # Row 2 (optional): ##var sub-fields (绿)
    if has_sub_row:
        r_var2 = make_row(r, 22)
        add_cell(r_var2, 1, r, "##var", STYLE_HEADER_GREEN_MARKER)
        for col in columns:
            add_cell(r_var2, col["col"], r, col["var_row2"], STYLE_HEADER_GREEN)
        r += 1

    # Row type: ##type (粉)
    type_row_num = r
    r_type = make_row(r, 22)
    add_cell(r_type, 1, r, "##type", STYLE_HEADER_PINK_MARKER)
    for col in columns:
        add_cell(r_type, col["col"], r, col["type_cell"], STYLE_HEADER_PINK)
    r += 1

    # Row group: ##group (粉)
    r_group = make_row(r, 20)
    add_cell(r_group, 1, r, "##group", STYLE_HEADER_PINK_MARKER)
    for col in columns:
        add_cell(r_group, col["col"], r, "", STYLE_HEADER_PINK)
    r += 1

    # Row ##: 中文列标题 (绿)
    r_zh = make_row(r, 24)
    add_cell(r_zh, 1, r, "##", STYLE_HEADER_GREEN_MARKER)
    for col in columns:
        add_cell(r_zh, col["col"], r, col["zh"], STYLE_HEADER_GREEN)
    r += 1

    # 数据行：纯白底 + 清晰对齐
    numeric_types = {"int", "long", "double", "float"}
    for row_cells in data_rows:
        r_data = make_row(r, 21)
        add_cell(r_data, 1, r, "", STYLE_DATA_CENTER)
        for col in columns:
            val = row_cells.get(col["col"], "")
            is_left = col["field"] in LEFT_ALIGN_FIELDS and len(str(val)) > 18
            style_id = STYLE_DATA_LEFT if is_left else STYLE_DATA_CENTER
            is_num = col["scalar_type"].split("#", 1)[0] in numeric_types
            add_cell(r_data, col["col"], r, val, style_id, prefer_number=is_num)
        r += 1

    # 合并单元格（*list 父字段在 Row 1 和 ##type 行横向合并）
    if merges:
        mc_el = ET.SubElement(ws, f"{{{SHEET_NS}}}mergeCells", {"count": str(len(merges) * 2)})
        for start_c, end_c in merges:
            ET.SubElement(mc_el, f"{{{SHEET_NS}}}mergeCell", {"ref": f"{col_name(start_c)}1:{col_name(end_c)}1"})
            ET.SubElement(mc_el, f"{{{SHEET_NS}}}mergeCell", {"ref": f"{col_name(start_c)}{type_row_num}:{col_name(end_c)}{type_row_num}"})

    sheet_bytes = ET.tostring(ws, encoding="utf-8", xml_declaration=True)
    content_types = (
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
        f'<Types xmlns="{CT_NS}">'
        '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>'
        '<Default Extension="xml" ContentType="application/xml"/>'
        '<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>'
        '<Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>'
        '<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>'
        '</Types>'
    ).encode("utf-8")
    root_rels = (
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
        f'<Relationships xmlns="{PKG_REL_NS}">'
        '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>'
        '</Relationships>'
    ).encode("utf-8")
    workbook_xml = (
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
        f'<workbook xmlns="{SHEET_NS}" xmlns:r="{REL_NS}">'
        f'<sheets><sheet name="{table_name}" sheetId="1" r:id="rId1"/></sheets>'
        '</workbook>'
    ).encode("utf-8")
    wb_rels = (
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
        f'<Relationships xmlns="{PKG_REL_NS}">'
        '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>'
        '<Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>'
        '</Relationships>'
    ).encode("utf-8")

    dst_path.parent.mkdir(parents=True, exist_ok=True)
    tmp_path = dst_path.with_name(f".{dst_path.name}.tmp.{os.getpid()}")
    try:
        with zipfile.ZipFile(tmp_path, "w", zipfile.ZIP_DEFLATED) as zout:
            zout.writestr("[Content_Types].xml", content_types)
            zout.writestr("_rels/.rels", root_rels)
            zout.writestr("xl/workbook.xml", workbook_xml)
            zout.writestr("xl/_rels/workbook.xml.rels", wb_rels)
            zout.writestr("xl/styles.xml", STYLES_XML)
            zout.writestr("xl/worksheets/sheet1.xml", sheet_bytes)
        os.replace(tmp_path, dst_path)
    except Exception:
        if tmp_path.exists():
            tmp_path.unlink()
        raise

    return header_rows, columns, record_row_map


def format_all_workbooks(data_dir, schema_path):
    _, beans, tables = load_schema(schema_path)
    for table_name, (_, filename) in sorted(tables.items()):
        path = data_dir / filename
        records = read_existing_records(path, table_name, beans, tables)
        header_rows, cols, _ = write_styled_workbook(path, table_name, records, beans, tables)
        print(f"Formatted {filename} ({table_name}): {len(records)} rows, {len(cols)} cols, {header_rows} header rows")


def rebuild_fixtures(data_dir, schema_path, fixtures_dir):
    _, beans, tables = load_schema(schema_path)

    def bad(cid, stage, code, table, record, field, edit_field, value):
        return {
            "id": cid, "stage": stage, "code": code, "table": table, "record": record,
            "field": field, "edits": [[table, record, edit_field, value]],
        }

    cases = [
        bad("missing-ability", "Structure", "MissingReference", "Actor", "hero.mage", "abilities[1]", "abilities", "attack,missing.ability"),
        bad("missing-buff", "Structure", "MissingReference", "Ability", "burn", "effects[0].buffId", "effects", "ApplyBuff,missing.buff"),
        bad("empty-template", "Structure", "MissingReference", "Spawn", "demo.h02", "templateId", "templateId", ""),
        bad("unknown-effect", "Structure", "UnknownBean", "Ability", "bolt", "effects[0].$type", "effects", "ScriptEffect"),
        bad("effect-shape", "Structure", "InvalidBeanShape", "Ability", "bolt", "effects[0]", "effects", "DirectDamage,10,20"),
        bad("effect-scalar", "Structure", "InvalidScalar", "Ability", "bolt", "baseValue", "baseValue", "not-an-int"),
        bad("integer-overflow", "Structure", "InvalidScalar", "Actor", "hero.front", "attack", "attack", 2147483648),
        bad("invalid-enum", "Structure", "InvalidEnum", "Ability", "bolt", "targetKind", "targetKind", "NoSuchTarget"),
        bad("negative-buff-interval", "Adapter", "InvalidAt", "Buff", "sample.burn", "intervalAt", "intervalAt", -1),
        bad("invalid-probability", "Adapter", "InvalidBasisPoints", "ReactionRule", "sample.crit.burn", "probabilityBp", "probabilityBp", 10001),
        bad("invalid-condition-bp", "Adapter", "InvalidBasisPoints", "ReactionRule", "sample.heal.on.hit", "condition.thresholdBp", "condition", "ResourceThreshold,Hp,-1,Owner,After"),
        bad("unknown-condition", "Structure", "UnknownBean", "ContextRule", "sample.burn.multiplier", "condition.children[1].$type", "condition", "All,Always,ScriptCondition,}"),
        bad("condition-shape", "Structure", "InvalidBeanShape", "ContextRule", "sample.burn.multiplier", "condition.children", "condition", "All,Always"),
        bad("condition-scalar", "Structure", "InvalidScalar", "ContextRule", "sample.burn.multiplier", "condition.children[0].thresholdBp", "condition", "All,ResourceThreshold,Hp,not-an-int,Target,Before,}"),
        bad("missing-modifier", "Structure", "MissingReference", "Buff", "sample.fury", "mods[0]", "mods", "missing.modifier"),
        bad("shared-layer-pool", "Adapter", "UnsupportedMergeScope", "Buff", "sample.fury", "mergeScope", "mergeScope", "SharedAcrossSources"),
        bad("unsupported-condition", "Adapter", "UnsupportedCondition", "ContextRule", "sample.burn.multiplier", "condition.$type", "condition", "EventAmount,1"),
        bad("unsupported-any", "Adapter", "UnsupportedCondition", "ContextRule", "sample.burn.multiplier", "condition.$type", "condition", "Any,Always,HasTag,burning,Target,Before,}"),
        bad("unsupported-not", "Adapter", "UnsupportedCondition", "ContextRule", "sample.burn.multiplier", "condition.$type", "condition", "Not,Always"),
        bad("unsupported-relic-entry", "Adapter", "UnsupportedRelicOnEnter", "Relic", "ember.charm.1", "onEnter", "onEnter", "DirectDamage"),
        bad("unsupported-heal-context", "Adapter", "UnsupportedContextRule", "ContextRule", "sample.burn.multiplier", "healBp", "healBp", 15000),
        bad("invalid-unit", "Adapter", "InvalidUnit", "Modifier", "movement.flat.1m", "unit", "unit", "Integer"),
        {
            "id": "dependency-cycle", "stage": "Adapter", "code": "DependencyCycle",
            "table": "Modifier", "record": "attack.flat.10", "field": "sourceAttribute",
            "edits": [
                ["Modifier", "attack.flat.10", "unit", "Derived"],
                ["Modifier", "attack.flat.10", "value", 0],
                ["Modifier", "attack.flat.10", "sourceAttribute", "Defense"],
                ["Modifier", "attack.flat.10", "coefficientBp", 10000],
            ],
        },
        {
            "id": "condition-all", "success": True,
            "edits": [["ContextRule", "sample.burn.multiplier", "condition", "All,HasTag,burning,Target,Before,ResourceThreshold,Hp,10000,Target,Before,}"]],
        },
        {
            "id": "designer-copy", "success": True,
            "copy": ["Ability", "bolt", "bolt.designer"],
            "edits": [
                ["Ability", "bolt.designer", "name", "设计师复制直伤弹"],
                ["Ability", "bolt.designer", "baseValue", 13],
                ["Actor", "hero.mage", "abilities", "attack,defend,wait,fireball,bolt,heal,poison,fury,burn,vigor,bolt.designer"],
            ],
        },
        bad("missing-remove-buff", "Structure", "MissingReference", "Ability", "remove.fury", "effects[0].buffId", "effects", 'RemoveBuff,missing.buff,"",""'),
        bad("empty-remove-selector", "Adapter", "InvalidBuffSelector", "Ability", "remove.fury", "effects[0]", "effects", 'RemoveBuff,"","",""'),
        bad("remove-buff-shape", "Structure", "InvalidBeanShape", "Ability", "remove.fury", "effects[0]", "effects", "RemoveBuff,sample.fury"),
        {
            "id": "remove-buff-sources", "success": True,
            "copy": ["Ability", "fury", "fury.second"],
            "edits": [["Actor", "hero.mage", "abilities", "attack,defend,wait,fireball,bolt,heal,poison,fury,burn,vigor,remove.fury,remove.empowered,remove.fury.source,fury.second"]],
        },
        {
            "id": "remove-buff-source-only", "success": True,
            "copy": ["Ability", "fury", "fury.second"],
            "edits": [
                ["Actor", "hero.mage", "abilities", "attack,defend,wait,fireball,bolt,heal,poison,fury,burn,vigor,remove.fury,remove.empowered,remove.fury.source,fury.second"],
                ["Ability", "remove.fury.source", "effects", 'RemoveBuff,"","",0:1:24:fury'],
            ],
        },
        bad("unsupported-effect", "Adapter", "UnsupportedEffectKind", "Ability", "bolt", "effects[0].$type", "effects", "UnsupportedEffect,script"),
    ]

    for item in cases:
        dest = fixtures_dir / item["id"]
        if dest.exists():
            shutil.rmtree(dest)
        dest.mkdir(parents=True, exist_ok=True)
        touched_tables = list(dict.fromkeys([e[0] for e in item["edits"]] + ([item["copy"][0]] if item.get("copy") else [])))
        for tname in touched_tables:
            _, filename = tables[tname]
            records = read_existing_records(data_dir / filename, tname, beans, tables)
            if item.get("copy") and item["copy"][0] == tname:
                src_id, new_id = item["copy"][1], item["copy"][2]
                src_rec = next(r for r in records if str(r["id"]) == src_id)
                cloned = {k: (list(v) if isinstance(v, list) else v) for k, v in src_rec.items()}
                cloned["id"] = new_id
                records.append(cloned)
            for etable, rec_id, field, val in item["edits"]:
                if etable != tname:
                    continue
                target = next(r for r in records if str(r["id"]) == rec_id)
                target[field] = val
            header_rows, cols, record_row_map = write_styled_workbook(dest / filename, tname, records, beans, tables)
            if item.get("table") == tname:
                root_field = re.split(r"[.\[]", item["field"], maxsplit=1)[0]
                row_num = record_row_map[str(item["record"])]
                col_entry = next(c for c in cols if c["field"] == root_field)
                item["cell"] = f"{col_name(col_entry['col'])}{row_num}"

    (fixtures_dir / "cases.json").write_text(json.dumps(cases, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(f"Rebuilt {len(cases)} styled fixtures OK")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--format-all", action="store_true", help="统一美化 Content/Battle/Data 下全部 11 张配置表")
    parser.add_argument("--rebuild-fixtures", action="store_true", help="同步以统一样式重建 Tools/BattleContent/Fixtures")
    parser.add_argument("--data", type=Path, default=ROOT / "Content/Battle/Data")
    parser.add_argument("--schema", type=Path, default=ROOT / "Content/Battle/Schemas/battle.xml")
    parser.add_argument("--fixtures", type=Path, default=ROOT / "Tools/BattleContent/Fixtures")
    args = parser.parse_args()
    if args.format_all:
        format_all_workbooks(args.data, args.schema)
    if args.rebuild_fixtures:
        rebuild_fixtures(args.data, args.schema, args.fixtures)
    if not args.format_all and not args.rebuild_fixtures:
        parser.print_help()
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
