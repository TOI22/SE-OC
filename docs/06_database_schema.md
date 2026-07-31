# Database Schema — TimescaleDB

---

## 1. Обзор

TimescaleDB (расширение PostgreSQL) используется для хранения **time-series телеметрии** гридов. Обычные реляционные данные (гриды, события) хранятся в стандартных PostgreSQL таблицах.

**Почему TimescaleDB:**
- Автоматическое партиционирование по времени (hypertables)
- Compression (сжатие старых данных)
- Continuous aggregates (автоматические агрегаты для Grafana)
- Полная совместимость с PostgreSQL — работают все стандартные SQL-запросы

---

## 2. Схема базы данных

### 2.1 Таблица `grids` (реляционная)

```sql
CREATE TABLE IF NOT EXISTS grids (
    logical_id      VARCHAR(64)     PRIMARY KEY,
    display_name    VARCHAR(256)    NOT NULL,
    blueprint       VARCHAR(256),
    owner_id        BIGINT          DEFAULT 0,
    created_at      TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    last_seen_at    TIMESTAMPTZ,
    is_active       BOOLEAN         NOT NULL DEFAULT TRUE,
    metadata        JSONB           DEFAULT '{}'
);

CREATE INDEX idx_grids_is_active ON grids (is_active);
CREATE INDEX idx_grids_last_seen ON grids (last_seen_at DESC);
```

**Поля:**

| Поле | Тип | Описание |
|------|-----|----------|
| `logical_id` | VARCHAR(64) | Логический идентификатор (PK) |
| `display_name` | VARCHAR(256) | Отображаемое имя в игре |
| `blueprint` | VARCHAR(256) | Имя blueprint из которого создан |
| `owner_id` | BIGINT | Steam ID владельца (0 = нет владельца) |
| `created_at` | TIMESTAMPTZ | Момент спавна |
| `last_seen_at` | TIMESTAMPTZ | Последнее полученное событие телеметрии |
| `is_active` | BOOLEAN | `false` после despawned события |
| `metadata` | JSONB | Дополнительные данные (гибкое расширение) |

---

### 2.2 Таблица `telemetry` (hypertable)

```sql
CREATE TABLE IF NOT EXISTS telemetry (
    time            TIMESTAMPTZ     NOT NULL,
    logical_id      VARCHAR(64)     NOT NULL REFERENCES grids(logical_id),
    entity_id       BIGINT          NOT NULL,
    pos_x           DOUBLE PRECISION NOT NULL,
    pos_y           DOUBLE PRECISION NOT NULL,
    pos_z           DOUBLE PRECISION NOT NULL,
    vel_x           DOUBLE PRECISION NOT NULL,
    vel_y           DOUBLE PRECISION NOT NULL,
    vel_z           DOUBLE PRECISION NOT NULL,
    ang_vel_x       DOUBLE PRECISION NOT NULL,
    ang_vel_y       DOUBLE PRECISION NOT NULL,
    ang_vel_z       DOUBLE PRECISION NOT NULL,
    power_pct       REAL            NOT NULL,
    block_count     INTEGER         NOT NULL,
    is_static       BOOLEAN         NOT NULL
);

-- Конвертируем в TimescaleDB hypertable
SELECT create_hypertable('telemetry', 'time', chunk_time_interval => INTERVAL '1 day');

-- Уникальный индекс для idempotent COPY (Consumer может прислать дубликаты)
CREATE UNIQUE INDEX IF NOT EXISTS uix_telemetry_time_id
    ON telemetry (time, logical_id, entity_id);

-- Индекс для Grafana-запросов по гриду
CREATE INDEX idx_telemetry_logical_id ON telemetry (logical_id, time DESC);
```

**Политика сжатия:**
```sql
-- Сжимать chunks старше 7 дней
ALTER TABLE telemetry SET (
    timescaledb.compress,
    timescaledb.compress_segmentby = 'logical_id',
    timescaledb.compress_orderby = 'time DESC'
);

SELECT add_compression_policy('telemetry', INTERVAL '7 days');
```

