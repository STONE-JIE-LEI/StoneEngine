# StoneEngine 一键验证脚本（编辑器 + Player + 引擎自检）
#
# 用途：把"编辑器绿、Player 红"这类问题挡在提交前。所有步骤串行执行，
#       任一步失败即记录并继续跑完（最后统一汇总 + 非 0 退出码）。
#
# 用法：
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\verify-all.ps1 -Project D:\MyGame  # 指定工程（推荐）
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\verify-all.ps1                     # 不指定工程：只跑构建/ConsoleVerify/selfcheck
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\verify-all.ps1 -SkipBuild          # 跳过构建（只跑运行时验证）
#
param(
    [string]$Project = '',
    [string]$Configuration = 'Debug',
    [switch]$SkipBuild,
    [string]$Root = ''
)

$ErrorActionPreference = 'Continue'
if (-not $Root) { $Root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path }
$Root = (Resolve-Path $Root).Path

$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source)
if (-not $dotnet) { $dotnet = 'dotnet' }

# 兼容性：只影响当前进程。仓库根 Directory.Build.props 会自动推导 STONE_ENGINE_ROOT。
$env:STONE_ENGINE_ROOT = $Root

$selfCheckProj = Join-Path $Root 'src\Editor\StoneEngine.Editor.SelfCheck\StoneEngine.Editor.SelfCheck.csproj'
$selfCheckExe = Join-Path $Root "src\Editor\StoneEngine.Editor.SelfCheck\bin\$Configuration\net8.0-windows\StoneEngine.Editor.exe"
$editorExe = Join-Path $Root 'src\Editor\StoneEngine.Editor\bin\VerifyView\StoneEngine.Editor.exe'
$logPath = Join-Path $Root 'tools\verify-last.log'
# 工程路径归一：允许传目录，自动解析唯一的 .smgproj（编辑器本身也支持目录，这里显式化便于报错）
$projectFile = $null
if ($Project -and (Test-Path $Project)) {
    if ((Get-Item $Project).PSIsContainer) {
        $candidates = @(Get-ChildItem $Project -Filter '*.smgproj' -File -ErrorAction SilentlyContinue)
        if ($candidates.Count -eq 1) { $projectFile = $candidates[0].FullName }
        elseif ($candidates.Count -gt 1) {
            Write-Host "工程目录里有多个 .smgproj，请用 -Project 指定具体文件：" -ForegroundColor Red
            $candidates | ForEach-Object { Write-Host ("  " + $_.FullName) }
            exit 1
        } else { Write-Host "工程目录里没有 .smgproj：$Project" -ForegroundColor Red; exit 1 }
    } else { $projectFile = (Get-Item $Project).FullName }
}
if ($Project -and -not $projectFile) { Write-Host "工程不存在：$Project" -ForegroundColor Red; exit 1 }
$projectDir = if ($projectFile) { Split-Path -Parent $projectFile } else { '' }
$results = New-Object System.Collections.Generic.List[object]
$log = New-Object System.Text.StringBuilder

function Write-Step([string]$name, [string]$text) {
    Write-Host ("  [{0}] {1}" -f $name, $text)
    [void]$log.AppendLine("=== $name ===")
    [void]$log.AppendLine($text)
}

function Invoke-Step {
    param(
        [string]$Name,
        [scriptblock]$Action,
        [scriptblock]$Check
    )
    Write-Host "`n=== $Name ===" -ForegroundColor Cyan
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        $output = & $Action 2>&1 | Out-String
        $code = $LASTEXITCODE
        $ok = $false
        $detail = ''
        if ($Check) {
            $eval = & $Check $output $code
            $ok = [bool]$eval.Ok
            $detail = [string]$eval.Detail
        } else {
            $ok = ($code -eq 0)
            $detail = "exit=$code"
        }
        Write-Step $Name $output
        $results.Add([pscustomobject]@{
            Step = $Name; Pass = $ok; Detail = $detail; Seconds = [math]::Round($sw.Elapsed.TotalSeconds, 1)
        })
        if ($ok) { Write-Host "  PASS ($detail, $([math]::Round($sw.Elapsed.TotalSeconds,1))s)" -ForegroundColor Green }
        else { Write-Host "  FAIL ($detail)" -ForegroundColor Red }
    } catch {
        $results.Add([pscustomobject]@{
            Step = $Name; Pass = $false; Detail = "异常: $($_.Exception.Message)"; Seconds = 0
        })
        Write-Host "  FAIL (异常: $($_.Exception.Message))" -ForegroundColor Red
    }
}

