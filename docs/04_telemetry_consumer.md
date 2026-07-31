# Telemetry Consumer — Design Document

---

## 1. Обзор

`GridSpawner.Consumer` — это автономный микросервис (.NET 8), который:

1. **Подписывается** на NATS wildcard `se.telemetry.grid.*`
2. **Буферизирует** входящие MessagePack-сообщения в памяти
3. **Пишет пачками** (bulk COPY) в TimescaleDB

Сервис намеренно прост: никакой бизнес-логики, никакого UI. Единственная ответственность — надёжная запись time-series данных с минимальной задержкой.

---

## 2. Структура проекта

```
GridSpawner.Consumer/
├── Program.cs                     # Точка входа, DI, hosted service
├── Consumer/
│   ├── TelemetryConsumerService.cs  # IHostedService, основной цикл
│   ├── BatchBuffer.cs               # Буфер с двумя условиями сброса
│   └── NatsTelemetrySubscriber.cs   # NATS subscription management
├── Database/
│   ├── TimescaleWriter.cs           # Bulk COPY в PostgreSQL
│   ├── DbConnectionFactory.cs       # Npgsql connection pooling
│   └── Migrations/
│       └── 001_initial_schema.sql   # Схема БД (применяется при старте)
└── Configuration/
    └── ConsumerConfig.cs            # Typed config из appsettings.json
```

---

## 3. Основной поток данных

```mermaid
flowchart LR
    NATS["NATS JetStream\nse.telemetry.grid.*"] -->|MessagePack bytes| SUB[NatsTelemetrySubscriber]
    SUB -->|Deserialize| BUF[BatchBuffer]
    BUF -->|"500 records OR 2s"| WR[TimescaleWriter]
    WR -->|"PostgreSQL COPY"| DB[(TimescaleDB)]
    WR -->|Error| DLQ["Dead Letter\n(log + skip)"]
```

---

## 4. Компоненты

### 4.1 `TelemetryConsumerService` (IHostedService)

```csharp
public class TelemetryConsumerService : BackgroundService
{
    private readonly NatsTelemetrySubscriber _subscriber;
    private readonly BatchBuffer _buffer;
    private readonly TimescaleWriter _writer;
    private readonly ILogger<TelemetryConsumerService> _logger;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _subscriber.Start(msg =>
        {
            var telemetry = MessagePackSerializer.Deserialize<GridTelemetryMsg>(msg.Data);
            _buffer.Add(telemetry);
        });

        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            await FlushIfNeeded();
        }

        // Graceful shutdown: flush remaining
        await _buffer.FlushAsync(_writer);
    }

    private async Task FlushIfNeeded()
    {
        if (_buffer.ShouldFlush)
            await _buffer.FlushAsync(_writer);
    }
}
```

### 4.2 `BatchBuffer`

**Условия сброса:**
1. Накоплено ≥ `BatchSize` записей (default: 500)
2. Прошло ≥ `MaxAge` с последнего сброса (default: 2 секунды)

```csharp
public class BatchBuffer
{
    private readonly int _batchSize;
    private readonly TimeSpan _maxAge;
    private readonly List<GridTelemetryMsg> _items = new();
    private readonly SemaphoreSlim _lock = new(1, 1);
    private DateTime _lastFlush = DateTime.UtcNow;

    public bool ShouldFlush =>
        _items.Count >= _batchSize ||
        DateTime.UtcNow - _lastFlush >= _maxAge;

    public void Add(GridTelemetryMsg msg)
    {
        lock (_items) _items.Add(msg);
    }

    public async Task FlushAsync(TimescaleWriter writer)
    {
        await _lock.WaitAsync();
        try
        {
            List<GridTelemetryMsg> batch;
            lock (_items)
            {
                if (_items.Count == 0) return;
                batch = new List<GridTelemetryMsg>(_items);
                _items.Clear();
                _lastFlush = DateTime.UtcNow;
            }
            await writer.BulkInsertAsync(batch);
        }
        finally { _lock.Release(); }
    }
}
```

### 4.3 `TimescaleWriter`

Использует **PostgreSQL `COPY` protocol** через `Npgsql.NpgsqlBinaryImporter` — самый быстрый способ bulk insert в PostgreSQL.

