# Deployment & Environment Setup — GridSpawner v2

---

## 1. Обзор инфраструктуры

GridSpawner v2 запускается как два независимых слоя:

**Слой 1 — SE Plugin** (в процессе Space Engineers):
- `GridSpawner.Plugin.dll` → копируется в `Bin64/Plugins/`

**Слой 2 — Инфраструктура** (Docker Compose):
- NATS JetStream
- TimescaleDB
- Telemetry Consumer
- Gateway REST
- Loki
- Grafana
- Node-RED

---

## 2. Требования к окружению

| Компонент | Требование |
|-----------|-----------|
| OS | Windows 10/11 (для SE Plugin) |
| .NET Framework | 4.8 (для Plugin) |
| .NET SDK | 8.0+ (для Consumer, Gateway) |
| Docker Desktop | 4.x+ с WSL2 backend |
| Space Engineers | Последняя версия (Steam) |
| RAM | Мин. 16 GB (8 для SE + 4 для Docker стека) |
| Disk | 10 GB свободно для Docker volumes |

---

## 3. Конфигурация репозитория

```
GridSpawner/
├── GridSpawner.sln
├── GridSpawner.Shared/
├── GridSpawner.Plugin/
├── GridSpawner.Consumer/
├── GridSpawner.Gateway/
├── GridSpawner.Tests/
├── docker/
│   ├── docker-compose.yml
│   ├── docker-compose.dev.yml        # override для разработки
│   ├── .env.example                   # шаблон переменных
│   ├── grafana/
│   │   ├── provisioning/
│   │   │   ├── datasources/datasources.yaml
│   │   │   └── dashboards/dashboards.yaml
│   │   └── dashboards/
│   │       ├── fleet_overview.json
│   │       ├── grid_detail.json
│   │       └── events_log.json
│   ├── loki/
│   │   └── config.yaml
│   └── nats/
│       └── nats.conf
├── scripts/
│   ├── build.ps1                     # Сборка + деплой плагина
│   ├── run.ps1                       # Запуск SE + стека
│   ├── run.bat                       # Обёртка для PowerShell
│   ├── test-spawn.ps1               # Тестовый спавн через REST
│   └── build-config.example.json
└── .env.example
```

---

## 4. Быстрый старт

### 4.1 Первичная настройка

```powershell
# 1. Клонируем репозиторий
git clone <repo-url>
cd GridSpawner

# 2. Создаём конфиг сборки
Copy-Item scripts/build-config.example.json scripts/build-config.json
# Редактируем build-config.json: указываем путь к Bin64

# 3. Создаём .env для Docker
Copy-Item docker/.env.example docker/.env
# Редактируем docker/.env: пароли, API ключ
```

### 4.2 Запуск инфраструктуры

```powershell
# Поднимаем Docker-стек
cd docker
docker compose up -d

# Проверяем статус
docker compose ps
docker compose logs -f telemetry-consumer
```

### 4.3 Сборка и деплой плагина

```powershell
# Сборка плагина и копирование в Bin64
.\scripts\build.ps1

# Запуск Space Engineers
.\scripts\run.ps1 -World "MyWorld"
```

### 4.4 Проверка работоспособности

```powershell
# Health check Gateway
Invoke-RestMethod http://localhost:9997/api/v2/health

# Тестовый спавн
.\scripts\test-spawn.ps1
```

---

## 5. `build.ps1` — логика

```powershell
param(
    [switch]$SkipTests = $false
)

# Читаем пути
$config = Get-Content ./build-config.json | ConvertFrom-Json
$seBin64 = $config.seBin64

# Находим MSBuild
$msbuild = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" `
    -latest -requires Microsoft.Component.MSBuild `
    -find MSBuild\**\Bin\MSBuild.exe | Select-Object -First 1

if (-not $msbuild) {
    Write-Error "MSBuild not found. Install Visual Studio."
    exit 1
}

# Сборка
Write-Host "Building GridSpawner v2..."
& $msbuild ..\GridSpawner.sln /p:Configuration=Release /p:Platform="Any CPU" /restore /m

if ($LASTEXITCODE -ne 0) {
    Write-Error "Build failed!"
    exit 1
}

# Запуск тестов
if (-not $SkipTests) {
    Write-Host "Running tests..."
    dotnet test ..\GridSpawner.Tests\GridSpawner.Tests.csproj --no-build --configuration Release
}

# Копируем плагин в Bin64
$pluginDir = "$seBin64\Plugins\GridSpawner"
New-Item -ItemType Directory -Force -Path $pluginDir | Out-Null

Copy-Item "..\GridSpawner.Plugin\bin\Release\net48\GridSpawner.Plugin.dll" $pluginDir
Copy-Item "..\GridSpawner.Shared\bin\Release\netstandard2.0\GridSpawner.Shared.dll" $pluginDir

# Обновляем Plugin Loader config (если установлен)
$pluginLoaderConfig = "$seBin64\Plugins\PluginLoader.xml"
if (Test-Path $pluginLoaderConfig) {
    # Добавляем/обновляем запись для GridSpawner
    Write-Host "Updating PluginLoader config..."
    # (XML manipulation logic)
}

Write-Host "Build and deploy completed!"
```

