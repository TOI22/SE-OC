# Stop script for the entire SE-OC V2 environment
# The working directory must be the repository root

$rootPath = Resolve-Path "$PSScriptRoot\.."
$pidFile = "$rootPath\scripts\.active_pids.json"

Write-Host "1. Stopping background C# services..." -ForegroundColor Cyan

if (Test-Path $pidFile) {
    try {
        $pids = Get-Content $pidFile | ConvertFrom-Json
        
        if ($pids.ConsumerPid) {
            Write-Host "Stopping SEOC.Consumer (PID: $($pids.ConsumerPid))..." -ForegroundColor Yellow
            Stop-Process -Id $pids.ConsumerPid -Force -ErrorAction SilentlyContinue
        }
        if ($pids.GatewayPid) {
            Write-Host "Stopping SEOC.Gateway (PID: $($pids.GatewayPid))..." -ForegroundColor Yellow
            Stop-Process -Id $pids.GatewayPid -Force -ErrorAction SilentlyContinue
        }
    }
    catch {
        Write-Host "Error parsing PID file, attempting fallback process termination..." -ForegroundColor Red
    }
    Remove-Item $pidFile -Force -ErrorAction SilentlyContinue
} else {
    Write-Host "No active PID file found. Terminating any runaway dotnet processes..." -ForegroundColor Yellow
}

# Fallback: Kill any lingering dotnet or compiled application processes
Get-CimInstance Win32_Process -Filter "Name like 'dotnet%'" -ErrorAction SilentlyContinue | ForEach-Object {
    if ($_.CommandLine -like "*SEOC.Consumer*" -or $_.CommandLine -like "*SEOC.Gateway*") {
        Write-Host "Stopping runaway process: $($_.ProcessId)" -ForegroundColor Yellow
        Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue
    }
}

Get-Process | Where-Object { $_.ProcessName -eq "SEOC.Gateway" -or $_.ProcessName -eq "SEOC.Consumer" } -ErrorAction SilentlyContinue | ForEach-Object {
    Write-Host "Stopping compiled process: $($_.Id)" -ForegroundColor Yellow
    Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue
}

Write-Host "2. Stopping Docker containers..." -ForegroundColor Cyan
docker compose -f "$rootPath\docker\docker-compose.yml" down

Write-Host "Environment stopped successfully!" -ForegroundColor Green
