# Start script for the entire SE-OC V2 environment with background process tracking
# The working directory must be the repository root

$rootPath = Resolve-Path "$PSScriptRoot\.."
$pidFile = "$rootPath\scripts\.active_pids.json"

# Stop existing processes first if the PID file exists
if (Test-Path $pidFile) {
    Write-Host "Found active session. Running stop sequence first..." -ForegroundColor Yellow
    & "$PSScriptRoot\stop_all.ps1"
}

Write-Host "1. Starting Docker environment (NATS, TimescaleDB, Grafana, Loki, Node-RED)..." -ForegroundColor Cyan
docker compose -f "$rootPath\docker\docker-compose.yml" up -d

Write-Host "2. Building the solution to prevent build conflicts..." -ForegroundColor Cyan
dotnet build "$rootPath\SE-OC.slnx" --configuration Debug

Write-Host "3. Launching SEOC.Consumer in a new window..." -ForegroundColor Cyan
$consumerProc = Start-Process powershell -ArgumentList "-NoExit", "-Command", "cd '$rootPath'; dotnet run --project `"$rootPath\SEOC.Consumer\SEOC.Consumer.csproj`" --no-build" -PassThru

Write-Host "4. Launching SEOC.Gateway in a new window..." -ForegroundColor Cyan
$gatewayProc = Start-Process powershell -ArgumentList "-NoExit", "-Command", "cd '$rootPath'; dotnet run --project `"$rootPath\SEOC.Gateway\SEOC.Gateway.csproj`" --launch-profile http --no-build" -PassThru

# Save PIDs to file for stop_all.ps1
$pids = @{
    ConsumerPid = $consumerProc.Id
    GatewayPid  = $gatewayProc.Id
}
$pids | ConvertTo-Json | Out-File $pidFile -Encoding UTF8

Write-Host "All components are starting up in the background!" -ForegroundColor Green
Write-Host "  - Gateway API: http://localhost:5021" -ForegroundColor Yellow
Write-Host "  - Swagger UI: http://localhost:5021/swagger" -ForegroundColor Yellow
Write-Host "  - API Key: seoc-dev-key-2024" -ForegroundColor Yellow
Write-Host "  - Grafana: http://localhost:3000" -ForegroundColor Yellow
Write-Host "  - Node-RED: http://localhost:1880" -ForegroundColor Yellow
Write-Host "To stop everything, run: .\scripts\stop_all.ps1" -ForegroundColor Cyan