---

## 6. `run.ps1` — логика

```powershell
param(
    [string]$World = $null
)

# 1. Сборка
.\build.ps1

# 2. Старт Docker-стека если не запущен
$running = docker compose -f ..\docker\docker-compose.yml ps --status running -q
if (-not $running) {
    Write-Host "Starting Docker stack..."
    docker compose -f ..\docker\docker-compose.yml up -d
    Start-Sleep -Seconds 5
}

# 3. Запуск Space Engineers
$config = Get-Content ./build-config.json | ConvertFrom-Json
$seLauncher = "$($config.seBin64)\..\SpaceEngineersLauncher.exe"
if ($World) {
    Start-Process $seLauncher -ArgumentList "-world `"$World`""
} else {
    Start-Process $seLauncher
}

# 4. Ждём готовности плагина
Write-Host "Waiting for plugin to be ready..."
$timeout = 120
$elapsed = 0
while ($elapsed -lt $timeout) {
    try {
        $health = Invoke-RestMethod http://localhost:9997/api/v2/health -ErrorAction Stop
        if ($health.gateway -eq "ok") {
            Write-Host "Plugin ready! nats: $($health.nats)"
            break
        }
    } catch { }
    Start-Sleep -Seconds 2
    $elapsed += 2
}

# 5. Открываем интерфейсы
Start-Process "http://localhost:3000"   # Grafana
Start-Process "http://localhost:1880"   # Node-RED
Start-Process "http://localhost:9998/swagger"  # Swagger

Write-Host "GridSpawner v2 is running!"
Write-Host "  Grafana:   http://localhost:3000  (admin / see .env)"
Write-Host "  Node-RED:  http://localhost:1880"
Write-Host "  Swagger:   http://localhost:9998/swagger"
Write-Host "  NATS Mon:  http://localhost:8222"
```

---

## 7. `.env.example`

```dotenv
# Database
DB_USER=se
DB_PASSWORD=change_me_in_production

# Grafana
GRAFANA_PASSWORD=change_me_in_production

# Gateway API Key (минимум 32 символа)
API_KEY=change_me_in_production_32chars_min

# NATS (если нужна auth в NATS config)
NATS_USER_PLUGIN=se_plugin
NATS_PASSWORD_PLUGIN=change_me
NATS_USER_CONSUMER=se_consumer
NATS_PASSWORD_CONSUMER=change_me
NATS_USER_GATEWAY=se_gateway
NATS_PASSWORD_GATEWAY=change_me
```

---

## 8. NATS Configuration (с аутентификацией)

```
# docker/nats/nats.conf
jetstream {
    store_dir: /data
    max_memory_store: 512MB
    max_file_store: 10GB
}

authorization {
    users = [
        { user: se_plugin,   password: $NATS_PASSWORD_PLUGIN,   permissions: { publish: "se.>", subscribe: "se.commands.>" } }
        { user: se_consumer, password: $NATS_PASSWORD_CONSUMER, permissions: { subscribe: "se.telemetry.>" } }
        { user: se_gateway,  password: $NATS_PASSWORD_GATEWAY,  permissions: { publish: "se.commands.>", subscribe: "se.events.>" } }
    ]
}
```

---

## 9. Checklist деплоя

```
□ Windows 10/11 с .NET Framework 4.8
□ Space Engineers установлен через Steam
□ Docker Desktop установлен с WSL2 backend
□ .NET 8 SDK установлен (для Gateway/Consumer)
□ scripts/build-config.json создан из example с путём к seBin64
□ docker/.env создан из .env.example с надёжными паролями
□ docker compose up -d запущен, все сервисы healthy
□ .\scripts\build.ps1 выполнен без ошибок
□ SE запущен, мир загружен
□ GET /api/v2/health возвращает {"gateway": "ok", "nats": "connected"}
□ Тестовый спавн прошёл: .\scripts\test-spawn.ps1
□ В Grafana видна телеметрия через ~1 минуту после спавна
```

---

## 10. Troubleshooting

| Симптом | Возможная причина | Решение |
|---------|-------------------|---------|
| Plugin не стартует | NATS недоступен | `docker compose ps` — проверить nats container |
| Телеметрия не появляется в Grafana | Consumer не работает | `docker compose logs telemetry-consumer` |
| Gateway возвращает 503 | NATS недоступен | `docker compose restart nats` |
| Entity IDs в логах не совпадают | Grid split/merge произошёл | Нормально — logical_id должен быть стабилен |
| PB-логи не приходят в Node-RED | Node-RED нет NATS плагина | Установить `node-red-contrib-nats` |
| Grafana пустой дашборд | TimescaleDB не заполнен | Проверить Consumer batch interval (default 2s) |
