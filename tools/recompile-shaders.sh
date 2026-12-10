#!/usr/bin/env bash
# =============================================================================
#  StoneEngine —— 内置 Shader 手工重编译脚本（兜底/诊断工具）
#
#  【现状】引擎已接入构建期自动编译（tools/StoneEngine.Shaders/ 共享 targets，
#  Debug/Release 一视同仁），常规流程无需再手动跑本脚本：
#    · 引擎内置：src/Engine/StoneEngine.Rendering 的 .fx 修改后直接 dotnet build，
#      shaders_sources/*.mgfxo 会自动重编译并被 <EmbeddedResource> 嵌入。
#    · 游戏工程：Content/Shaders/**/*.fx 构建时自动编译输出到 bin/Content/Shaders。
#
#  【本脚本用途】仅留作手工全量重编 / 编译异常现场排查（.bak 备份、Git Bash 兼容）。
#
#  【用法】
#    bash tools/recompile-shaders.sh              # 编译全部 .fx
#    bash tools/recompile-shaders.sh light.fx     # 只编译指定的 .fx
#
#  产物：与 .fx 同目录的同名 .mgfxo（覆盖写），旧文件会被改名备份为 *.bak。
# =============================================================================
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
SRC_DIR="$ROOT/src/Engine/StoneEngine.Rendering/shaders_sources"
PROFILE="DirectX_11"     # StoneEngine 主工程为 MonoGame WindowsDX (DirectX 11)

if [[ ! -d "$SRC_DIR" ]]; then
    echo "[shaders] 错误：找不到 shader 源目录 $SRC_DIR" >&2
    exit 1
fi

# ---------- 1. 定位 NuGet 包缓存 ----------
NUGET_ROOT="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
if [[ ! -d "$NUGET_ROOT" ]]; then
    echo "[shaders] 错误：找不到 NuGet 包缓存目录 $NUGET_ROOT" >&2
    exit 1
fi

# ---------- 2. 定位 mgfxc.dll（随 MonoGame.Framework.Content.Pipeline 分发） ----------
MGFXC="$(find "$NUGET_ROOT/monogame.framework.content.pipeline" -name mgfxc.dll -path '*net8.0*' 2>/dev/null | sort -V | tail -n 1 || true)"
if [[ -z "$MGFXC" ]]; then
    echo "[shaders] 错误：未在 $NUGET_ROOT 下找到 mgfxc.dll（需要 MonoGame.Framework.Content.Pipeline 包）" >&2
    exit 1
fi
# 版本号目录 = 自 mgfxc.dll 向上第一个形如 3.8.4.1 的目录
PKG_DIR=""
_p="$(dirname "$MGFXC")"
while [[ "$_p" == */* && -n "$_p" ]]; do
    _base="$(basename "$_p")"
    if [[ "$_base" =~ ^[0-9]+([.][0-9]+)*$ ]]; then
        PKG_DIR="$(cd "$_p" && pwd)"
        PKG_VER="$_base"
        break
    fi
    _p="$(dirname "$_p")"
done
if [[ -z "$PKG_DIR" ]]; then
    echo "[shaders] 错误：无法从 $MGFXC 推导出包根目录" >&2
    exit 1
fi
echo "[shaders] 使用 mgfxc (MonoGame.Framework.Content.Pipeline $PKG_VER)"

# ---------- 3. 组装可运行环境 ----------
# mgfxc.dll 是 .NET 8 独立应用，但 nuget 包里没有 runtimeconfig.json，
# 且运行时需要 MonoGame.Framework / SharpDX 等依赖与之同目录，故在此拼装。
RUN_DIR="$ROOT/.workbuddy/mgfxc-runtime"
mkdir -p "$RUN_DIR"
cp -f "$MGFXC" "$RUN_DIR/"
cp -f "$PKG_DIR/lib/net8.0/MonoGame.Framework.Content.Pipeline.dll" "$RUN_DIR/" 2>/dev/null || true
cp -f "$PKG_DIR/lib/net8.0/CppNet.dll" "$RUN_DIR/" 2>/dev/null || true
cp -f "$PKG_DIR/runtimes/win-x64/native/"*.dll "$RUN_DIR/" 2>/dev/null || true
# mgfxc 反射扫描 shader profile 时需要与自身版本一致的 MonoGame.Framework
for FW in "$NUGET_ROOT/monogame.framework.windowsdx/$PKG_VER/lib/net8.0-windows7.0/MonoGame.Framework.dll" \
          "$NUGET_ROOT/monogame.framework.desktopgl/$PKG_VER/lib/net8.0/MonoGame.Framework.dll"; do
    if [[ -f "$FW" ]]; then cp -f "$FW" "$RUN_DIR/"; break; fi
done
for SX in "$NUGET_ROOT/sharpdx/4.0.1/lib/netstandard1.1/SharpDX.dll" \
          "$NUGET_ROOT/sharpdx.d3dcompiler/4.0.1/lib/netstandard1.1/SharpDX.D3DCompiler.dll"; do
    [[ -f "$SX" ]] && cp -f "$SX" "$RUN_DIR/"
done
cat > "$RUN_DIR/mgfxc.runtimeconfig.json" <<'EOF'
{
  "runtimeOptions": {
    "tfm": "net8.0",
    "framework": { "name": "Microsoft.NETCore.App", "version": "8.0.0" }
  }
}
EOF

# ---------- 4. 编译 ----------
if [[ $# -gt 0 ]]; then
    TARGETS=("$@")
else
    TARGETS=()
    while IFS= read -r f; do TARGETS+=("$(basename "$f")"); done < <(find "$SRC_DIR" -maxdepth 1 -name '*.fx' | sort)
fi

# dotnet 是 Windows 程序，Git Bash 的 /d/... 路径它不认，必须转成 D:\... 形式
to_win_path() {
    if command -v cygpath >/dev/null 2>&1; then cygpath -w "$1"
    else echo "$1"; fi
}
MGFXC_WIN="$(to_win_path "$RUN_DIR/mgfxc.dll")"

FAILED=0
for name in "${TARGETS[@]}"; do
    src="$SRC_DIR/$name"
    if [[ ! -f "$src" ]]; then
        echo "[shaders] 跳过（文件不存在）：$name"
        continue
    fi
    out="${src%.fx}.mgfxo"
    [[ -f "$out" ]] && cp -f "$out" "$out.bak"
    echo "[shaders] 编译 $name -> $(basename "$out")  (/Profile:$PROFILE)"
    if (cd "$SRC_DIR" && dotnet "$MGFXC_WIN" "$name" "$(basename "$out")" "/Profile:$PROFILE"); then
        echo "[shaders]   ✓ 成功（$(stat -c%s "$out" 2>/dev/null || echo '?') 字节，旧产物已备份为 $(basename "$out").bak）"
    else
        echo "[shaders]   ✗ 失败" >&2
        FAILED=1
    fi
done

if [[ $FAILED -ne 0 ]]; then
    echo "[shaders] 存在失败项，请修正 .fx 后重跑。" >&2
    exit 1
fi
echo "[shaders] 全部完成。记得重新 dotnet build 让新的 .mgfxo 嵌入程序集。"
