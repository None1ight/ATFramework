#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(cd -- "$SCRIPT_DIR/../.." && pwd)"
PLUGIN_API_DIR="${UNITY_PLUGIN_API_DIR:-$HOME/Applications/Unity/Hub/Editor/6000.6.6f1/Unity.app/Contents/Resources/PluginAPI}"
BUILD_DIR="$SCRIPT_DIR/build"
PLUGIN_DIR="$PROJECT_ROOT/Assets/unPack/Plugins/BattleAllocationProbe"
LIBRARY_NAME="libBattleAllocationProbe.dylib"
BUILD_LIBRARY="$BUILD_DIR/$LIBRARY_NAME"
OUTPUT_LIBRARY="$PLUGIN_DIR/$LIBRARY_NAME"
EVIDENCE="$BUILD_DIR/build-evidence.txt"

for header in IUnityInterface.h IUnityProfiler.h IUnityProfilerCallbacks.h; do
    if [[ ! -f "$PLUGIN_API_DIR/$header" ]]; then
        printf '缺少 Unity PluginAPI 头文件：%s\n' "$PLUGIN_API_DIR/$header" >&2
        exit 1
    fi
done

CLANG="$(xcrun --find clang++)"
SDK_PATH="$(xcrun --sdk macosx --show-sdk-path)"
mkdir -p "$BUILD_DIR" "$PLUGIN_DIR"

# 固定架构与最低系统版本；不复制或改写 Unity SDK，不启动 Editor 或 Player。
BUILD_COMMAND=(
    "$CLANG" -std=c++17 -O2 -arch arm64 -dynamiclib
    -mmacosx-version-min=11.0 -isysroot "$SDK_PATH"
    -fvisibility=hidden -fvisibility-inlines-hidden -fno-exceptions -fno-rtti
    -Wall -Wextra -Wpedantic -Werror
    -isystem "$PLUGIN_API_DIR"
    "$SCRIPT_DIR/BattleAllocationProbe.cpp"
    -Wl,-install_name,@rpath/libBattleAllocationProbe.dylib
    -o "$BUILD_LIBRARY"
)

{
    printf 'started_utc=%s\n' "$(date -u '+%Y-%m-%dT%H:%M:%SZ')"
    printf 'plugin_api_dir=%s\n' "$PLUGIN_API_DIR"
    printf 'macos_sdk=%s\n' "$SDK_PATH"
    printf 'command='
    printf '%q ' "${BUILD_COMMAND[@]}"
    printf '\n'
    "$CLANG" --version
    shasum -a 256 "$SCRIPT_DIR/BattleAllocationProbe.cpp" "$SCRIPT_DIR/BattleAllocationProbe.h" "$SCRIPT_DIR/build-native.sh"
    shasum -a 256 "$PLUGIN_API_DIR/IUnityInterface.h" "$PLUGIN_API_DIR/IUnityProfiler.h" "$PLUGIN_API_DIR/IUnityProfilerCallbacks.h"
} > "$EVIDENCE"

"${BUILD_COMMAND[@]}" >> "$EVIDENCE" 2>&1
codesign --force --sign - --identifier com.wepie.battle-allocation-probe --timestamp=none "$BUILD_LIBRARY" >> "$EVIDENCE" 2>&1
codesign --verify --strict --verbose=2 "$BUILD_LIBRARY" >> "$EVIDENCE" 2>&1
cp "$BUILD_LIBRARY" "$OUTPUT_LIBRARY"

{
    file "$OUTPUT_LIBRARY"
    xcrun lipo -archs "$OUTPUT_LIBRARY"
    xcrun nm -gU "$OUTPUT_LIBRARY"
    xcrun otool -L "$OUTPUT_LIBRARY"
    xcrun dwarfdump --uuid "$OUTPUT_LIBRARY"
    shasum -a 256 "$OUTPUT_LIBRARY"
    printf 'completed_utc=%s\n' "$(date -u '+%Y-%m-%dT%H:%M:%SZ')"
    printf 'exit_code=0\n'
    printf 'runtime_validation=not_run\n'
} >> "$EVIDENCE"

printf '构建完成：%s\n证据：%s\n' "$OUTPUT_LIBRARY" "$EVIDENCE"
