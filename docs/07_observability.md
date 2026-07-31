# Observability Stack — Grafana + Loki

---

## 1. Обзор

GridSpawner v2 заменяет Swagger UI как основной интерфейс на полноценный **observability stack**:

| Инструмент | Назначение |
|-----------|-----------|
| **Grafana** | Дашборды телеметрии, алерты, визуализация траекторий |
| **Loki** | Агрегация и поиск по PB-логам (Echo) и ошибкам компиляции |
| **Promtail / Log Forwarder** | Перенаправление `se.logs.pb.*` из NATS в Loki |
| **Node-RED** | Control Center UI: спавн, PB inject, live logs без написания кода |

---

## 2. Grafana

### 2.1 Data Sources

| Data Source | Тип | Адрес | Назначение |
|-------------|-----|-------|-----------|
| `TimescaleDB` | PostgreSQL | `timescaledb:5432` | Телеметрия гридов |
| `Loki` | Loki | `loki:3100` | PB логи, события |

### 2.2 Дашборды

#### Dashboard 1: Grid Fleet Overview

**Назначение:** Общий обзор всех активных гридов.

**Панели:**

| Панель | Тип | SQL / Query |
|--------|-----|-------------|
| Active Grids Count | Stat | `SELECT COUNT(*) FROM grids WHERE is_active = TRUE AND last_seen_at > NOW() - INTERVAL '1m'` |
| Grid List Table | Table | Текущее положение всех гридов (см. query из doc 06) |
| Speed Distribution | Bar Chart | `SELECT logical_id, avg_speed FROM telemetry_1m WHERE bucket > NOW() - INTERVAL '10m'` |
| Power Levels | Gauge | AVG power_pct по последним записям |

---

#### Dashboard 2: Grid Detail

**Назначение:** Детальная телеметрия одного грида. Переменная `$logical_id` из dropdown.

**Панели:**

| Панель | Тип | Query |
|--------|-----|-------|
| Speed Over Time | Time Series | `SELECT bucket, avg_speed FROM telemetry_1m WHERE logical_id = '$logical_id' AND bucket > $__timeFrom()` |
| Position 2D (XZ plane) | XY Chart | pos_x vs pos_z за выбранный период |
| Position 2D (XY plane) | XY Chart | pos_x vs pos_y |
| Battery Level | Time Series | `SELECT time, power_pct FROM telemetry WHERE logical_id = '$logical_id' ORDER BY time` |
| Block Count | Time Series | block_count over time |
| PB Logs | Logs Panel | Loki query: `{job="pb_logs", logical_id="$logical_id"}` |

**Correlation Time:** Grafana синхронизирует временные диапазоны между панелью скорости и PB-логами — можно видеть что печатал скрипт в момент пика скорости.

---

#### Dashboard 3: Events Log

**Назначение:** История событий (спавн, деспавн, стыковки).

**Панели:**

| Панель | Тип | Query |
|--------|-----|-------|
| Events Timeline | Table | `SELECT occurred_at, logical_id, event_type FROM grid_events ORDER BY occurred_at DESC LIMIT 100` |
| Events by Type | Pie Chart | `SELECT event_type, COUNT(*) FROM grid_events WHERE occurred_at > NOW() - INTERVAL '24h' GROUP BY event_type` |
| Spawn Rate | Time Series | `SELECT time_bucket('10 minutes', occurred_at) as t, COUNT(*) FROM grid_events WHERE event_type = 'spawned' GROUP BY t ORDER BY t` |

---

### 2.3 Алерты

```yaml
# Пример alert rule в Grafana
- alert: GridLowPower
  expr: |
    SELECT logical_id, avg_power
    FROM telemetry_1m
    WHERE bucket > NOW() - INTERVAL '5m'
    AND avg_power < 0.1
  for: 5m
  annotations:
    summary: "Grid {{ $labels.logical_id }} battery below 10%"
  labels:
    severity: warning
```

---

### 2.4 Grafana Provisioning

Для автоматической настройки при деплое (без ручного кликанья):

```yaml
# grafana/provisioning/datasources/datasources.yaml
apiVersion: 1
datasources:
  - name: TimescaleDB
    type: postgres
    url: timescaledb:5432
    database: se_telemetry
    user: ${DB_USER}
    secureJsonData:
      password: ${DB_PASSWORD}
    jsonData:
      sslmode: disable
      timescaledb: true

  - name: Loki
    type: loki
    url: http://loki:3100
    access: proxy
```

```yaml
# grafana/provisioning/dashboards/dashboards.yaml
apiVersion: 1
providers:
  - name: GridSpawner
    folder: GridSpawner
    type: file
    options:
      path: /etc/grafana/dashboards
```

---

## 3. Loki + PB Log Forwarder

### 3.1 Архитектура

```
Plugin → NATS se.logs.pb.* → [Log Forwarder] → Loki HTTP API
```

**Log Forwarder** — лёгкий скрипт (Node-RED flow или Go/Python микросервис), который:
1. Подписывается на NATS wildcard `se.logs.pb.*`
2. Десериализует JSON-сообщение
3. Отправляет POST в Loki `/loki/api/v1/push` с метками

### 3.2 Loki Push Payload

