#!/bin/bash
# AEAssist macOS 模擬器一鍵啟動：自動準備 x64 .NET、cimgui、編譯並以 Rosetta 運行視窗模式。
# 用法：在 AEAssist 倉庫根目錄執行 bash ae-mac-simulator.sh [--rebuild]
set -euo pipefail

CIMGUI_COMMIT="ecd32e56fe2f1d9072e01a090bc447b4f932e5d4"
REBUILD=0
[ "${1:-}" = "--rebuild" ] && REBUILD=1

if [ ! -f AEAssist4.sln ]; then
  echo "請在 AEAssist 倉庫根目錄執行" >&2
  exit 1
fi

HOOKS="$HOME/Library/Application Support/XIV on Mac/dalamud/Hooks"
DALAMUD_VER="$(ls "$HOOKS" | grep -E '^[0-9]+(\.[0-9]+)+$' | sort -V | tail -1)"
DALAMUD_PATH="$HOOKS/$DALAMUD_VER"
echo "Dalamud: $DALAMUD_PATH"

# 1. x64 .NET（Rosetta）
if [ ! -x "$HOME/.dotnet-x64/dotnet" ]; then
  echo "安裝 x64 .NET..."
  curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
  bash /tmp/dotnet-install.sh --channel 10.0 --architecture x64 --install-dir "$HOME/.dotnet-x64"
fi

# 2. CMake（Homebrew 在 Apple Silicon 上常失敗，用官方 universal 包）
if ! command -v cmake >/dev/null 2>&1; then
  CMAKE_BIN="/tmp/cmake-3.31.6-macos-universal/CMake.app/Contents/bin"
  if [ ! -x "$CMAKE_BIN/cmake" ]; then
    echo "下載 CMake..."
    curl -sSL https://github.com/Kitware/CMake/releases/download/v3.31.6/cmake-3.31.6-macos-universal.tar.gz -o /tmp/cmake.tar.gz
    tar -xzf /tmp/cmake.tar.gz -C /tmp
  fi
  export PATH="$CMAKE_BIN:$PATH"
fi

# 3. cimgui（必須與 Dalamud 子模組同一提交，含多頁字體圖集改造）
if [ "$REBUILD" = 1 ] || [ ! -f /tmp/gc-cimgui/build-exact/cimgui.dylib ]; then
  echo "編譯 cimgui ($CIMGUI_COMMIT)..."
  if [ ! -d /tmp/gc-cimgui/.git ]; then
    git clone https://github.com/goatcorp/gc-cimgui /tmp/gc-cimgui
  fi
  git -C /tmp/gc-cimgui fetch origin "$CIMGUI_COMMIT"
  git -C /tmp/gc-cimgui checkout -q "$CIMGUI_COMMIT"
  git -C /tmp/gc-cimgui submodule update --init --recursive
  cmake -S /tmp/gc-cimgui -B /tmp/gc-cimgui/build-exact \
    -DCMAKE_BUILD_TYPE=Release -DCMAKE_OSX_ARCHITECTURES=x86_64 >/dev/null
  cmake --build /tmp/gc-cimgui/build-exact -j >/dev/null
fi

# 4. 編譯 ACR 與模擬器（AnyCPU，Rosetta 可載入）
if [ "$REBUILD" = 1 ] || [ ! -d Output/Debug/ACR ]; then
  echo "編譯 ACR..."
  dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64 -p:PlatformTarget=AnyCPU \
    -p:EnableWindowsTargeting=true -p:GenerateTimelineApiDocs=false \
    -p:DalamudDevPath="$DALAMUD_PATH" >/dev/null
fi
echo "編譯模擬器..."
dotnet build test/AEAssist4.Simulator -c Debug -f net10.0 -p:PlatformTarget=AnyCPU \
  -p:EnableWindowsTargeting=true -p:DalamudDevPath="$DALAMUD_PATH" >/dev/null

# 5. 放置 cimgui：只能保留 cimgui.dll 一份，cimgui.dylib 會造成雙實例崩潰
cp /tmp/gc-cimgui/build-exact/cimgui.dylib Output/Debug/Simulator/cimgui.dll
rm -f Output/Debug/Simulator/cimgui.dylib

# 6. Rosetta 啟動視窗模式
echo "啟動模擬器..."
exec arch -x86_64 "$HOME/.dotnet-x64/dotnet" \
  Output/Debug/Simulator/AEAssist4.Simulator.dll --acr=Output/Debug/ACR
