# 生成 MSDF 字体图集（离线，一次性/换字体时重跑）
#   依赖：Node.js（pnpm 或 npm）；字体：思源黑体 TTF
#   可选环境变量：STONE_NODE / STONE_PNPM / STONE_NPM 指定工具路径
#   产物：tools/msdf-assets/{SourceHanSansSC.json, SourceHanSansSC.png}
#   临时工具链缓存：_temp/msdf（已忽略，不进入版本库）
# 用法：powershell -NoProfile -ExecutionPolicy Bypass -File tools\gen-msdf-font.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $root) { throw '无法定位仓库根目录。' }
$work = Join-Path $root '_temp\msdf'
$assets = Join-Path $root 'tools\msdf-assets'
$ttf = Join-Path $root 'src\Engine\StoneEngine.Rendering\font_sources\SourceHanSansSC-Regular.ttf'
$charset = Join-Path $assets 'charset.txt'

$node = $env:STONE_NODE
if (-not $node) { $node = (Get-Command node -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source) }
if (-not $node -or -not (Test-Path $node)) { throw '找不到 Node.js：请安装 Node.js 并加入 PATH，或设置 STONE_NODE。' }

$pnpm = $env:STONE_PNPM
if (-not $pnpm) { $pnpm = (Get-Command pnpm -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source) }
$npm = $env:STONE_NPM
if (-not $npm) { $npm = (Get-Command npm.cmd -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source) }
if (-not $npm) { $npm = (Get-Command npm -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source) }

New-Item -ItemType Directory -Force -Path $work, $assets | Out-Null
$tool = Join-Path $work 'node_modules\.bin\msdf-bmfont.CMD'

# 1) 装工具（首次）
if (-not (Test-Path $tool)) {
    Push-Location $work
    try {
        if ($pnpm) {
            & $node $pnpm add msdf-bmfont-xml
        }
        elseif ($npm) {
            & $npm install msdf-bmfont-xml
        }
        else {
            throw '找不到 pnpm/npm：请安装 Node.js 包管理器，或设置 STONE_PNPM / STONE_NPM。'
        }
        if ($LASTEXITCODE -ne 0) { throw '安装 msdf-bmfont-xml 失败。' }
    }
    finally { Pop-Location }
}

# 2) 生成（字号 42、范围 6px、2048²、JSON + PNG）
Push-Location $work
try {
    & $tool $ttf -f json -o (Join-Path $work 'sourcehan-msdf') `
        -s 42 -i $charset -m 2048,2048 -p 2 -b 4 -r 6 -d 2
    if ($LASTEXITCODE -ne 0) { throw 'msdf-bmfont 生成失败。' }
}
finally { Pop-Location }

Copy-Item (Join-Path $work 'SourceHanSansSC-Regular.json') (Join-Path $assets 'SourceHanSansSC.json') -Force
Copy-Item (Join-Path $work 'sourcehan-msdf.png') (Join-Path $assets 'SourceHanSansSC.png') -Force
Write-Host "MSDF 图集已生成：$assets"