**Политика удаления:**
```sql
-- Удалять данные старше 90 дней
SELECT add_retention_policy('telemetry', INTERVAL '90 days');
```

---

### 2.3 Таблица `grid_events` (реляционная)

```sql
CREATE TABLE IF NOT EXISTS grid_events (
    id              BIGSERIAL       PRIMARY KEY,
    occurred_at     TIMESTAMPTZ     NOT NULL,
    logical_id      VARCHAR(64)     NOT NULL,
    entity_id       BIGINT          NOT NULL,
    event_type      VARCHAR(32)     NOT NULL,   -- spawned, despawned, split, merged, docked, undocked
    command_id      UUID,                        -- Для correlation с командами
    metadata        JSONB           DEFAULT '{}'
);

CREATE INDEX idx_events_logical_id ON grid_events (logical_id, occurred_at DESC);
CREATE INDEX idx_events_command_id ON grid_events (command_id) WHERE command_id IS NOT NULL;
CREATE INDEX idx_events_type ON grid_events (event_type, occurred_at DESC);
```

---

### 2.4 Таблица `pb_logs` (hypertable)

```sql
CREATE TABLE IF NOT EXISTS pb_logs (
    time            TIMESTAMPTZ     NOT NULL,
    logical_id      VARCHAR(64)     NOT NULL,
    entity_id       BIGINT          NOT NULL,
    pb_block_name   VARCHAR(256),
    log_type        VARCHAR(32)     NOT NULL,   -- echo, compile_error, runtime_error
    message         TEXT            NOT NULL
);

SELECT create_hypertable('pb_logs', 'time', chunk_time_interval => INTERVAL '1 day');
CREATE INDEX idx_pb_logs_logical_id ON pb_logs (logical_id, time DESC);

-- Удаление через 30 дней (логи не нужны так долго)
SELECT add_retention_policy('pb_logs', INTERVAL '30 days');
```

---

### 2.5 Таблица `blueprints_registry` (реляционная)

```sql
CREATE TABLE IF NOT EXISTS blueprints_registry (
    name            VARCHAR(256)    PRIMARY KEY,    -- Имя файла без .sbc
    file_path       VARCHAR(512)    NOT NULL,
    size_bytes      BIGINT          NOT NULL,
    last_modified   TIMESTAMPTZ     NOT NULL,
    grid_count      INTEGER         DEFAULT 1,       -- Количество гридов в blueprint
    tags            TEXT[]          DEFAULT '{}'     -- Произвольные теги
);
```

> **Заполняется:** плагином при старте через NATS `se.query.blueprints` или отдельным скриптом сканирования папки.

---

## 3. Continuous Aggregates (для Grafana)

Предварительно вычисленные агрегаты для быстрых dashboard-запросов:

```sql
-- Агрегат по 1 минуте: средняя скорость, позиция
CREATE MATERIALIZED VIEW telemetry_1m
WITH (timescaledb.continuous) AS
SELECT
    time_bucket('1 minute', time) AS bucket,
    logical_id,
    AVG(pos_x) AS avg_pos_x,
    AVG(pos_y) AS avg_pos_y,
    AVG(pos_z) AS avg_pos_z,
    AVG(SQRT(vel_x^2 + vel_y^2 + vel_z^2)) AS avg_speed,
    AVG(power_pct) AS avg_power,
    MAX(block_count) AS max_blocks
FROM telemetry
GROUP BY bucket, logical_id
WITH NO DATA;

SELECT add_continuous_aggregate_policy('telemetry_1m',
    start_offset => INTERVAL '3 hours',
    end_offset   => INTERVAL '1 minute',
    schedule_interval => INTERVAL '1 minute'
);

-- Агрегат по 1 часу: для долгосрочных графиков
CREATE MATERIALIZED VIEW telemetry_1h
WITH (timescaledb.continuous) AS
SELECT
    time_bucket('1 hour', time) AS bucket,
    logical_id,
    AVG(SQRT(vel_x^2 + vel_y^2 + vel_z^2)) AS avg_speed,
    MIN(SQRT(vel_x^2 + vel_y^2 + vel_z^2)) AS min_speed,
    MAX(SQRT(vel_x^2 + vel_y^2 + vel_z^2)) AS max_speed,
    AVG(power_pct) AS avg_power,
    MIN(power_pct) AS min_power
FROM telemetry
GROUP BY bucket, logical_id
WITH NO DATA;
```

