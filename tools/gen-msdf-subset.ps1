# 生成"按需子集" MSDF 字体图集（只含工程实际用到的字符）
#
# 为什么：全量 CJK 需要 3×4096²（显存约 192MB）；工程实际用到的字通常几百个。
# 做法：扫描工程的 .gui / .scene.json / 脚本字符串 → 字符集 → msdf-bmfont → 写入工程 Content。
# 依赖：Python、Node.js（pnpm 或 npm）；可在环境变量中指定 STONE_PYTHON / STONE_NODE / STONE_PNPM / STONE_NPM。
#
# 用法：
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\gen-msdf-subset.ps1 -Project D:\MyGame
#   可选：-Name UI（默认 UI） -Size 42 -Font <ttf 路径>
param(
    [Parameter(Mandatory = $true)][string]$Project,
    [string]$Name = 'UI',
    [int]$Size = 42,
    [string]$Font = '',
    [string]$Root = ''
)

$ErrorActionPreference = 'Stop'
if (-not $Root) { $Root = Split-Path -Parent $PSScriptRoot }
if (-not $Root) { throw '无法定位仓库根目录。' }

$py = $env:STONE_PYTHON
if (-not $py) { $py = (Get-Command python -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source) }
if (-not $py -or -not (Test-Path $py)) { throw '找不到 Python：请安装 Python 并加入 PATH，或设置 STONE_PYTHON。' }

$node = $env:STONE_NODE
if (-not $node) { $node = (Get-Command node -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source) }
if (-not $node -or -not (Test-Path $node)) { throw '找不到 Node.js：请安装 Node.js 并加入 PATH，或设置 STONE_NODE。' }

$pnpm = $env:STONE_PNPM
if (-not $pnpm) { $pnpm = (Get-Command pnpm -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source) }
$npm = $env:STONE_NPM
if (-not $npm) { $npm = (Get-Command npm.cmd -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source) }
if (-not $npm) { $npm = (Get-Command npm -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source) }

$work = Join-Path $Root '_temp\msdf'
$tool = Join-Path $work 'node_modules\.bin\msdf-bmfont.CMD'
$scanPy = Join-Path $Root 'tools\msdf-scan-charset.py'
$fixPy = Join-Path $Root 'tools\msdf-fix-pages.py'

if (-not (Test-Path $tool)) {
    New-Item -ItemType Directory -Force -Path $work | Out-Null
    Push-Location $work
    try {
        if ($pnpm) { & $node $pnpm add msdf-bmfont-xml }
        elseif ($npm) { & $npm install msdf-bmfont-xml }
        else { throw '找不到 pnpm/npm：请安装 Node.js 包管理器，或设置 STONE_PNPM / STONE_NPM。' }
        if ($LASTEXITCODE -ne 0) { throw '安装 msdf-bmfont-xml 失败。' }
    }
    finally { Pop-Location }
}
if (-not $Font) {
    $Font = Join-Path $Root 'src\Engine\StoneEngine.Rendering\font_sources\SourceHanSansSC-Regular.ttf'
}
if (-not (Test-Path $Font)) { throw "字体不存在：$Font" }

$outDir = Join-Path $Project 'Data\Content\EngineContent\Fonts\MSDF'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$charsetPath = Join-Path $work 'charset-subset.txt'

# 1) 扫描字符集
& $py $scanPy $Project $charsetPath
if ($LASTEXITCODE -ne 0) { throw '字符集扫描失败' }

# 2) 生成图集（输出到临时目录，之后改名 + 修 pages）
Get-ChildItem $work -Filter 'subset-msdf*' -ErrorAction SilentlyContinue | Remove-Item -Force
Push-Location $work
try {
    & $tool $Font -f json -o (Join-Path $work 'subset-msdf') -s $Size -i $charsetPath -m 2048,2048 -p 2 -b 4 -r 6 -d 2
    $genExit = $LASTEXITCODE
}
finally { Pop-Location }
if ($genExit -ne 0) { throw 'msdf-bmfont 生成失败' }

# 3) 改名 + 改写 pages，写入工程 Content
& $py $fixPy $work $outDir $Name
if ($LASTEXITCODE -ne 0) { throw '图集落盘失败' }

Write-Host "MSDF 子集图集已生成：$outDir\$Name.msdf"
