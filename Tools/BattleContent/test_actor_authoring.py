"""在临时内容源验证工作台写表与真实导表，不修改正式设计师数据。"""

import copy
import errno
import io
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest import mock
import xml.etree.ElementTree as ET
import zipfile

import actor_authoring as bridge


class ActorAuthoringTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="actor-authoring-test-")
        self.root = Path(self.temporary.name)
        self.input = self.root / "Input"
        shutil.copytree(bridge.ROOT / "Content/Battle", self.input)
        self.original = bridge.snapshot(self.input)

    def tearDown(self):
        self.temporary.cleanup()

    def request(self):
        return {"revision": self.original["revision"], "profiles": copy.deepcopy(self.original["profiles"])}

    def save_cli(self, request):
        with mock.patch.object(bridge, "ROOT", self.root), \
                mock.patch.object(sys, "argv", [bridge.__file__, "save", "--input", str(self.input)]), \
                mock.patch.object(sys, "stdin", io.StringIO(json.dumps(request))), \
                mock.patch.object(sys, "stdout", new_callable=io.StringIO) as output:
            exit_code = bridge.main()
        return exit_code, json.loads(output.getvalue())

    def rewrite_sheet(self, transform):
        source = self.input / bridge.ACTOR_WORKBOOK_REL
        with zipfile.ZipFile(source) as workbook:
            member = bridge.first_sheet_member(workbook)
            sheet = ET.fromstring(workbook.read(member))
            transform(sheet)
            entries = [(entry, ET.tostring(sheet, encoding="utf-8", xml_declaration=True)
                        if entry.filename == member else workbook.read(entry.filename))
                       for entry in workbook.infolist()]
        with zipfile.ZipFile(source, "w") as workbook:
            for entry, content in entries:
                workbook.writestr(entry, content)

    def test_reordered_and_sparse_columns_follow_var_header(self):
        def reorder(sheet):
            for row in sheet.find("s:sheetData", bridge.NS):
                for cell in row:
                    address = cell.attrib["r"]
                    column = bridge.battle_export.cell_column(address)
                    column = {2: 30, 3: 28, 10: 3}.get(column, column)
                    row_number = "".join(char for char in address if char.isdigit())
                    cell.attrib["r"] = bridge.column_name(column) + row_number
                row[:] = sorted(row, key=lambda cell: bridge.battle_export.cell_column(cell.attrib["r"]))

        self.rewrite_sheet(reorder)
        before = bridge.snapshot(self.input)
        self.assertEqual(self.original["profiles"], before["profiles"])
        request = {"revision": before["revision"], "profiles": copy.deepcopy(before["profiles"])}
        request["profiles"][0].update(name="按表头保存", presentationId="H02", walkSpeedMetersPerSecond=2.125)
        after = bridge.save(self.input, request)
        self.assertEqual(request["profiles"], after["profiles"])
        unused_sheet, rows = bridge.battle_export.read_sheet(self.input / bridge.ACTOR_WORKBOOK_REL)
        self.assertEqual("id", rows[0][30][1])
        self.assertEqual("name", rows[0][28][1])
        self.assertEqual("presentationId", rows[0][3][1])

    def test_invalid_var_header_preserves_original(self):
        def duplicate_field(sheet):
            headers = sheet.find("s:sheetData/s:row", bridge.NS)
            headers[2].find("s:is/s:t", bridge.NS).text = "id"

        self.rewrite_sheet(duplicate_field)
        source = self.input / bridge.ACTOR_WORKBOOK_REL
        before = source.read_bytes()
        request = self.request()
        request["revision"] = bridge.source_revision(self.input)
        with self.assertRaises(bridge.AuthoringFailure) as error:
            bridge.save(self.input, request)
        self.assertEqual("InvalidFields", error.exception.diagnostic["Code"])
        self.assertEqual(before, source.read_bytes())
        self.assertEqual([], list(self.root.glob(".actor-save-*")))

    def test_roundtrip_verifies_each_field_before_exchange(self):
        source = self.input / bridge.ACTOR_WORKBOOK_REL
        before = source.read_bytes()
        original_writer = bridge.write_profiles
        for field in bridge.PROFILE_SHEET_FIELDS:
            with self.subTest(field=field):
                def corrupt(source_file, candidate, profiles):
                    changed = copy.deepcopy(profiles)
                    if field in bridge.BOOLEAN_FIELDS:
                        changed[0][field] = not changed[0][field]
                    elif field == "walkSpeedMetersPerSecond":
                        changed[0][field] += 0.125
                    else:
                        changed[0][field] += ".changed"
                    original_writer(source_file, candidate, changed)

                with mock.patch.object(bridge, "write_profiles", side_effect=corrupt), \
                        mock.patch.object(bridge, "atomic_exchange") as exchange:
                    with self.assertRaises(bridge.AuthoringFailure) as error:
                        bridge.save(self.input, self.request())
                self.assertEqual("WriteVerification", error.exception.diagnostic["Code"])
                self.assertEqual(field, error.exception.diagnostic["FieldPath"])
                exchange.assert_not_called()
                self.assertEqual(before, source.read_bytes())
                self.assertEqual([], list(self.root.glob(".actor-save-*")))

    def test_normal_save_retains_exact_displaced_bytes_and_reports_path(self):
        source = self.input / bridge.ACTOR_WORKBOOK_REL
        before = source.read_bytes()
        request = self.request()
        request["profiles"][0]["name"] = "正常保存"
        exit_code, result = self.save_cli(request)
        self.assertEqual(0, exit_code, result)
        self.assertTrue(result["success"])
        self.assertEqual(request["profiles"], result["profiles"])
        displaced = Path(result["displacedPath"])
        self.assertTrue(displaced.is_absolute())
        self.assertEqual(before, displaced.read_bytes())
        self.assertFalse(displaced.is_relative_to(self.input))

    def test_external_replacement_after_final_check_returns_conflict_and_retains_bytes(self):
        source = self.input / bridge.ACTOR_WORKBOOK_REL
        request = self.request()
        request["profiles"][0]["name"] = "工作台草稿"
        external_profiles = copy.deepcopy(self.original["profiles"])
        external_profiles[0]["name"] = "Excel并发保存"
        external = self.root / "external.xlsx"
        bridge.write_profiles(source, external, external_profiles)
        external_bytes = external.read_bytes()
        original_exchange = bridge.atomic_exchange

        def replace_then_exchange(candidate, target):
            os.replace(external, target)
            original_exchange(candidate, target)

        with mock.patch.object(bridge, "atomic_exchange", side_effect=replace_then_exchange):
            exit_code, result = self.save_cli(request)
        self.assertEqual(1, exit_code)
        self.assertFalse(result["success"])
        self.assertEqual("SourceConflict", result["diagnostics"][0]["Code"])
        displaced = Path(result["recoveryPaths"][0])
        self.assertIn(str(displaced), result["message"])
        self.assertEqual(external_bytes, displaced.read_bytes())
        self.assertEqual(request["profiles"], bridge.read_profiles(source))

    def test_replacement_during_capture_cannot_change_expected_baseline(self):
        source = self.input / bridge.ACTOR_WORKBOOK_REL
        external_profiles = copy.deepcopy(self.original["profiles"])
        external_profiles[0]["name"] = "捕获期间的外部保存"
        external = self.root / "external.xlsx"
        bridge.write_profiles(source, external, external_profiles)
        external_bytes = external.read_bytes()
        original_state = bridge.source_state

        def capture_then_replace(input_root):
            state = original_state(input_root)
            os.replace(external, source)
            return state

        with mock.patch.object(bridge, "source_state", side_effect=capture_then_replace), \
                mock.patch.object(bridge, "atomic_exchange") as exchange:
            with self.assertRaises(bridge.AuthoringFailure) as error:
                bridge.save(self.input, self.request())
        self.assertEqual("SourceConflict", error.exception.diagnostic["Code"])
        self.assertEqual(external_bytes, source.read_bytes())
        self.assertEqual([], list(self.root.glob(".actor-save-*")))
        exchange.assert_not_called()

    def test_conflict_does_not_rollback_over_a_later_external_save(self):
        source = self.input / bridge.ACTOR_WORKBOOK_REL
        external_profiles = copy.deepcopy(self.original["profiles"])
        external_profiles[0]["name"] = "交换前的外部保存"
        external = self.root / "external.xlsx"
        bridge.write_profiles(source, external, external_profiles)
        external_bytes = external.read_bytes()
        later_profiles = copy.deepcopy(external_profiles)
        later_profiles[0]["name"] = "交换后的外部保存"
        later = self.root / "later.xlsx"
        bridge.write_profiles(source, later, later_profiles)
        later_bytes = later.read_bytes()
        original_exchange = bridge.atomic_exchange

        def concurrent_saves(candidate, target):
            os.replace(external, target)
            original_exchange(candidate, target)
            os.replace(later, target)

        with mock.patch.object(bridge, "atomic_exchange", side_effect=concurrent_saves):
            with self.assertRaises(bridge.AuthoringFailure) as error:
                bridge.save(self.input, self.request())
        self.assertEqual("SourceConflict", error.exception.diagnostic["Code"])
        self.assertEqual(external_bytes, Path(error.exception.recovery_paths[0]).read_bytes())
        self.assertEqual(later_bytes, source.read_bytes())

    def test_exchange_failure_preserves_source_without_replace_fallback(self):
        source = self.input / bridge.ACTOR_WORKBOOK_REL
        before = source.read_bytes()
        for error_number in (errno.ENOTSUP, errno.ENOSYS, errno.EINVAL, errno.EXDEV, errno.EACCES):
            with self.subTest(errno=error_number), \
                    mock.patch.object(bridge, "atomic_exchange", side_effect=OSError(error_number, "unavailable")), \
                    mock.patch.object(bridge.os, "replace") as replace:
                exit_code, result = self.save_cli(self.request())
                self.assertEqual(1, exit_code)
                self.assertEqual("AtomicExchangeFailed", result["diagnostics"][0]["Code"])
                self.assertEqual(before, source.read_bytes())
                self.assertTrue(Path(result["recoveryPaths"][0]).exists())
                replace.assert_not_called()

    def test_post_exchange_failure_preserves_displaced_and_reports_paths(self):
        source = self.input / bridge.ACTOR_WORKBOOK_REL
        before = source.read_bytes()
        for failure in (OSError("读取暂时失败"), bridge.AuthoringFailure("SourceChanged", "依赖变化")):
            request = bridge.snapshot(self.input)
            request["profiles"][0]["name"] += ".saved"
            with self.subTest(error=str(failure)), mock.patch.object(bridge, "snapshot", side_effect=failure):
                exit_code, result = self.save_cli(request)
            self.assertEqual(1, exit_code)
            displaced = Path(result["recoveryPaths"][0])
            self.assertEqual(before, displaced.read_bytes())
            self.assertIn(str(displaced), result["message"])
            self.assertEqual(request["profiles"], bridge.read_profiles(source))
            before = source.read_bytes()

    def test_atomic_exchange_uses_platform_flags(self):
        for platform, symbol, directory_fd in (("darwin", "renameatx_np", -2), ("linux", "renameat2", -100)):
            with self.subTest(platform=platform):
                library = mock.Mock()
                function = getattr(library, symbol)
                function.return_value = 0
                with mock.patch.object(bridge.platform_fs.sys, "platform", platform), \
                        mock.patch.object(bridge.platform_fs.ctypes, "CDLL", return_value=library):
                    bridge.atomic_exchange(Path("/candidate"), Path("/source"))
                function.assert_called_once_with(
                    directory_fd, os.fsencode(Path("/candidate")),
                    directory_fd, os.fsencode(Path("/source")), 2
                )
                self.assertEqual(bridge.platform_fs.ctypes.c_int, function.restype)

    def test_atomic_exchange_rejects_missing_symbols_platforms_and_syscall_errors(self):
        for platform in ("darwin", "linux", "unknown-os"):
            with self.subTest(platform=platform), mock.patch.object(bridge.platform_fs.sys, "platform", platform), \
                    mock.patch.object(bridge.platform_fs.ctypes, "CDLL", return_value=object()):
                with self.assertRaises(OSError) as error:
                    bridge.atomic_exchange(Path("/candidate"), Path("/source"))
                self.assertEqual(errno.ENOTSUP, error.exception.errno)
        for platform, symbol in (("darwin", "renameatx_np"), ("linux", "renameat2")):
            library = mock.Mock()
            getattr(library, symbol).return_value = -1
            with self.subTest(platform=platform), mock.patch.object(bridge.platform_fs.sys, "platform", platform), \
                    mock.patch.object(bridge.platform_fs.ctypes, "CDLL", return_value=library), \
                    mock.patch.object(bridge.platform_fs.ctypes, "get_errno", return_value=errno.ENOTSUP):
                with self.assertRaises(OSError) as error:
                    bridge.atomic_exchange(Path("/candidate"), Path("/source"))
            self.assertEqual(errno.ENOTSUP, error.exception.errno)
        if sys.platform == "win32":
            kernel32 = mock.Mock()
            kernel32.ReplaceFileW.return_value = 0
            with mock.patch.object(bridge.platform_fs.ctypes, "WinDLL", return_value=kernel32), \
                    mock.patch.object(bridge.platform_fs.ctypes, "get_last_error", return_value=50):
                with self.assertRaises(OSError) as error:
                    bridge.atomic_exchange(self.root / "candidate.xlsx", self.root / "source.xlsx")
            self.assertEqual(errno.ENOTSUP, error.exception.errno)

    def test_exclusive_lock_blocks_concurrent_holder(self):
        lock_file = self.root / "concurrent.lock"
        with bridge.platform_fs.exclusive_lock(lock_file):
            with self.assertRaises(BlockingIOError):
                with bridge.platform_fs.exclusive_lock(lock_file):
                    pass

    def test_edit_duplicate_delete_roundtrip_preserves_other_workbooks(self):
        before = bridge.battle_export.files_digest(self.input / "Data")
        request = self.request()
        duplicate = copy.deepcopy(next(item for item in request["profiles"] if item["id"] == "npc.villager"))
        duplicate.update(id="npc.designer", name="设计师村民", walkSpeedMetersPerSecond=3.125,
                         interactionKey="designer.greeting")
        request["profiles"].append(duplicate)
        request["profiles"] = [item for item in request["profiles"] if item["id"] != "boss.ruins"]
        after = bridge.save(self.input, request)
        self.assertNotEqual(after["revision"], request["revision"])
        self.assertEqual(duplicate, next(item for item in after["profiles"] if item["id"] == "npc.designer"))
        self.assertFalse(any(item["id"] == "boss.ruins" for item in after["profiles"]))
        changed = bridge.battle_export.files_digest(self.input / "Data")
        self.assertEqual([bridge.ACTOR_WORKBOOK_NAME], [name for name in before if before[name] != changed[name]])

    def test_external_excel_change_rejects_stale_draft(self):
        source = self.input / bridge.ACTOR_WORKBOOK_REL
        request = self.request()
        external = self.request()
        external["profiles"][0]["name"] = "外部修改"
        bridge.save(self.input, external)
        external_bytes = source.read_bytes()
        with self.assertRaises(bridge.AuthoringFailure) as error:
            bridge.save(self.input, request)
        self.assertEqual("SourceConflict", error.exception.diagnostic["Code"])
        self.assertEqual(external_bytes, source.read_bytes())

    def test_dependency_change_also_invalidates_draft(self):
        source = self.input / "Data/Ability技能配置表.xlsx"
        with zipfile.ZipFile(source, "a") as workbook:
            workbook.writestr("actor-test-change.txt", "external")
        with self.assertRaises(bridge.AuthoringFailure) as error:
            bridge.save(self.input, self.request())
        self.assertEqual("SourceConflict", error.exception.diagnostic["Code"])

    def test_invalid_reference_and_nan_preserve_previous_source(self):
        source = self.input / bridge.ACTOR_WORKBOOK_REL
        before = source.read_bytes()
        request = self.request()
        request["profiles"][0]["battleTemplateId"] = "missing"
        with self.assertRaises(bridge.AuthoringFailure) as error:
            bridge.save(self.input, request)
        self.assertEqual("battleTemplateId", error.exception.diagnostic["FieldPath"])
        request = self.request()
        request["profiles"][0]["walkSpeedMetersPerSecond"] = float("nan")
        with self.assertRaises(bridge.AuthoringFailure):
            bridge.save(self.input, request)
        self.assertEqual(before, source.read_bytes())

    def test_non_sheet_zip_members_preserved(self):
        source = self.input / bridge.ACTOR_WORKBOOK_REL
        with zipfile.ZipFile(source, "a") as workbook:
            workbook.writestr("customXml/author-note.xml", "<note>请保留设计说明</note>")
        snapshot = bridge.snapshot(self.input)
        with zipfile.ZipFile(source) as workbook:
            member = bridge.first_sheet_member(workbook)
            before = {name: workbook.read(name) for name in workbook.namelist() if name != member}
        snapshot["profiles"][0]["name"] = "改名"
        bridge.save(self.input, snapshot)
        with zipfile.ZipFile(source) as workbook:
            after = {name: workbook.read(name) for name in workbook.namelist() if name != member}
        self.assertEqual(before, after)

    def test_real_cli_save_export_and_atomic_failed_export(self):
        request = self.request()
        npc = next(item for item in request["profiles"] if item["id"] == "npc.villager")
        npc["name"] = "可视化编辑后的村民"
        npc["walkSpeedMetersPerSecond"] = 2.75
        saved = subprocess.run([sys.executable, str(Path(bridge.__file__)), "save", "--input", str(self.input)],
                               input=json.dumps(request), text=True, encoding="utf-8", capture_output=True)
        self.assertEqual(0, saved.returncode, saved.stdout + saved.stderr)
        self.assertTrue(json.loads(saved.stdout)["success"])
        output = self.root / "Published"
        exported = bridge.run_export(self.input, output, True)
        self.assertTrue(exported["success"], exported)
        review = json.loads((output / "Review/tbactor.json").read_text(encoding="utf-8"))
        edited = next(item for item in review if item["id"] == "npc.villager")
        self.assertEqual("可视化编辑后的村民", edited["name"])
        self.assertEqual(2.75, edited["walkSpeedMetersPerSecond"])
        hero = next(item for item in review if item["id"] == "hero.front")
        self.assertEqual(160, hero["maxHp"])
        before = bridge.battle_export.files_digest(output)
        broken = self.input / "Schemas/battle.xml"
        broken.write_text("<invalid")
        failed = bridge.run_export(self.input, output, True)
        self.assertFalse(failed["success"])
        self.assertEqual(before, bridge.battle_export.files_digest(output))


if __name__ == "__main__":
    unittest.main(verbosity=2)
