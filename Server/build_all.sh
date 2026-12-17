#!/usr/bin/env bash
# 一键跨平台自包含单文件打包脚本（Linux / macOS）
# 支持目标平台：win-x64 / linux-x64 / linux-arm64（目标机无需安装 .NET 环境）

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_PATH="${SCRIPT_DIR}/DontBoomMe.Server.csproj"
PUBLISH_ROOT="${SCRIPT_DIR}/publish"

for RID in win-x64 linux-x64 linux-arm64; do
  OUT_DIR="${PUBLISH_ROOT}/${RID}"
  echo "========================================"
  echo "正在构建自包含单文件服务端: ${RID}"
  echo "输出目录: ${OUT_DIR}"

  dotnet publish "${PROJECT_PATH}" \
    -c Release \
    -r "${RID}" \
    --self-contained true \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:DebugType=None \
    -p:DebugSymbols=false \
    -o "${OUT_DIR}"
done

echo "========================================"
echo "三平台独立单文件服务端全部打包完成！输出位于：${PUBLISH_ROOT}"
