#!/usr/bin/env bash
# StoneEngine 沙箱构建环境：补全 Windows 环境变量（否则 NuGet 报 "Value cannot be null (path1)"）
# 用法: source tools/stone-build-env.sh
set -a
export HOME="C:\\Users\\STONE"
export USERPROFILE="C:\\Users\\STONE"
export HOMEDRIVE="C:"
export HOMEPATH="\\Users\\STONE"
export APPDATA="C:\\Users\\STONE\\AppData\\Roaming"
export LOCALAPPDATA="C:\\Users\\STONE\\AppData\\Local"
export ProgramData="C:\\ProgramData"
export ALLUSERSPROFILE="C:\\ProgramData"
export CommonProgramFiles="C:\\Program Files\\Common Files"
export ProgramFiles="C:\\Program Files"
export SystemRoot="C:\\Windows"
export windir="C:\\Windows"
export TEMP="C:\\Users\\STONE\\AppData\\Local\\Temp"
export TMP="C:\\Users\\STONE\\AppData\\Local\\Temp"
export STONE_ENGINE_ROOT="D:\\StoneEngine"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
set +a
