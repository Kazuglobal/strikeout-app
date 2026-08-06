<#
.SYNOPSIS
  StrikeOut E2E: Simulator → SensorService → Unity プレイヤーの3プロセスを実走させ、
  スクリプト投球が命中として登録されることをログでアサートする。

.DESCRIPTION
  docs/10 §10.1 の ICD 経路をそのまま通す:
    Simulator (SCIP2.0 TCP :10940) → SensorService (OSC/UDP :9100 /hit) → Unity プレイヤー
  センサー実機は不要 (Simulator が UST-10LX を模擬する)。

  -SkipUnity を付けると 2 プロセス (Simulator → SensorService) のみ検証する。
  Unity インストールが破損している環境ではこちらを使う。

.EXAMPLE
  pwsh -File tools/run_e2e.ps1
  pwsh -File tools/run_e2e.ps1 -SkipUnity
#>
[CmdletBinding()]
param(
    [switch]$SkipUnity,
    [switch]$SkipBuild,
    [int]$RunSeconds = 45,
    [string]$UnityExe = "C:\Program Files\Unity\Hub\Editor\6000.4.10f1\Editor\Unity.exe"
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repo       = Split-Path -Parent $PSScriptRoot
$outDir     = Join-Path $repo "build\e2e"
$configDir  = Join-Path $repo "tools\e2e-config"
$unityProj  = Join-Path $repo "unity\StrikeoutApp"
$playerDir  = Join-Path $repo "build\win64"
$playerExe  = Join-Path $playerDir "StrikeOut.exe"

New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$simLog  = Join-Path $outDir "sim.log"
$svcLog  = Join-Path $outDir "svc.log"
$simErr  = Join-Path $outDir "sim.err.log"
$svcErr  = Join-Path $outDir "svc.err.log"
$unityLogDir = Join-Path $outDir "unity-logs"
$buildLog = Join-Path $outDir "unity-build.log"

$script:procs = @()
$script:failures = @()

function Fail([string]$message) {
    $script:failures += $message
    Write-Host "  [NG] $message" -ForegroundColor Red
}

function Pass([string]$message) {
    Write-Host "  [OK] $message" -ForegroundColor Green
}

function Stop-All {
    foreach ($p in $script:procs) {
        if ($null -ne $p -and -not $p.HasExited) {
            try { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } catch { }
        }
    }
}

try {
    # ---------------------------------------------------------------
    # 1. .NET ビルド
    # ---------------------------------------------------------------
    Write-Host "`n=== 1. .NET ビルド ===" -ForegroundColor Cyan
    if (-not $SkipBuild) {
        & dotnet build (Join-Path $repo "src\StrikeOut.sln") -v quiet --nologo
        if ($LASTEXITCODE -ne 0) { throw ".NET ビルドに失敗しました" }
    }
    Pass ".NET ビルド完了"

    # ---------------------------------------------------------------
    # 2. Unity プレイヤーのビルド (任意)
    # ---------------------------------------------------------------
    if (-not $SkipUnity -and -not $SkipBuild) {
        Write-Host "`n=== 2. Unity プレイヤー ビルド ===" -ForegroundColor Cyan
        if (-not (Test-Path $UnityExe)) {
            throw "Unity が見つかりません: $UnityExe (インストール修復が必要な可能性があります)"
        }
        $unity = Start-Process -FilePath $UnityExe -PassThru -Wait -ArgumentList @(
            "-batchmode", "-nographics", "-quit",
            "-projectPath", $unityProj,
            "-logFile", $buildLog,
            "-executeMethod", "StrikeOut.EditorTools.BuildScript.BuildWindows",
            "-buildPath", $playerDir
        )
        if ($unity.ExitCode -ne 0) {
            throw "Unity ビルドに失敗しました (exit=$($unity.ExitCode))。ログ: $buildLog"
        }
        Pass "Unity プレイヤー ビルド完了: $playerExe"
    }

    # ---------------------------------------------------------------
    # 3. 3プロセス起動
    # ---------------------------------------------------------------
    Write-Host "`n=== 3. プロセス起動 ===" -ForegroundColor Cyan

    $simDll = Join-Path $repo "src\Simulator\bin\Debug\net8.0\Simulator.dll"
    $svcDll = Join-Path $repo "src\SensorService\bin\Debug\net8.0\SensorService.dll"

    $sim = Start-Process dotnet -PassThru -NoNewWindow `
        -ArgumentList "$simDll --port 10940 --scenario default" `
        -RedirectStandardOutput $simLog -RedirectStandardError $simErr
    $script:procs += $sim
    Write-Host "  Simulator 起動 (pid=$($sim.Id))"
    Start-Sleep -Seconds 2

    $svc = Start-Process dotnet -PassThru -NoNewWindow `
        -ArgumentList "$svcDll --config `"$configDir`" --log `"$outDir\svc-logs`"" `
        -RedirectStandardOutput $svcLog -RedirectStandardError $svcErr
    $script:procs += $svc
    Write-Host "  SensorService 起動 (pid=$($svc.Id))"
    Start-Sleep -Seconds 2

    if (-not $SkipUnity) {
        if (-not (Test-Path $playerExe)) { throw "プレイヤーが見つかりません: $playerExe" }
        $env:STRIKEOUT_AUTOPLAY = "basic"
        $player = Start-Process -FilePath $playerExe -PassThru `
            -ArgumentList @("-screen-width", "1600", "-screen-height", "1000", "-screen-fullscreen", "0",
                            "--config", $configDir, "--log", $unityLogDir)
        $script:procs += $player
        Write-Host "  Unity プレイヤー 起動 (pid=$($player.Id))"
    }

    Write-Host "  $RunSeconds 秒間 実行..."
    Start-Sleep -Seconds $RunSeconds
}
finally {
    Stop-All
    Start-Sleep -Seconds 1
}