---

## 4. Полезные запросы

### Текущее положение всех активных гридов (для Grid List API):

```sql
SELECT DISTINCT ON (logical_id)
    t.logical_id,
    t.entity_id,
    t.pos_x, t.pos_y, t.pos_z,
    t.vel_x, t.vel_y, t.vel_z,
    t.power_pct,
    t.block_count,
    t.is_static,
    t.time AS last_seen,
    g.display_name,
    g.blueprint
FROM telemetry t
JOIN grids g ON t.logical_id = g.logical_id
WHERE g.is_active = TRUE
  AND t.time > NOW() - INTERVAL '1 minute'  -- Только живые гриды
ORDER BY logical_id, time DESC;
```

### Траектория грида за последний час:

```sql
SELECT time, pos_x, pos_y, pos_z,
       SQRT(vel_x^2 + vel_y^2 + vel_z^2) AS speed
FROM telemetry
WHERE logical_id = 'Drone_Alpha'
  AND time > NOW() - INTERVAL '1 hour'
ORDER BY time ASC;
```

### История событий грида:

```sql
SELECT occurred_at, event_type, metadata
FROM grid_events
WHERE logical_id = 'Drone_Alpha'
ORDER BY occurred_at DESC
LIMIT 50;
```

---

## 5. Migrations

Файл `001_initial_schema.sql` применяется Consumer'ом при старте через:

```csharp
// В DbConnectionFactory или отдельном MigrationRunner
public async Task EnsureSchemaAsync()
{
    var sql = await File.ReadAllTextAsync("Database/Migrations/001_initial_schema.sql");
    await using var conn = await OpenAsync();
    await using var cmd = new NpgsqlCommand(sql, conn);
    await cmd.ExecuteNonQueryAsync();
}
```

> **Важно:** SQL-скрипт идемпотентен (использует `CREATE TABLE IF NOT EXISTS`, `CREATE INDEX IF NOT EXISTS`). Безопасно запускать при каждом старте.

---

## 6. Connection Pooling

Используется `Npgsql` с пулом соединений:

```csharp
// В DbConnectionFactory
private static readonly NpgsqlDataSource _dataSource;

static DbConnectionFactory()
{
    var builder = new NpgsqlConnectionStringBuilder(connectionString)
    {
        MaxPoolSize = 20,
        MinPoolSize = 2,
        ConnectionLifetime = 300,  // Переиспользовать до 5 минут
    };
    _dataSource = NpgsqlDataSource.Create(builder.ToString());
}

public async Task<NpgsqlConnection> OpenAsync()
    => await _dataSource.OpenConnectionAsync();
```

---

## 7. Docker Compose

```yaml
services:
  timescaledb:
    image: timescale/timescaledb:latest-pg16
    environment:
      POSTGRES_DB: se_telemetry
      POSTGRES_USER: se
      POSTGRES_PASSWORD: ${DB_PASSWORD}
    volumes:
      - timescale_data:/var/lib/postgresql/data
    ports:
      - "5432:5432"
    healthcheck:
      test: ["CMD-SHELL", "pg_isready -U se -d se_telemetry"]
      interval: 10s
      timeout: 5s
      retries: 5

volumes:
  timescale_data:
```
