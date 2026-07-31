# Build, start infrastructure, and run E2E integration tests
# Requires: Docker, .NET SDK
param(
    [switch]$SkipBuild,
    [switch]$KeepRunning,
    [string]$Filter = "FullyQualifiedName~E2EGameIntegrationTests"
)

$ErrorActionPreference = "Stop"
$rootPath = Resolve-Path "$PSScriptRoot\.."
$gatewayLog = "$rootPath\scripts\gateway_output.log"
$gatewayErrLog = "$rootPath\scripts\gateway_error.log"
$dashLine = "-" * 60
$apiKey = "seoc-dev-key-2024"

# Paths for copying plugin DLLs to game folder
$gameBin64 = "D:\SteamLibrary\steamapps\common\SpaceEngineers\Bin64"
$pluginSrc = "$rootPath\SEOC.Plugin\bin\Debug\net48\SEOC.Plugin.dll"
$pluginDest = "$gameBin64\Plugins\SEOC.Plugin.dll"
$wmPluginSrc = "$rootPath\..\WorldManager\WorldManager.Plugin\bin\Debug\net48\WorldManager.Plugin.dll"
$wmPluginDest = "$gameBin64\Plugins\WorldManager.Plugin.dll"

# ---- 1. Stop any running Gateway from previous session --------------------
Write-Host "`n[1/7] Stopping any running Gateway..." -ForegroundColor Cyan
$existing = Get-CimInstance Win32_Process -Filter "Name like 'dotnet%'" -ErrorAction SilentlyContinue |
    Where-Object { $_.CommandLine -like "*SEOC.Gateway*" }
if ($existing) {
    $existing | ForEach-Object {
        Write-Host "  Killing Gateway PID $($_.ProcessId)..." -ForegroundColor Yellow
        Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue
    }
    Start-Sleep -Seconds 2
}

# ---- 2. Build -------------------------------------------------------------
if (-not $SkipBuild) {
    Write-Host "`n[2/7] Building solution..." -ForegroundColor Cyan
    dotnet build "$rootPath\SE-OC.slnx" --configuration Debug
    if ($LASTEXITCODE -ne 0) {
        Write-Host "BUILD FAILED - aborting." -ForegroundColor Red
        exit $LASTEXITCODE
    }
    Write-Host "  Build OK" -ForegroundColor Green
} else {
    $skipMsg = '[2/7] Build skipped (' + '-SkipBuild' + ')'
    Write-Host "`n$skipMsg" -ForegroundColor DarkGray
}

# ---- 3. Copy plugin DLLs to game Plugins folder ---------------------------
Write-Host "`n[3/7] Copying plugin DLLs to game..." -ForegroundColor Cyan
try {
    New-Item -ItemType Directory -Force -Path "$gameBin64\Plugins" | Out-Null
    Copy-Item -Force $pluginSrc $pluginDest
    Write-Host "  Copied SEOC.Plugin.dll -> $pluginDest" -ForegroundColor Green
} catch {
    Write-Host "  WARNING: Could not copy SEOC.Plugin.dll: $_" -ForegroundColor Yellow
}
try {
    Copy-Item -Force $wmPluginSrc $wmPluginDest
    Write-Host "  Copied WorldManager.Plugin.dll -> $wmPluginDest" -ForegroundColor Green
} catch {
    Write-Host "  WARNING: Could not copy WorldManager.Plugin.dll: $_" -ForegroundColor Yellow
}

# ---- 4. Start Docker infrastructure (NATS + DB) ---------------------------
Write-Host "`n[4/7] Starting Docker infrastructure..." -ForegroundColor Cyan
docker compose -f "$rootPath\docker\docker-compose.yml" up -d
Write-Host "  Docker services started" -ForegroundColor Green

# ---- 5. Start Gateway in background ---------------------------------------
Write-Host "`n[5/7] Starting SEOC.Gateway in background..." -ForegroundColor Cyan
$gatewayJob = Start-Job -Name "SEOC-Gateway" -ScriptBlock {
    param($root, $outLog, $errLog)
    Set-Location $root
    & dotnet run --project "SEOC.Gateway/SEOC.Gateway.csproj" --launch-profile http --no-build `
        *>> $outLog 2>> $errLog
} -ArgumentList $rootPath, $gatewayLog, $gatewayErrLog

# ---- 6. Wait for Gateway to be ready --------------------------------------
Write-Host "`n[6/7] Waiting for Gateway to become healthy..." -ForegroundColor Cyan
$ready = $false
$healthHeaders = @{ "X-API-KEY" = $apiKey }
for ($i = 0; $i -lt 30; $i++) {
    try {
        $r = Invoke-WebRequest -Uri "http://localhost:5021/api/v2/health" `
            -Headers $healthHeaders -TimeoutSec 2 -ErrorAction Stop -UseBasicParsing
        if ($r.StatusCode -eq 200) {
            $ready = $true
            Write-Host "  Gateway is ready!" -ForegroundColor Green
            break
        }
    } catch {
        # Not ready yet
    }
    Write-Host "  Waiting... ($($i+1)/30)" -ForegroundColor DarkGray
    Start-Sleep -Seconds 2
}

if (-not $ready) {
    Write-Host "  Gateway failed to start within 60s. Check logs: $gatewayLog" -ForegroundColor Red
    Stop-Job -Name "SEOC-Gateway" -ErrorAction SilentlyContinue
    Remove-Job -Name "SEOC-Gateway" -Force -ErrorAction SilentlyContinue
    exit 1
}

# ---- 7. Run tests ---------------------------------------------------------
Write-Host "`n[7/7] Running tests: $Filter" -ForegroundColor Cyan
Write-Host $dashLine

dotnet test "$rootPath\SEOC.Tests\SEOC.Tests.csproj" `
    --filter "$Filter" `
    --logger:"console;verbosity=normal" `
    --no-build

$testExitCode = $LASTEXITCODE

Write-Host $dashLine
if ($testExitCode -eq 0) {
    Write-Host "TESTS PASSED" -ForegroundColor Green
} else {
    Write-Host "TESTS FAILED (exit code $testExitCode)" -ForegroundColor Red
}

# ---- Cleanup --------------------------------------------------------------
if (-not $KeepRunning) {
    Write-Host "`nStopping Gateway..." -ForegroundColor Cyan
    Stop-Job -Name "SEOC-Gateway" -ErrorAction SilentlyContinue
    Remove-Job -Name "SEOC-Gateway" -Force -ErrorAction SilentlyContinue
    
    # Kill any dotnet gateway still hanging
    $leftover = Get-CimInstance Win32_Process -Filter "Name like 'dotnet%'" -ErrorAction SilentlyContinue |
        Where-Object { $_.CommandLine -like "*SEOC.Gateway*" }
    $leftover | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    
    Write-Host "Gateway stopped." -ForegroundColor Yellow
} else {
    $keepMsg = '[KeepRunning] Gateway left running. Stop with: .\scripts\stop_all.ps1'
    Write-Host "`n$keepMsg" -ForegroundColor Yellow
}

exit $testExitCode