# ---------------------------------------------------------------
# 4. アサーション
# ---------------------------------------------------------------
Write-Host "`n=== 4. 検証 ===" -ForegroundColor Cyan

$simText = if (Test-Path $simLog) { Get-Content $simLog -Raw } else { "" }
$svcText = if (Test-Path $svcLog) { Get-Content $svcLog -Raw } else { "" }

# 4-1. シミュレータが 10 投 (9セル + ガター) を投げたか
$simThrows = ([regex]::Matches($simText, 'SIM: throw t=\d+ cell=(-?\d+)'))
if ($simThrows.Count -ge 10) {
    Pass "Simulator 投球 $($simThrows.Count) 件"
} else {
    Fail "Simulator の投球が不足 (期待 >=10, 実際 $($simThrows.Count))"
}

# 4-2. サービスが各投球を命中として検出したか
$svcHits = ([regex]::Matches($svcText, 'SVC: hit seq=(\d+) cell=(-?\d+)'))
if ($svcHits.Count -ge 10) {
    Pass "SensorService 検出 $($svcHits.Count) 件"
} else {
    Fail "SensorService の検出が不足 (期待 >=10, 実際 $($svcHits.Count))"
}

# 4-3. 3×3 の 9 セルすべてが少なくとも 1 回検出されたか
$detected = @{}
foreach ($m in $svcHits) { $detected[[int]$m.Groups[2].Value] = $true }
$missing = @(0..8 | Where-Object { -not $detected.ContainsKey($_) })
if ($missing.Count -eq 0) {
    Pass "9セル (0-8) すべて検出"
} else {
    Fail "未検出セル: $($missing -join ', ')"
}

# 4-4. ガター (-1) が検出されたか
if ($detected.ContainsKey(-1)) { Pass "ガター (cell=-1) 検出" } else { Fail "ガターが未検出" }

# 4-5. Unity プレイヤーが命中を登録したか
if (-not $SkipUnity) {
    $unityText = ""
    if (Test-Path $unityLogDir) {
        $unityText = (Get-ChildItem $unityLogDir -Filter *.log -ErrorAction SilentlyContinue |
                      ForEach-Object { Get-Content $_.FullName -Raw }) -join "`n"
    }
    $judged = ([regex]::Matches($unityText, 'HIT judged seq=(\d+) cell=(-?\d+) kind=(\w+)'))
    if ($judged.Count -ge 9) {
        Pass "Unity 判定 $($judged.Count) 件"
    } else {
        Fail "Unity の判定が不足 (期待 >=9, 実際 $($judged.Count))。ログ: $unityLogDir"
    }

    $hitKinds = @($judged | Where-Object { $_.Groups[3].Value -eq 'Hit' })
    if ($hitKinds.Count -ge 9) {
        Pass "Unity HIT 判定 $($hitKinds.Count) 件 (9的すべて)"
    } else {
        Fail "Unity の HIT が不足 (期待 >=9, 実際 $($hitKinds.Count))"
    }
}

# ---------------------------------------------------------------
# 5. 結果
# ---------------------------------------------------------------
Write-Host "`n=== 結果 ===" -ForegroundColor Cyan
Write-Host "ログ: $outDir"
if ($script:failures.Count -eq 0) {
    Write-Host "E2E 成功" -ForegroundColor Green
    exit 0
}
Write-Host "E2E 失敗 ($($script:failures.Count) 件):" -ForegroundColor Red
$script:failures | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
exit 1
