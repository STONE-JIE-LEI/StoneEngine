#!/usr/bin/env bash
# StoneEngine 构建环境辅助（Git Bash / WSL）。
# 只补齐缺失的 Windows 环境变量，不覆盖调用方已有的值，也不写死用户名或仓库绝对路径。
# 仓库根目录已由 Directory.Build.props 自动推导；STONE_ENGINE_ROOT 仅作为可选覆盖。
# 用法: source tools/stone-build-env.sh

export HOME="${HOME:-${USERPROFILE:-$(pwd)}}"
export USERPROFILE="${USERPROFILE:-$HOME}"
export APPDATA="${APPDATA:-$HOME/AppData/Roaming}"
export LOCALAPPDATA="${LOCALAPPDATA:-$HOME/AppData/Local}"
export ProgramData="${ProgramData:-/c/ProgramData}"
export ALLUSERSPROFILE="${ALLUSERSPROFILE:-$ProgramData}"
export TEMP="${TEMP:-${TMP:-$LOCALAPPDATA/Temp}}"
export TMP="${TMP:-$TEMP}"

# 保留调用方显式设置的值；未设置时由 Directory.Build.props 自动推导仓库根。
export STONE_ENGINE_ROOT="${STONE_ENGINE_ROOT:-}"
export DOTNET_CLI_TELEMETRY_OPTOUT="${DOTNET_CLI_TELEMETRY_OPTOUT:-1}"
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE="${DOTNET_SKIP_FIRST_TIME_EXPERIENCE:-1}"