# ---------- 1. 构建 ----------
if (-not $SkipBuild) {
    Invoke-Step -Name '构建 Engine.sln' -Action {
        & $dotnet build (Join-Path $Root 'src\Engine\StoneEngine.sln') -c $Configuration -v q --nologo 2>&1
    } -Check {
        param($out, $code)
        $errs = ($out | Select-String -Pattern ': error ').Count
        [pscustomobject]@{ Ok = ($code -eq 0 -and $errs -eq 0); Detail = "exit=$code errors=$errs" }
    }

    Invoke-Step -Name '构建 Editor.sln（含 VerifyView 输出）' -Action {
        & $dotnet build (Join-Path $Root 'src\Editor\StoneEngine.Editor\StoneEngine.Editor.csproj') -c $Configuration -v q --nologo -p:OutputPath=bin/VerifyView/ 2>&1
    } -Check {
        param($out, $code)
        $errs = ($out | Select-String -Pattern ': error ').Count
        [pscustomobject]@{ Ok = ($code -eq 0 -and $errs -eq 0); Detail = "exit=$code errors=$errs" }
    }
}

if (-not (Test-Path $editorExe)) {
    Write-Host "缺少编辑器二进制：$editorExe（先去掉 -SkipBuild 跑一次）" -ForegroundColor Red
    exit 1
}

# ---------- 2. 引擎无头回归 ----------
Invoke-Step -Name 'ConsoleVerify（引擎无头测试）' -Action {
    & $dotnet run --project (Join-Path $Root 'tools\StoneEngine.ConsoleVerify\StoneEngine.ConsoleVerify.csproj') -c $Configuration 2>&1
} -Check {
    param($out, $code)
    $pass = [regex]::Matches($out, '(?m)^PASS ').Count
    $fail = [regex]::Matches($out, '(?m)^FAIL ').Count
    $suites = [regex]::Matches($out, '(?m)_ALL_PASS$').Count
    [pscustomobject]@{ Ok = ($code -eq 0 -and $fail -eq 0 -and $pass -gt 1000); Detail = "PASS=$pass FAIL=$fail suites=$suites" }
}

# ---------- 3. 编辑器自检 ----------
Invoke-Step -Name '编辑器 --selfcheck' -Action {
    # 2026-12-15 自检已外移到 StoneEngine.Editor.SelfCheck（产品编辑器不含自检代码）
    & $dotnet build $selfCheckProj -c $Configuration -v q --nologo 2>&1 | Out-Null
    & $selfCheckExe --selfcheck 2>&1
} -Check {
    param($out, $code)
    $pass = [regex]::Matches($out, '(?m)PASS').Count
    $fail = [regex]::Matches($out, '\[SelfCheck\].*FAIL').Count
    [pscustomobject]@{ Ok = ($code -eq 0 -and $fail -eq 0 -and $pass -ge 120); Detail = "PASS=$pass FAIL=$fail" }
}

# ---------- 4. 失焦续帧 ----------
if ($projectFile) {
    Invoke-Step -Name '编辑器 --repaint-test' -Action {
        & $editorExe "--project=$projectFile" --repaint-test=60 2>&1
    } -Check {
        param($out, $code)
        $hit = $out | Select-String -Pattern 'REPAINT_(PASS|FAIL)'
        [pscustomobject]@{ Ok = ($code -eq 0 -and "$hit" -match 'REPAINT_PASS'); Detail = "$hit" }
    }
}
else {
    Write-Host "`n=== 跳过工程相关验证（未指定 -Project）===" -ForegroundColor DarkYellow
}

