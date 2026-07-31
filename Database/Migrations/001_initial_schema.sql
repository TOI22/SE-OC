CREATE EXTENSION IF NOT EXISTS timescaledb CASCADE;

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

CREATE INDEX IF NOT EXISTS idx_grids_is_active ON grids (is_active);
CREATE INDEX IF NOT EXISTS idx_grids_last_seen ON grids (last_seen_at DESC);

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

SELECT create_hypertable('telemetry', 'time', chunk_time_interval => INTERVAL '1 day', if_not_exists => TRUE);

CREATE UNIQUE INDEX IF NOT EXISTS uix_telemetry_time_id
    ON telemetry (time, logical_id, entity_id);

CREATE INDEX IF NOT EXISTS idx_telemetry_logical_id ON telemetry (logical_id, time DESC);

-- Сжимать chunks старше 7 дней
ALTER TABLE telemetry SET (
    timescaledb.compress,
    timescaledb.compress_segmentby = 'logical_id',
    timescaledb.compress_orderby = 'time DESC'
);

SELECT add_compression_policy('telemetry', INTERVAL '7 days', if_not_exists => TRUE);

-- Удалять данные старше 90 дней
SELECT add_retention_policy('telemetry', INTERVAL '90 days', if_not_exists => TRUE);

CREATE TABLE IF NOT EXISTS grid_events (
    id              BIGSERIAL       PRIMARY KEY,
    occurred_at     TIMESTAMPTZ     NOT NULL,
    logical_id      VARCHAR(64)     NOT NULL,
    entity_id       BIGINT          NOT NULL,
    event_type      VARCHAR(32)     NOT NULL,   -- spawned, despawned, split, merged, docked, undocked
    command_id      UUID,                        -- Для correlation с командами
    metadata        JSONB           DEFAULT '{}'
);

CREATE INDEX IF NOT EXISTS idx_events_logical_id ON grid_events (logical_id, occurred_at DESC);
CREATE INDEX IF NOT EXISTS idx_events_command_id ON grid_events (command_id) WHERE command_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS idx_events_type ON grid_events (event_type, occurred_at DESC);

CREATE TABLE IF NOT EXISTS pb_logs (
    time            TIMESTAMPTZ     NOT NULL,
    logical_id      VARCHAR(64)     NOT NULL,
    entity_id       BIGINT          NOT NULL,
    pb_block_name   VARCHAR(256),
    log_type        VARCHAR(32)     NOT NULL,   -- echo, compile_error, runtime_error
    message         TEXT            NOT NULL
);

SELECT create_hypertable('pb_logs', 'time', chunk_time_interval => INTERVAL '1 day', if_not_exists => TRUE);
CREATE INDEX IF NOT EXISTS idx_pb_logs_logical_id ON pb_logs (logical_id, time DESC);

-- Удаление через 30 дней (логи не нужны так долго)
SELECT add_retention_policy('pb_logs', INTERVAL '30 days', if_not_exists => TRUE);

CREATE TABLE IF NOT EXISTS blueprints_registry (
    name            VARCHAR(256)    PRIMARY KEY,    -- Имя файла без .sbc
    file_path       VARCHAR(512)    NOT NULL,
    size_bytes      BIGINT          NOT NULL,
    last_modified   TIMESTAMPTZ     NOT NULL,
    grid_count      INTEGER         DEFAULT 1,       -- Количество гридов в blueprint
    tags            TEXT[]          DEFAULT '{}'     -- Произвольные теги
);

CREATE MATERIALIZED VIEW IF NOT EXISTS telemetry_1m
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
    schedule_interval => INTERVAL '1 minute',
    if_not_exists => TRUE
);

CREATE MATERIALIZED VIEW IF NOT EXISTS telemetry_1h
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