```json
{
  "streams": [
    {
      "stream": {
        "job": "pb_logs",
        "logical_id": "Drone_Alpha",
        "log_type": "echo"
      },
      "values": [
        ["1722370800000000000", "Speed: 12.3 m/s\nBattery: 87%"]
      ]
    }
  ]
}
```

### 3.3 Node-RED Flow (альтернатива Promtail)

```
[NATS In: se.logs.pb.*] 
    → [Function: Parse JSON + format Loki payload] 
    → [HTTP Request: POST http://loki:3100/loki/api/v1/push]
```

### 3.4 Loki Configuration

```yaml
# loki/config.yaml
auth_enabled: false

server:
  http_listen_port: 3100

schema_config:
  configs:
    - from: 2024-01-01
      store: boltdb-shipper
      object_store: filesystem
      schema: v11
      index:
        prefix: index_
        period: 24h

storage_config:
  boltdb_shipper:
    active_index_directory: /loki/index
    cache_location: /loki/cache
  filesystem:
    directory: /loki/chunks

limits_config:
  retention_period: 720h  # 30 дней
```

---

## 4. Node-RED Control Center

### 4.1 Назначение

Node-RED используется как **no-code операционный UI** для:
- Спавна гридов (без написания curl)
- Загрузки C# скриптов в PB
- Live-просмотра Echo() вывода
- Простых автоматизаций (запустить скрипт после спавна)

### 4.2 Ключевые flows

#### Flow 1: Grid Spawn UI

```
[Dashboard: Form (blueprint, position XYZ, display_name)]
    → [Function: Build SpawnCommandDto JSON]
    → [NATS Out: se.commands.spawn]
```

#### Flow 2: PB Code Injector

```
[Dashboard: Multi-line text input (C# code), logical_id field]
    → [Function: Build PBInjectCommandDto]
    → [NATS Out: se.commands.pb.inject.<logical_id>]
```

#### Flow 3: Live PB Logs

```
[NATS In: se.logs.pb.*]
    → [Function: Extract message + logical_id]
    → [Dashboard: Text widget (auto-scroll)]
```

#### Flow 4: Spawn → Auto Inject Pipeline

```
[NATS In: se.events.grid.* (filter event_type=spawned)]
    → [Switch: if display_name matches pattern]
    → [Function: Build PBInjectCommandDto with predefined script]
    → [Delay: 2s (PB блоки инициализируются)]
    → [NATS Out: se.commands.pb.inject.<logical_id>]
```

---

## 5. Docker Compose — полный стек

```yaml
version: "3.9"

services:
  nats:
    image: nats:latest
    command: ["--jetstream", "--store_dir", "/data"]
    volumes:
      - nats_data:/data
    ports:
      - "4222:4222"    # Client
      - "8222:8222"    # Monitoring

  timescaledb:
    image: timescale/timescaledb:latest-pg16
    environment:
      POSTGRES_DB: se_telemetry
      POSTGRES_USER: ${DB_USER}
      POSTGRES_PASSWORD: ${DB_PASSWORD}
    volumes:
      - timescale_data:/var/lib/postgresql/data
    ports:
      - "5432:5432"

  telemetry-consumer:
    build: ./GridSpawner.Consumer
    environment:
      - Consumer__NatsUrl=nats://nats:4222
      - Consumer__DbConnectionString=Host=timescaledb;Database=se_telemetry;Username=${DB_USER};Password=${DB_PASSWORD}
    depends_on:
      nats:
        condition: service_started
      timescaledb:
        condition: service_healthy
    restart: unless-stopped

  gateway:
    build: ./GridSpawner.Gateway
    environment:
      - Gateway__NatsUrl=nats://nats:4222
      - Gateway__DbConnectionString=Host=timescaledb;...
      - Gateway__Auth__ApiKeys__0=${API_KEY}
    ports:
      - "9997:9997"
      - "9998:9998"   # Swagger
    depends_on:
      - nats
    restart: unless-stopped

  loki:
    image: grafana/loki:latest
    volumes:
      - ./loki:/etc/loki
      - loki_data:/loki
    ports:
      - "3100:3100"

  grafana:
    image: grafana/grafana:latest
    volumes:
      - grafana_data:/var/lib/grafana
      - ./grafana/provisioning:/etc/grafana/provisioning
      - ./grafana/dashboards:/etc/grafana/dashboards
    ports:
      - "3000:3000"
    environment:
      - GF_SECURITY_ADMIN_PASSWORD=${GRAFANA_PASSWORD}
    depends_on:
      - timescaledb
      - loki

  node-red:
    image: nodered/node-red:latest
    volumes:
      - node_red_data:/data
    ports:
      - "1880:1880"
    depends_on:
      - nats

volumes:
  nats_data:
  timescale_data:
  loki_data:
  grafana_data:
  node_red_data:
```

---

## 6. Доступ к интерфейсам

| Интерфейс | URL | Назначение |
|-----------|-----|-----------|
| Grafana | `http://localhost:3000` | Дашборды, мониторинг |
| Node-RED | `http://localhost:1880` | Операционный Control Center |
| Gateway Swagger | `http://localhost:9998/swagger` | REST API документация |
| NATS Monitoring | `http://localhost:8222` | NATS статистика |
| TimescaleDB | `localhost:5432` | Прямой SQL-доступ (DBeaver и т.д.) |