```csharp
public class TimescaleWriter
{
    private readonly DbConnectionFactory _dbFactory;
    private readonly ILogger<TimescaleWriter> _logger;

    public async Task BulkInsertAsync(List<GridTelemetryMsg> batch)
    {
        await using var conn = await _dbFactory.OpenAsync();
        await using var writer = await conn.BeginBinaryImportAsync(
            "COPY telemetry (time, logical_id, entity_id, pos_x, pos_y, pos_z, " +
            "vel_x, vel_y, vel_z, ang_vel_x, ang_vel_y, ang_vel_z, power_pct, " +
            "block_count, is_static) FROM STDIN (FORMAT BINARY)"
        );

        foreach (var msg in batch)
        {
            await writer.StartRowAsync();
            await writer.WriteAsync(DateTimeOffset.FromUnixTimeMilliseconds(msg.Timestamp).UtcDateTime);
            await writer.WriteAsync(msg.LogicalId);
            await writer.WriteAsync(msg.EntityId);
            await writer.WriteAsync(msg.PosX);
            await writer.WriteAsync(msg.PosY);
            await writer.WriteAsync(msg.PosZ);
            await writer.WriteAsync(msg.VelX);
            await writer.WriteAsync(msg.VelY);
            await writer.WriteAsync(msg.VelZ);
            await writer.WriteAsync(msg.AngVelX);
            await writer.WriteAsync(msg.AngVelY);
            await writer.WriteAsync(msg.AngVelZ);
            await writer.WriteAsync(msg.PowerPct);
            await writer.WriteAsync(msg.BlockCount);
            await writer.WriteAsync(msg.IsStatic);
        }

        await writer.CompleteAsync();
        _logger.LogDebug("Bulk inserted {Count} telemetry records", batch.Count);
    }
}
```

---

## 5. Конфигурация

**`appsettings.json`:**

```json
{
  "Consumer": {
    "NatsUrl": "nats://localhost:4222",
    "NatsUser": "consumer",
    "NatsPassword": "***",
    "DbConnectionString": "Host=localhost;Port=5432;Database=se_telemetry;Username=se;Password=***",
    "BatchSize": 500,
    "MaxAgeSeconds": 2,
    "MaxRetries": 3,
    "RetryDelayMs": 500
  },
  "Serilog": {
    "MinimumLevel": "Information",
    "WriteTo": [
      { "Name": "Console" },
      { "Name": "File", "Args": { "path": "logs/consumer-.log", "rollingInterval": "Day" } }
    ]
  }
}
```

---

## 6. Error Handling

| Ошибка | Поведение |
|--------|-----------|
| Ошибка десериализации MessagePack | Log warning + skip сообщение |
| БД недоступна | Retry 3 раза с backoff, затем log error + drop batch (не критично — данные потеряны, но сервис продолжает работу) |
| NATS переподключение | NATS.Net v3 (.NET 8) автоматически реконнектится; буфер продолжает накапливаться |
| Overflow буфера | Если буфер > MaxBufferSize (10000 записей) — log critical + drop oldest |

---

## 7. NATS Consumer Group (JetStream)

Для надёжной доставки используется **JetStream Push Consumer** с **AckExplicit**:

```csharp
// При старте создаём durable consumer
var consumerConfig = new ConsumerConfig
{
    DurableName = "telemetry-db-writer",
    DeliverPolicy = DeliverPolicy.All,
    AckPolicy = AckPolicy.Explicit,
    MaxAckPending = 1000
};

// В callback:
msg.Ack(); // После успешного добавления в буфер (не после записи в БД)
```

> **Примечание:** Ack происходит после добавления в буфер, а не после записи в БД. При краше Consumer часть записей из NATS придёт повторно — TimescaleDB гиперобработает дубликаты через `ON CONFLICT DO NOTHING` (unique constraint на `time + logical_id + entity_id`).

---

## 8. Производительность (расчётная)

| Параметр | Значение |
|----------|----------|
| Частота телеметрии на грид | 1 сообщение / 0.5с |
| Размер 1 MessagePack-сообщения | ~200 байт |
| 100 активных гридов | 200 msg/s, ~40 KB/s |
| Batch (500 записей) | каждые 2.5 секунды |
| COPY INSERT speed (PostgreSQL) | ~50,000–100,000 rows/s |
| **Запас производительности** | >200x (для 100 гридов) |

---

## 9. Docker Compose интеграция

```yaml
# docker-compose.yml (фрагмент)
services:
  telemetry-consumer:
    image: gridspawner/consumer:latest
    build: ./GridSpawner.Consumer
    environment:
      - Consumer__NatsUrl=nats://nats:4222
      - Consumer__DbConnectionString=Host=timescaledb;...
    depends_on:
      - nats
      - timescaledb
    restart: unless-stopped
```
