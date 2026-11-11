#!/usr/bin/env python3
"""显式维护工具锁；日常导出只验证，绝不自动更新锁。"""

import json
from pathlib import Path
from export import ROOT, files_digest


destination = Path(__file__).parent / "Vendor/toolchain-lock.json"
if destination.exists():
    raise SystemExit("锁文件已存在；升级工具需要人工审查后删除旧锁")
value = {
    "Version": "4.5.0+998c69c83bb8a8df8d4d7ee8b8856adef9281772",
    "ToolSource": "/Users/wepie/UnityProjects/Weplay/hwgamemain/Tools/Luban",
    "RuntimeSource": "/Users/wepie/UnityProjects/Weplay/hwgamemain/Assets/ThirdParty/Luban/Runtime",
    "Upstream": "https://github.com/focus-creative-games/luban",
    "License": "MIT; Vendor/LICENSE",
    "Tool": files_digest(destination.parent / "Luban"),
    "Runtime": files_digest(ROOT / "Assets/unPack/Script/BattleContent/LubanRuntime", "*.cs"),
}
destination.write_text(json.dumps(value, ensure_ascii=False, sort_keys=True, indent=2) + "\n", encoding="utf-8")
print(destination)
