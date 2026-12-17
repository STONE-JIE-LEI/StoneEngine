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
# 验证脚本不应把 MSBuild 可复用节点/Roslyn 编译服务器留在后台：
# 否则每次跑完任务管理器会多出十几个「.NET Host」，直到空闲超时才退出。
$env:MSBUILDDISABLENODEREUSE = '1'
$env:DOTNET_CLI_USE_MSBUILD_SERVER = '0'
$env:UseSharedCompilation = 'false'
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
        $raw = & $Action 2>&1
        if ($raw -and $raw.PSObject.Properties['Output'] -and $raw.PSObject.Properties['ExitCode']) {
            # WinExe 编辑器（OutputType=WinExe）不能靠 & 等待；动作用 Start-Process 捕获 stdout/stderr 并返回此对象。
            $output = [string]$raw.Output
            $code = [int]$raw.ExitCode
        } else {
            $output = $raw | Out-String
            $code = $LASTEXITCODE
        }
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

# WinExe 编辑器命令行（--build / --repaint-test）同步执行并捕获 stdout/stderr。
# PowerShell 5.1 对 GUI 子系统 exe 使用 & 会立即返回且拿不到输出，必须 Start-Process -Wait + 重定向。
function Invoke-EditorCli {
    param([string[]]$Arguments)
    $stdout = [System.IO.Path]::GetTempFileName()
    $stderr = [System.IO.Path]::GetTempFileName()
    try {
        $quoted = @($Arguments | ForEach-Object {
            if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ }
        })
        $p = Start-Process -FilePath $editorExe -ArgumentList $quoted -Wait -PassThru `
            -RedirectStandardOutput $stdout -RedirectStandardError $stderr -WindowStyle Hidden
        $outText = ''
        $errText = ''
        try { $outText = [System.IO.File]::ReadAllText($stdout, [System.Text.Encoding]::UTF8) } catch { }
        try { $errText = [System.IO.File]::ReadAllText($stderr, [System.Text.Encoding]::UTF8) } catch { }
        $merged = ($outText + $(if ($errText.Trim().Length -gt 0) { "`n[stderr]`n" + $errText } else { '' })).Trim()
        return [pscustomobject]@{ Output = $merged; ExitCode = $p.ExitCode }
    }
    finally {
        try { Remove-Item $stdout, $stderr -Force -ErrorAction SilentlyContinue } catch { }
    }
}

# ---------- 1. 构建 ----------
if (-not $SkipBuild) {
    Invoke-Step -Name '构建 Engine.sln' -Action {
        & $dotnet build (Join-Path $Root 'src\Engine\StoneEngine.sln') -c $Configuration -v q --nologo -nodeReuse:false 2>&1
    } -Check {
        param($out, $code)
        $errs = ($out | Select-String -Pattern ': error ').Count
        [pscustomobject]@{ Ok = ($code -eq 0 -and $errs -eq 0); Detail = "exit=$code errors=$errs" }
    }

    Invoke-Step -Name '构建 Editor.sln（含 VerifyView 输出）' -Action {
        & $dotnet build (Join-Path $Root 'src\Editor\StoneEngine.Editor\StoneEngine.Editor.csproj') -c $Configuration -v q --nologo -nodeReuse:false -p:UseSharedCompilation=false -p:OutputPath=bin/VerifyView/ 2>&1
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
    & $dotnet build $selfCheckProj -c $Configuration -v q --nologo -nodeReuse:false -p:UseSharedCompilation=false 2>&1 | Out-Null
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
        Invoke-EditorCli -Arguments @("--project=$projectFile", '--repaint-test=60')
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
        Invoke-EditorCli -Arguments @('--build', $projectFile, '--config', $Configuration)
    } -Check {
        param($out, $code)
        $buildOk = "$out" -match 'BUILD_PASS'
        [pscustomobject]@{ Ok = ($code -eq 0 -and $buildOk); Detail = (("$out" -split "`n" | Select-String 'BUILD_PASS|BUILD_FAIL') -join '') }
    }

    $buildRoot = Join-Path $projectDir "Builds\$Configuration"
    $playerExe = ''
    $playerDir = ''
    $playerLog = ''
    $playerMode = 'none'
    $launcherBaseArgs = @()

    # 新三包输出：<SafeName>/<SafeName>.exe + <SafeName>.gpkg + <SafeName>.spak（exe 是自解压引擎包 + Launcher）。
    $packageExeItem = $null
    if (Test-Path $buildRoot) {
        $packageCandidates = @(Get-ChildItem $buildRoot -Filter '*.exe' -Recurse -File -ErrorAction SilentlyContinue | Where-Object {
            $_.Name -notin @('StoneEngine.Player.exe', 'StoneEngine.Launcher.exe') -and
            $_.FullName -notmatch '\\\.staging\\' -and
            (Test-Path (Join-Path $_.DirectoryName ($_.BaseName + '.gpkg'))) -and
            (Test-Path (Join-Path $_.DirectoryName ($_.BaseName + '.spak')))
        })
        if ($packageCandidates.Count -gt 0) {
            $packageExeItem = $packageCandidates | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        }
    }
    if ($packageExeItem) {
        $playerMode = 'packages'
        $playerExe = $packageExeItem.FullName
        $playerDir = $packageExeItem.DirectoryName
        $safeName = $packageExeItem.BaseName
        $verifyRuntimeRoot = Join-Path $Root "_temp\verify-runtime\$safeName"
        $playerLogDir = Join-Path $verifyRuntimeRoot 'Logs'
        $playerSaveDir = Join-Path $verifyRuntimeRoot 'Saves'
        $playerLog = Join-Path $playerLogDir 'player.log'
        $verifyPackagesCache = Join-Path $Root '_temp\verify-packages'
        New-Item -ItemType Directory -Force -Path $verifyRuntimeRoot, $verifyPackagesCache | Out-Null
        # 自解压 exe 自动发现同目录 .gpkg/.spak；--cache/--log-dir/--save-root 隔离验证数据（不写输出三包目录、不污染用户存档）。
        $launcherBaseArgs = @('--cache', $verifyPackagesCache, '--log-dir', $playerLogDir, '--save-root', $playerSaveDir)
        Write-Host "`n[验证] 检测到安全三包输出：$playerExe（gpkg+spak 同目录；运行数据：$verifyRuntimeRoot）" -ForegroundColor DarkGray
    } else {
        # 兼容旧明文输出（隐藏 legacy 模式 / 旧构建）：直接找 StoneEngine.Player.exe。
        $playerExeItem = Get-ChildItem $buildRoot -Recurse -Filter 'StoneEngine.Player.exe' -File -ErrorAction SilentlyContinue | Where-Object { $_.FullName -notmatch '\\\.staging\\' } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        $playerExe = if ($playerExeItem) { $playerExeItem.FullName } else { '' }
        $playerDir = if ($playerExeItem) { $playerExeItem.DirectoryName } else { '' }
        $playerLog = if ($playerDir) { Join-Path $playerDir 'player.log' } else { '' }
        if ($playerExe) { $playerMode = 'legacy' }
    }

    if ($playerExe -and (Test-Path $playerExe)) {
        # Player 是 WinExe：stdout 不进 PowerShell 管道，全部证据从 player.log 读取（Launcher 的 stdout 也合并检查）。
        function Invoke-PlayerStep {
            param([string]$Name, [string[]]$PlayerArgs, [scriptblock]$Check)
            Write-Host "`n=== $Name ===" -ForegroundColor Cyan
            $sw = [System.Diagnostics.Stopwatch]::StartNew()
            if ($playerMode -eq 'packages') {
                # 包模式：每次启动前清掉 player.log（Launcher/Player 追加写），--log-dir 已知位置。
                if (Test-Path $playerLog) { Remove-Item $playerLog -Force -ErrorAction SilentlyContinue }
                $launchArgs = @($launcherBaseArgs) + @($PlayerArgs)
            } else {
                $launchArgs = @($PlayerArgs)
            }
            Push-Location $playerDir
            try { $outText = & $playerExe @launchArgs 2>&1 | Out-String }
            finally { Pop-Location }
            $newText = ''
            for ($attempt = 0; $attempt -lt 15 -and $newText.Length -eq 0; $attempt++) {
                Start-Sleep -Milliseconds 200
                if (Test-Path $playerLog) {
                    try { $newText = [System.IO.File]::ReadAllText($playerLog, [System.Text.Encoding]::UTF8) } catch { }
                }
            }
            $combined = $outText + "`n" + $newText
            $eval = & $Check $combined
            Write-Step $Name $newText
            if ($outText.Trim().Length -gt 0) { Write-Step "$Name (launcher/stdout)" $outText }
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
        $results.Add([pscustomobject]@{
            Step = 'Player 运行验证'; Pass = $false
            Detail = "找不到 Player 可执行文件：新三包应存在 <SafeName>.exe（+同名 .gpkg/.spak），或旧明文 StoneEngine.Player.exe。构建目录：$buildRoot"
            Seconds = 0
        })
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