# ---------- 5. 构建 Player 包 ----------
$playerDir = $null
if ($projectFile) {
    Invoke-Step -Name '构建 Player 包（编辑器 --build）' -Action {
        & $editorExe --build $projectFile --config $Configuration 2>&1
    } -Check {
        param($out, $code)
        $buildOk = "$out" -match 'BUILD_PASS'
        [pscustomobject]@{ Ok = ($code -eq 0 -and $buildOk); Detail = (("$out" -split "`n" | Select-String 'BUILD_PASS|BUILD_FAIL') -join '') }
    }

    $playerExeItem = Get-ChildItem (Join-Path $projectDir "Builds\$Configuration") -Recurse -Filter 'StoneEngine.Player.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
    $playerExe = if ($playerExeItem) { $playerExeItem.FullName } else { '' }
    $playerDir = if ($playerExeItem) { $playerExeItem.DirectoryName } else { '' }
    $playerLog = if ($playerDir) { Join-Path $playerDir 'player.log' } else { '' }

    if ($playerExe -and (Test-Path $playerExe)) {
        # Player 是 WinExe：stdout 不进 PowerShell 管道，全部证据从 player.log 的"新增段"读取。
        function Invoke-PlayerStep {
            param([string]$Name, [string[]]$PlayerArgs, [scriptblock]$Check)
            Write-Host "`n=== $Name ===" -ForegroundColor Cyan
            $sw = [System.Diagnostics.Stopwatch]::StartNew()
            # Player 是 WinExe：在**自己的工作目录**启动，且 stdout 与 player.log 都要看
            # （PLAYER_SMOKE_PASS 走 stdout，GUI_RESIZE_* 走 player.log）。
            Push-Location $playerDir
            try { $outText = & $playerExe @PlayerArgs 2>&1 | Out-String }
            finally { Pop-Location }
            # Player 每次启动会重建 player.log，因此直接读全文即为本次运行的日志。
            $newText = ''
            for ($attempt = 0; $attempt -lt 10 -and $newText.Length -eq 0; $attempt++) {
                Start-Sleep -Milliseconds 200
                if (Test-Path $playerLog) {
                    try { $newText = [System.IO.File]::ReadAllText($playerLog, [System.Text.Encoding]::UTF8) } catch { }
                }
            }
            $combined = $outText + "`n" + $newText
            $eval = & $Check $combined
            Write-Step $Name $newText
            $results.Add([pscustomobject]@{
                Step = $Name; Pass = [bool]$eval.Ok; Detail = [string]$eval.Detail
                Seconds = [math]::Round($sw.Elapsed.TotalSeconds, 1)
            })
            if ($eval.Ok) { Write-Host "  PASS ($($eval.Detail), $([math]::Round($sw.Elapsed.TotalSeconds,1))s)" -ForegroundColor Green }
            else { Write-Host "  FAIL ($($eval.Detail))" -ForegroundColor Red }
        }

        $verifyShot = "$Root\_temp\verify_play.png"
        New-Item -ItemType Directory -Force -Path (Split-Path $verifyShot -Parent) | Out-Null
        if (Test-Path $verifyShot) { Remove-Item $verifyShot -Force }
        Invoke-PlayerStep -Name 'Player --smoke --shot（世界+UI 渲染）' -PlayerArgs @('--smoke=40', "--shot=$verifyShot") -Check {
            param($text)
            # 带 --shot 时进程在抓帧后立即退出（不会再打 PLAYER_SMOKE_PASS），以"截图新鲜且非空"为准。
            $shotOk = (Test-Path $verifyShot) -and ((Get-Item $verifyShot).Length -gt 100000)
            $shotFresh = $shotOk -and ((Get-Item $verifyShot).LastWriteTime -gt (Get-Date).AddMinutes(-2))
            [pscustomobject]@{ Ok = ($shotOk -and $shotFresh); Detail = "shot=$shotOk fresh=$shotFresh" }
        }

        Invoke-PlayerStep -Name 'Player --gui-resize-test（窗口缩放布局）' -PlayerArgs @('--gui-resize-test') -Check {
            param($text)
            $layout = $text -match 'GUI_RESIZE_LAYOUT_PASS'
            $live = $text -match 'GUI_RESIZE_LIVE_PASS'
            [pscustomobject]@{ Ok = ($layout -and $live); Detail = "LAYOUT=$layout LIVE=$live" }
        }

        Invoke-PlayerStep -Name 'Player --probe（运行时能力探测）' -PlayerArgs @('--probe') -Check {
            param($text)
            [pscustomobject]@{ Ok = ($text.Length -gt 0); Detail = "logChars=$($text.Length)" }
        }
    } else {
        $results.Add([pscustomobject]@{ Step = 'Player 运行验证'; Pass = $false; Detail = "找不到 StoneEngine.Player.exe（工程：$projectDir）"; Seconds = 0 })
    }
}

# ---------- 汇总 ----------
try { [System.IO.File]::WriteAllText($logPath, $log.ToString(), (New-Object System.Text.UTF8Encoding($false))) } catch { }

Write-Host "`n================ 验证汇总 ================" -ForegroundColor Cyan
$failed = 0
foreach ($r in $results) {
    $mark = if ($r.Pass) { 'PASS' } else { 'FAIL'; }
    if (-not $r.Pass) { $failed++ }
    $color = if ($r.Pass) { 'Green' } else { 'Red' }
    Write-Host ("{0,-6} {1,-42} {2} ({3}s)" -f $mark, $r.Step, $r.Detail, $r.Seconds) -ForegroundColor $color
}
Write-Host ("`n日志：{0}" -f $logPath)
if ($failed -eq 0) {
    Write-Host "VERIFY_ALL_PASS" -ForegroundColor Green
    exit 0
} else {
    Write-Host "VERIFY_ALL_FAIL（$failed 项失败）" -ForegroundColor Red
    exit 1
}
