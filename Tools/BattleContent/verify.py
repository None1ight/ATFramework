#!/usr/bin/env python3
"""实际重导、破坏性输入拒绝与设计师复制记录验证；只在独占目录内写临时输入。"""

import argparse
import csv
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import xml.etree.ElementTree as ET

from export import ROOT, digest, files_digest, write_json


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--only", help="仅执行一个已保存的 xlsx fixture")
    options = parser.parse_args()
    tool_root = ROOT / "Tools/BattleContent"
    results = tool_root / "Results"
    cache = tool_root / ".cache/verify"
    cache.mkdir(parents=True, exist_ok=True)
    reports = []
    commands = []
    source_before = files_digest(ROOT / "Content/Battle/Data", "*.xlsx")
    schema = ET.parse(ROOT / "Content/Battle/Schemas/battle.xml").getroot()
    workbooks = {table.attrib["name"][2:]: table.attrib["input"] for table in schema.findall("table")}
    dotnet = os.environ.get("BATTLE_CONTENT_DOTNET", "dotnet")

    def invoke(command):
        completed = subprocess.run(command, cwd=ROOT, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        commands.append({"Arguments": command, "ExitCode": completed.returncode})
        (cache / "last-command.log").write_text(completed.stdout, encoding="utf-8")
        return completed

    def export(input_path, destination, name):
        report = results / "exports" / (name + ".json")
        completed = invoke([str(tool_root / "export.sh"), "--input", str(input_path), "--output", str(destination), "--result", str(report)])
        value = json.loads(report.read_text(encoding="utf-8"))
        return completed, value

    def require(condition, message):
        if not condition:
            raise AssertionError(message)

    def check(name, action):
        try:
            detail = action()
            reports.append({"Id": name, "Passed": True, "Detail": detail})
            print("PASS " + name, flush=True)
        except (AssertionError, OSError, ValueError) as error:
            reports.append({"Id": name, "Passed": False, "Detail": str(error)})
            print("FAIL " + name + " " + str(error), flush=True)

    published = cache / "Published"

    def repeat_export():
        first, first_result = export(ROOT / "Content/Battle", published, "repeat-first")
        require(first.returncode == 0, first.stdout[-3000:])
        before = files_digest(published)
        before_meta = {path.relative_to(published).as_posix(): digest(path) for path in published.rglob("*.meta")}
        second, second_result = export(ROOT / "Content/Battle", published, "repeat-second")
        require(second.returncode == 0, second.stdout[-3000:])
        require(first_result["ContentHash"] == second_result["ContentHash"], "内容身份变化")
        require(before == files_digest(published), "相同输入输出文件 SHA256 不一致")
        require(before_meta == {path.relative_to(published).as_posix(): digest(path) for path in published.rglob("*.meta")}, "GUID 变化")
        return {"ContentHash": second_result["ContentHash"], "Files": before, "StableMetaCount": len(before_meta)}

    if not options.only:
        check("T-C04/RepeatExport", repeat_export)

    fixtures = json.loads((tool_root / "Fixtures/cases.json").read_text(encoding="utf-8"))
    for fixture in fixtures:
        if options.only and options.only != fixture["id"]:
            continue

        def fixture_case(item=fixture):
            input_path = cache / item["id"] / "Input"
            if input_path.exists():
                shutil.rmtree(input_path)
            shutil.copytree(ROOT / "Content/Battle", input_path)
            for workbook in (tool_root / "Fixtures" / item["id"]).glob("*.xlsx"):
                shutil.copyfile(workbook, input_path / "Data" / workbook.name)
            inputs = files_digest(input_path)
            old_output = files_digest(published) if published.exists() else {}
            old_meta = {path.relative_to(published).as_posix(): digest(path) for path in published.rglob("*.meta")}
            destination = cache / item["id"] / "Generated" if item.get("success") else published
            completed, value = export(input_path, destination, item["id"])
            require(inputs == files_digest(input_path), "导出修改了输入 xlsx/schema")
            if item.get("success"):
                require(completed.returncode == 0 and value["Success"], completed.stdout[-3000:])
                if item["id"] == "designer-copy":
                    smoke = results / "designer-copy.json"
                    smoke.unlink(missing_ok=True)
                    command = [dotnet, "run", "--configuration", "Release", "--project",
                               str(ROOT / "Tests/Standalone/Battle.Content.Tests/Battle.Content.Tests.csproj"),
                               "--property:BattleGeneratedDirectory=" + str(destination),
                               "--property:BattleContentBuildRoot=" + str(cache / "designer-build"),
                               "--", "smoke", str(destination), str(smoke), "bolt.designer", "13"]
                    result = invoke(command)
                    require(result.returncode == 0, result.stdout[-3000:] + (smoke.read_text(encoding="utf-8") if smoke.exists() else ""))
                    return json.loads(smoke.read_text(encoding="utf-8"))
                if item["id"] == "condition-all":
                    smoke = results / "conditions.json"
                    smoke.unlink(missing_ok=True)
                    result = invoke([dotnet, "run", "--configuration", "Release", "--project",
                                     str(ROOT / "Tests/Standalone/Battle.Content.Tests/Battle.Content.Tests.csproj"),
                                     "--property:BattleGeneratedDirectory=" + str(destination),
                                     "--property:BattleContentBuildRoot=" + str(cache / "conditions-build"),
                                     "--", "conditions", str(destination), str(smoke)])
                    require(result.returncode == 0, result.stdout[-3000:])
                    return json.loads(smoke.read_text(encoding="utf-8"))
                if item["id"] in ("remove-buff-sources", "remove-buff-source-only"):
                    smoke = results / (item["id"] + ".json")
                    result = invoke([dotnet, "run", "--configuration", "Release", "--project",
                                     str(ROOT / "Tests/Standalone/Battle.Content.Tests/Battle.Content.Tests.csproj"),
                                     "--property:BattleGeneratedDirectory=" + str(destination),
                                     "--property:BattleContentBuildRoot=" + str(cache / (item["id"] + "-build")),
                                     "--", "remove-buff", str(destination), str(smoke)])
                    require(result.returncode == 0, result.stdout[-3000:] + (smoke.read_text(encoding="utf-8") if smoke.exists() else ""))
                    return json.loads(smoke.read_text(encoding="utf-8"))
                return value
            require(completed.returncode != 0 and not value["Success"], "错误输入被接纳")
            require(value.get("Stage") == item["stage"], json.dumps(value, ensure_ascii=False))
            match = next((diagnostic for diagnostic in value["Diagnostics"] if diagnostic["Code"] == item["code"]
                          and diagnostic["Table"] == item["table"] and diagnostic["RecordId"] == item["record"]
                          and diagnostic["FieldPath"] == item["field"]), None)
            require(match is not None, json.dumps(value, ensure_ascii=False))
            require(match["Cell"] == item["cell"], "错误单元格: " + json.dumps(match, ensure_ascii=False))
            require(match["Workbook"] == "Data/" + workbooks[item["table"]], "缺来源文件")
            require(match["Worksheet"] == item["table"] and len(match["ReferenceChain"]) > 0, "缺工作表/引用链")
            if item["id"] == "dependency-cycle":
                require(len(match["ReferenceChain"]) >= 3, "未展示完整环路")
            require(old_output == files_digest(published), "失败覆盖了旧输出")
            require(old_meta == {path.relative_to(published).as_posix(): digest(path) for path in published.rglob("*.meta")}, "失败修改了 GUID")
            return match

        check("U01/DesignerCopy" if fixture["id"] == "designer-copy" else "EXPORT/" + fixture["id"], fixture_case)

    if not options.only:
        def resources():
            completed, value = export(ROOT / "Content/Battle", ROOT / "Assets/unPack/Script/BattleContent/Generated", "production")
            require(completed.returncode == 0, completed.stdout[-3000:])
            generated = ROOT / "Assets/unPack/Script/BattleContent/Generated"
            require(files_digest(generated / "Bin", "*.bytes") == files_digest(generated / "Resources/BattleContent", "*.bytes"), "Resources 与二进制版本不匹配")
            require(len(list((generated / "Resources/BattleContent").glob("*.bytes"))) == 13, "Resources 缺少表或身份")
            return value

        check("CONTENT/ProductionResources", resources)

        def standalone():
            result = invoke([dotnet, "run", "--configuration", "Release", "--project",
                             str(ROOT / "Tests/Standalone/Battle.Content.Tests/Battle.Content.Tests.csproj"),
                             "--", "test", str(ROOT / "Assets/unPack/Script/BattleContent/Generated"), str(results / "content-tests.json")])
            require(result.returncode == 0, result.stdout[-3000:])
            return json.loads((results / "content-tests.json").read_text(encoding="utf-8"))

        check("CONTENT/Standalone", standalone)

        def style():
            scope = cache / "luban-style-scope.json"
            write_json(scope, {"directories": ["Assets/unPack/Script/BattleContent/Luban"], "files": [], "exclude": []})
            artifacts = cache / "style-build"
            built = invoke([dotnet, "build", str(ROOT / "Tools/CodeStyle/CodeStyle.csproj"), "--nologo",
                            "--configuration", "Release", "--artifacts-path", str(artifacts)])
            require(built.returncode == 0, built.stdout[-3000:])
            report = results / "style-check.json"
            checked = invoke([dotnet, str(artifacts / "bin/CodeStyle/release/CodeStyle.dll"),
                              "check", str(ROOT), "--scope", str(scope), "--json", str(report)])
            require(checked.returncode == 0, checked.stdout[-3000:])
            value = json.loads(report.read_text(encoding="utf-8"))
            require(value["fileCount"] == 7 and not value["diagnostics"], "自有适配器风格检查不通过")
            return {"FileCount": value["fileCount"], "Problems": len(value["diagnostics"])}

        check("CONTENT/AdapterStyle", style)
    check("T-C04/SourceUnchanged", lambda: require(source_before == files_digest(ROOT / "Content/Battle/Data", "*.xlsx"), "权威 Excel 被修改"))
    failed = sum(not item["Passed"] for item in reports)
    output = results / ("verify-" + options.only + ".json" if options.only else "verification.json")
    write_json(output, {"Success": failed == 0, "Discovered": len(reports), "Executed": len(reports), "Failed": failed,
                        "Cases": reports, "Commands": commands, "SourceWorkbooks": source_before})
    with output.with_suffix(".csv").open("w", encoding="utf-8", newline="") as target:
        writer = csv.writer(target)
        writer.writerow(["Id", "Passed", "Detail"])
        for item in reports:
            writer.writerow([item["Id"], item["Passed"], json.dumps(item["Detail"], ensure_ascii=False, sort_keys=True)])
    print(f"{len(reports) - failed}/{len(reports)} passed; {output}", flush=True)
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
