# Waterfall Plan & Testing Strategy — GridSpawner v2

---

> **Прочитай перед стартом:** Тестирование v2 принципиально отличается от v1.
> В v1 тестировали HTTP endpoint → ответ. В v2 тестируем **событийный поток**:
> плагин публикует → NATS доставляет → Consumer пишет → Grafana видит.
> Цепочка длиннее, точек отказа больше. **Ожидай много проблем на интеграции.**

---

## Часть 1 — Waterfall: Что за чем разрабатывать

```
ФАЗА 0: Инфраструктура (Docker Compose, NATS, TimescaleDB smoke test)
    │
    ├─── ФАЗА 1: Shared Contracts + Plugin Core (NATS connect, outbound queue)
    │         │
    │         ├─── ФАЗА 2: Telemetry Pipeline (TelemetryHarvester → NATS → Consumer → DB)
    │         │         │
    │         │         ├─── ФАЗА 3: Commands (Spawn / Despawn / PB Inject / PB Run)
    │         │         │         │
    │         │         │         ├─── ФАЗА 4: Gateway REST
    │         │         │         │
    │         │         │         └─── ФАЗА 6: IntegrationTestingSDK v2 + AutoWorldLoader v2
    │         │         │                       (параллельно с Фаза 4)
    │         │         │
    │         │         └─── ФАЗА 5: Observability (Grafana / Loki / Node-RED)
    │                             (параллельно с Фаза 4+)
    │
    └─── ФАЗА 7: End-to-End + Hardening
```

---

### ФАЗА 0 — Инфраструктура (День 1–2)

**Цель:** Всё что нужно для разработки работает до написания первой строчки кода плагина.

- [x] **0.1** Поднять Docker Compose стек: NATS + TimescaleDB + Grafana + Loki + Node-RED
- [x] **0.2** Проверить NATS JetStream: создать Streams через NATS CLI (`nats stream add`)
- [x] **0.3** Проверить TimescaleDB: подключиться DBeaver, применить `001_initial_schema.sql`
- [x] **0.4** Создать `build-config.json` из example
- [x] **0.5** Создать `.env` из `.env.example` с реальными паролями
- [x] **0.6** Smoke test NATS: `nats pub test.hello "world"` — убедиться что доставляется

**Критерий готовности:**
```powershell
docker compose ps              # Все контейнеры running/healthy
nats pub test.hello "world"   # Нет ошибки подключения
psql -h localhost -U se -d se_telemetry -c "SELECT version();"
```

---

### ФАЗА 1 — GridSpawner.Shared + Plugin Core (День 3–5)

**Цель:** `GridSpawner.Shared` собирается, Plugin загружается в SE, NATS-соединение устанавливается.

- [x] **1.1** `GridSpawner.Shared`: `GridTelemetryMsg` (MessagePack), `GridEventMsg`, `PBLogMsg`, все Command DTOs, `NatsSubjects`, `IdSanitizer`, `Vector3Dto`
- [x] **1.2** Plugin skeleton: `Plugin.cs`, `SessionComponent.cs`, `PluginLogger.cs` (MEL + Serilog → файл), `PluginConfig.cs`
- [x] **1.3** `NatsConnectionManager`: connect, автореконнект (`MaxReconnect = -1`), логирование событий
- [x] **1.4** `OutboundQueue` + `NatsBackgroundPublisher`: фоновый поток drain → publish, graceful shutdown
- [x] **1.5** `MainThreadQueue` + `TimeBudgetGuard`: порт из v1, ограничение 5ms/тик

**Критерий готовности:**
- Лог плагина: `NATS connected to nats://localhost:4222`
- При выключении NATS-контейнера: Plugin логирует warning и **не крашится**

---

### ФАЗА 2 — Telemetry Pipeline (День 6–10)

**Цель:** Данные гридов текут SE → NATS → TimescaleDB.

- [x] **2.1** `GridTracker`: `Track(grid)`, `CleanupDead()`, `ActiveGrids` snapshot
- [x] **2.2** `LogicalIdTracker`: resolving (CustomData → кокпит → DisplayName → fallback), `OnGridGroupCreated/Destroyed`
- [x] **2.3** `TelemetryHarvester`: сбор pos/vel/ang_vel/power/blocks, throttle каждые N тиков
- [x] **2.4** `TelemetrySerializer`: MessagePack, без heap-аллокаций на hot path
- [x] **2.5** `GridSpawner.Consumer`: JetStream push consumer, `BatchBuffer` (500 records / 2s), `TimescaleWriter` (binary COPY)
- [x] **2.6** `GridEventHarvester`: подписка на SE engine events, публикация `se.events.grid.*`

**Критерий готовности:**
```sql
-- Спавнить любой грид в SE, через 5 секунд:
SELECT logical_id, time, pos_x, power_pct FROM telemetry ORDER BY time DESC LIMIT 5;
SELECT MAX(time), NOW() - MAX(time) AS lag FROM telemetry;
-- lag должен быть < 5 секунд
```

---

### ФАЗА 3 — Commands: Spawn / Despawn / PB (День 11–16)

**Цель:** Команды из NATS выполняются в SE.

- [x] **3.1** `NatsCommandSubscriber`: JetStream durable consumer, роутинг по subject
- [x] **3.2** `SpawnCommandHandler`: `BlueprintDeserializer` (порт из v1), `PostSpawnFixup` (порт из v1), публикация spawned event с `command_id`
- [x] **3.3** `DespawnCommandHandler`: `grid.Close()` на game thread, публикация despawned event
- [x] **3.4** `PBLogInterceptor`: `PropertiesChanged` hook, diff-based публикация в `se.logs.pb.*`
- [x] **3.5** `PBInjectCommandHandler`: `pb.ProgramData = code`, `Recompile()`, optional `auto_run`
- [x] **3.6** `PBRunCommandHandler`: `pb.Run(argument)` на game thread

**Проверка:**
```powershell
# Спавн через nats CLI
$cmd = @{ command_id = [guid]::NewGuid().ToString(); blueprint = "BLUEPRINT_FROM_YEVHE";
          display_name = "Test_NATS"; position = @{x=0;y=0;z=0} } | ConvertTo-Json
nats pub se.commands.spawn $cmd

nats sub "se.events.grid.*"   # Должен прийти spawned event

# PB inject
$inj = @{ logical_id = "Test_NATS";
          code = 'public void Main(string a) { Echo("v2 works!"); }';
          auto_run = $true } | ConvertTo-Json
nats pub "se.commands.pb.inject.Test_NATS" $inj
nats sub "se.logs.pb.*"       # Должно прийти: "v2 works!"
```

---

### ФАЗА 4 — Gateway REST (День 17–20)

- [x] **4.1** ASP.NET Core + Swashbuckle Swagger
- [x] **4.2** `ApiKeyMiddleware`
- [x] **4.3** `GET /api/v2/health`
- [x] **4.4** `POST /api/v2/spawn` + `CommandCorrelator` (ждёт spawned event до 30с)
- [x] **4.5** `DELETE /api/v2/grids/{logicalId}`
- [x] **4.6** `GET /api/v2/grids` (из TimescaleDB last snapshot)
- [x] **4.7** `GET /api/v2/blueprints`, `PUT /api/v2/grids/{id}/script`, `POST run`, `GET echo`

---

### ФАЗА 5 — Observability (День 21–23)

- [x] **5.1** Grafana provisioning: TimescaleDB + Loki datasources
- [x] **5.2** Grafana: Fleet Overview + Grid Detail dashboards
- [x] **5.3** Loki + Log Forwarder (NATS `se.logs.pb.*` → Loki)
- [x] **5.4** Node-RED: NATS plugin + Spawn UI + PB Inject UI + Live Logs flow

---

### ФАЗА 6 — IntegrationTestingSDK v2 + AutoWorldLoader v2 (День 18–24)

- [x] **6.1** `NatsTestHarness` (скелет и реализация — см. Часть 3)
- [x] **6.2** `NatsSpawnedGrid` + `NatsAssert` + `TimescaleAssert`
- [x] **6.3** Новый шаблон мира для v2 тестов в AutoWorldLoader
- [x] **6.4** Unit tests (T-U-01 … T-U-05)
- [x] **6.5** Component tests (T-C-01 … T-C-04)
- [ ] **6.6** Integration tests (T-I-01 … T-I-12)

---

### ФАЗА 7 — End-to-End + Hardening (День 25–30)

- [ ] **7.1** E2E: Spawn → Telemetry → PB inject → Echo → Despawn (полный круг)
- [ ] **7.2** E2E: Grid split → LogicalId continuity
- [ ] **7.3** E2E: NATS рестарт → plugin recovery
- [ ] **7.4** E2E: 20 гридов × 5 минут → TPS мониторинг
- [ ] **7.5** GC профилирование (dotMemory или perfmon)
- [ ] **7.6** Automated test run, фиксация результатов
- [ ] **7.7** Документация найденных багов и hotfixes

---

## Часть 2 — Детальный план тестирования

### 2.1 Уровни тестирования

```
┌─────────────────────────────────────────────────────────────────┐
│  Уровень 4: End-to-End (ручное + автоматизированное)            │
│  Полный flow: NATS → Plugin → NATS → Consumer → DB → Grafana    │
├─────────────────────────────────────────────────────────────────┤
│  Уровень 3: Integration Tests (NatsTestHarness)                 │
│  SE загружен + Plugin + NATS + DB — реальные данные             │
├─────────────────────────────────────────────────────────────────┤
│  Уровень 2: Component Tests (без SE)                            │
│  Consumer, Gateway, TimescaleWriter — изолированно              │
├─────────────────────────────────────────────────────────────────┤
│  Уровень 1: Unit Tests (без SE, без NATS, без DB)               │
│  IdSanitizer, MessagePack schemas, TimeBudgetGuard              │
└─────────────────────────────────────────────────────────────────┘
```

---

### 2.2 Unit Tests (Уровень 1)

**Проект:** `GridSpawner.Tests`  
**Запуск:** `dotnet test --filter "Category=Unit"`  
**Требования:** Ничего кроме .NET SDK

#### T-U-01 — IdSanitizer

```csharp
[TestFixture, Category("Unit")]
public class IdSanitizerTests
{
    [TestCase("Drone Alpha",   "Drone_Alpha")]
    [TestCase("Drone/Alpha",   "Drone_Alpha")]
    [TestCase("  spaces  ",   "spaces")]
    [TestCase("а б в",        "___")]      // кириллица → underscore
    [TestCase("",             "unnamed")]
    [TestCase(null,           "unnamed")]
    public void Sanitize_Transforms_Correctly(string input, string expected)
        => Assert.That(IdSanitizer.Sanitize(input), Is.EqualTo(expected));

    [Test]
    public void Sanitize_Truncates_To64Chars()
    {
        var long100 = new string('a', 100);
        Assert.That(IdSanitizer.Sanitize(long100).Length, Is.EqualTo(64));
    }

    [TestCase("valid-id_123", true)]
    [TestCase("has space",   false)]
    [TestCase("",            false)]
    public void IsValid_ChecksCorrectly(string id, bool expected)
        => Assert.That(IdSanitizer.IsValid(id), Is.EqualTo(expected));
}
```

#### T-U-02 — NatsSubjects

```csharp
[TestFixture, Category("Unit")]
public class NatsSubjectsTests
{
    [Test]
    public void TelemetryGrid_FormatsCorrectly()
        => Assert.That(NatsSubjects.TelemetryGrid("Drone_Alpha"),
                       Is.EqualTo("se.telemetry.grid.Drone_Alpha"));

    [Test]
    public void CommandPbInject_FormatsCorrectly()
        => Assert.That(NatsSubjects.CommandPbInject("Drone_Alpha"),
                       Is.EqualTo("se.commands.pb.inject.Drone_Alpha"));
}
```

#### T-U-03 — GridTelemetryMsg MessagePack roundtrip

```csharp
[TestFixture, Category("Unit")]
public class GridTelemetryMsgTests
{
    [Test]
    public void MessagePack_RoundTrip_PreservesAllFields()
    {
        var msg = new GridTelemetryMsg
        {
            LogicalId = "Drone_Alpha", EntityId = 144115188075856001L,
            TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            PosX = 1234.56, PosY = -890.12, PosZ = 45678.9,
            VelX = 12.3, VelY = 0.0, VelZ = -5.6,
            PowerPct = 0.87f, BlockCount = 142, IsStatic = false
        };

        var bytes = MessagePackSerializer.Serialize(msg);
        var restored = MessagePackSerializer.Deserialize<GridTelemetryMsg>(bytes);

        Assert.That(restored.LogicalId,  Is.EqualTo(msg.LogicalId));
        Assert.That(restored.PosX,       Is.EqualTo(msg.PosX).Within(1e-9));
        Assert.That(restored.PowerPct,   Is.EqualTo(msg.PowerPct).Within(1e-4f));
        Assert.That(restored.IsStatic,   Is.EqualTo(msg.IsStatic));
        // Ключевая проверка: MessagePack должен быть МЕНЬШЕ JSON
        Assert.That(bytes.Length, Is.LessThan(200),
            "MessagePack payload larger than expected — check for Key attribute issues");
    }
}
```

#### T-U-04 — SpawnCommandDto JSON roundtrip

```csharp
[TestFixture, Category("Unit")]
public class SpawnCommandDtoTests
{
    [Test]
    public void Json_RoundTrip_GeneratesCommandId_And_PreservesFields()
    {
        var dto = new SpawnCommandDto
        {
            Blueprint = "TestGrid_Alpha",
            DisplayName = "My Ship",
            Position = new Vector3Dto { X = 1.0, Y = 2.0, Z = 3.0 }
        };

        var json = JsonSerializer.Serialize(dto);
        var restored = JsonSerializer.Deserialize<SpawnCommandDto>(json);

        Assert.That(restored.Blueprint,      Is.EqualTo("TestGrid_Alpha"));
        Assert.That(restored.Position.X,     Is.EqualTo(1.0));
        Assert.That(restored.CommandId,      Is.Not.EqualTo(Guid.Empty));
        Assert.That(restored.RequestedAt,    Is.GreaterThan(0));
    }
}
```

#### T-U-05 — TimeBudgetGuard

```csharp
[TestFixture, Category("Unit")]
public class TimeBudgetGuardTests
{
    [Test]
    public void Guard_NotExceeded_WhenFast()
    {
        using var guard = new TimeBudgetGuard(maxMs: 100);
        Assert.That(guard.Exceeded, Is.False);
    }

    [Test]
    public void Guard_Exceeded_AfterDelay()
    {
        using var guard = new TimeBudgetGuard(maxMs: 5);
        Thread.Sleep(20);
        Assert.That(guard.Exceeded, Is.True);
    }
}
```

---

### 2.3 Component Tests (Уровень 2)

**Проект:** `GridSpawner.Tests`  
**Запуск:** `dotnet test --filter "Category=Component"`  
**Требования:** Docker Compose запущен (NATS + TimescaleDB), SE **не нужен**

#### T-C-01 — BatchBuffer flush условия

```csharp
[TestFixture, Category("Component")]
public class BatchBufferTests
{
    [Test]
    public void Buffer_FlushesWhen_BatchSizeReached()
    {
        var flushed = new List<GridTelemetryMsg>();
        var writer = new MockTimescaleWriter(batch => flushed.AddRange(batch));
        var buffer = new BatchBuffer(batchSize: 5, maxAge: TimeSpan.FromSeconds(60));

        for (int i = 0; i < 5; i++)
            buffer.Add(new GridTelemetryMsg { LogicalId = $"grid-{i}" });

        Assert.That(buffer.ShouldFlush, Is.True);
        buffer.FlushAsync(writer).Wait();
        Assert.That(flushed, Has.Count.EqualTo(5));
    }

    [Test]
    public void Buffer_FlushesWhen_MaxAgeReached()
    {
        var buffer = new BatchBuffer(batchSize: 1000, maxAge: TimeSpan.FromMilliseconds(100));
        buffer.Add(new GridTelemetryMsg { LogicalId = "test" });
        Thread.Sleep(150);
        Assert.That(buffer.ShouldFlush, Is.True);
    }

    [Test]
    public void Buffer_IsEmpty_AfterFlush()
    {
        var writer = new MockTimescaleWriter(_ => { });
        var buffer = new BatchBuffer(batchSize: 1, maxAge: TimeSpan.FromSeconds(60));
        buffer.Add(new GridTelemetryMsg { LogicalId = "test" });
        buffer.FlushAsync(writer).Wait();
        Assert.That(buffer.ShouldFlush, Is.False);
    }
}
```

#### T-C-02 — TimescaleWriter реальная запись

```csharp
[TestFixture, Category("Component")]
public class TimescaleWriterTests
{
    // ⚠️ Пароль берётся из конфига — не хардкодить в репо
    private string _connStr => V2TestConfig.FromBuildConfig().DbConnectionString;

    [SetUp]
    public async Task CleanupTestData()
    {
        await using var conn = new NpgsqlConnection(_connStr);
        await conn.OpenAsync();
        await new NpgsqlCommand("DELETE FROM telemetry WHERE logical_id LIKE 'test-%'", conn)
            .ExecuteNonQueryAsync();
    }

    [Test]
    public async Task BulkInsert_WritesAllRecords()
    {
        var writer = new TimescaleWriter(new DbConnectionFactory(_connStr), NullLogger.Instance);
        var now = DateTime.UtcNow;
        var batch = Enumerable.Range(0, 10).Select(i => new GridTelemetryMsg
        {
            LogicalId = "test-grid-01", EntityId = 1000L + i,
            TimestampMs = new DateTimeOffset(now.AddSeconds(i)).ToUnixTimeMilliseconds(),
            PosX = i * 10.0, PowerPct = 0.9f, BlockCount = 50
        }).ToList();

        await writer.BulkInsertAsync(batch);

        await using var conn = new NpgsqlConnection(_connStr);
        await conn.OpenAsync();
        var count = (long)await new NpgsqlCommand(
            "SELECT COUNT(*) FROM telemetry WHERE logical_id='test-grid-01'", conn)
            .ExecuteScalarAsync();
        Assert.That(count, Is.EqualTo(10));
    }

    [Test]
    public async Task BulkInsert_Idempotent_OnDuplicates()
    {
        // Симулирует реконнект Consumer: одни и те же записи приходят дважды
        var writer = new TimescaleWriter(new DbConnectionFactory(_connStr), NullLogger.Instance);
        var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var batch = new List<GridTelemetryMsg>
        {
            new() { LogicalId="test-idem-01", EntityId=9999, TimestampMs=ts,
                    PowerPct=0.5f, BlockCount=10 }
        };

        await writer.BulkInsertAsync(batch);
        // Второй раз — не должно быть exception (ON CONFLICT DO NOTHING)
        await writer.BulkInsertAsync(batch);

        await using var conn = new NpgsqlConnection(_connStr);
        await conn.OpenAsync();
        var count = (long)await new NpgsqlCommand(
            "SELECT COUNT(*) FROM telemetry WHERE logical_id='test-idem-01'", conn)
            .ExecuteScalarAsync();
        Assert.That(count, Is.EqualTo(1), "Duplicate record was inserted instead of being ignored");
    }
}
```

#### T-C-03 — NATS pub/sub roundtrip с MessagePack

```csharp
[TestFixture, Category("Component")]
public class NatsRoundTripTests
{
    [Test]
    public async Task Telemetry_PublishedAndReceived_WithCorrectDeserialization()
    {
        using var conn = new ConnectionFactory().CreateConnection("nats://localhost:4222");

        var received = new TaskCompletionSource<GridTelemetryMsg>();
        using var sub = conn.SubscribeAsync("se.telemetry.grid.roundtrip-test",
            (_, args) =>
            {
                var msg = MessagePackSerializer.Deserialize<GridTelemetryMsg>(args.Message.Data);
                received.TrySetResult(msg);
            });

        var outgoing = new GridTelemetryMsg
            { LogicalId = "roundtrip-test", EntityId = 42L, PowerPct = 0.77f, BlockCount = 99 };
        conn.Publish("se.telemetry.grid.roundtrip-test", MessagePackSerializer.Serialize(outgoing));

        var result = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(result.LogicalId,  Is.EqualTo("roundtrip-test"));
        Assert.That(result.PowerPct,   Is.EqualTo(0.77f).Within(1e-4f));
        Assert.That(result.BlockCount, Is.EqualTo(99));
    }
}
```

#### T-C-04 — Gateway health endpoint

```csharp
[TestFixture, Category("Component")]
public class GatewayHealthTests
{
    [Test]
    public async Task Health_Returns_Ok_WhenNatsConnected()
    {
        var client = new HttpClient();
        client.DefaultRequestHeaders.Add("Authorization",
            $"Bearer {V2TestConfig.FromBuildConfig().ApiKey}");

        var response = await client.GetFromJsonAsync<JsonElement>(
            "http://localhost:9997/api/v2/health");

        Assert.That(response.GetProperty("gateway").GetString(), Is.EqualTo("ok"));
        Assert.That(response.GetProperty("nats").GetString(),    Is.EqualTo("connected"));
    }

    [Test]
    public async Task Health_Returns_200_WithoutAuth()
    {
        var client = new HttpClient();
        var response = await client.GetAsync("http://localhost:9997/api/v2/health");
        Assert.That((int)response.StatusCode, Is.EqualTo(200),
            "Health endpoint should be accessible without auth key");
    }

    [Test]
    public async Task Grids_Returns_401_WithoutAuth()
    {
        var client = new HttpClient();
        var response = await client.GetAsync("http://localhost:9997/api/v2/grids");
        Assert.That((int)response.StatusCode, Is.EqualTo(401));
    }
}
```

---

### 2.4 Integration Tests (Уровень 3) — с реальным SE

**Проект:** `GridSpawner.Tests.Integration`  
**Запуск:** `dotnet test --filter "Category=Integration" --timeout 300000`  
**Требования:** Docker Compose + SE запущен + Plugin задеплоен

> **⚠️ НУЖНО ОТ YEVHE — без этого тесты не запустить:**
> - Путь к тестовому шаблонному миру (пустой мир, PB включён, no mods)
> - Blueprint `TestGrid_v2_Single`: кокпит + батарея + PB + броня. Имя кокпита = уникальный human-readable ID
> - Blueprint `TestGrid_v2_Multi`: 2 грида через connector, у каждого свой кокпит
> - Blueprint `TestGrid_v2_Light`: минимум блоков (кокпит + батарея) для нагрузочного теста 20+ копий
> - Актуальный путь к папке `BlueprintsFolder` (куда плагин смотрит за SBC файлами)
>
> Все пути вписываются в `testing_tools/build-config.v2.json`

---

#### T-I-01 — Plugin Startup & NATS Connection

```
Цель: Плагин загружается и коннектится к NATS без ошибок.

Шаги:
1. Убедиться что Docker Compose запущен
2. Запустить SE через AutoWorldLoader с тестовым шаблоном мира
3. Подождать загрузки мира (≤ 3 минуты)
4. Проверить лог плагина + health endpoint

Ожидаемый результат:
✓ Лог содержит "NATS connected to nats://localhost:4222"
✓ Нет stack trace в логах
✓ GET /api/v2/health → {"gateway": "ok", "nats": "connected"}

Автоматизация: Да — NatsTestHarness.StartWorld() бросит TimeoutException если плагин не поднялся
```

---

#### T-I-02 — Telemetry Flow — Empty World

```
Цель: При пустом мире (нет гридов) телеметрия не публикуется.

Шаги:
1. Запустить SE с пустым тестовым миром
2. Подождать 10 секунд
3. Проверить NATS и TimescaleDB

Ожидаемый результат:
✓ Подписка se.telemetry.grid.* — 0 сообщений за 10 секунд
✓ SELECT COUNT(*) FROM telemetry = 0

Потенциальные проблемы:
⚠ Если в мире есть системные объекты/планеты — они не должны трекаться
⚠ Если GridTracker случайно захватывает чужие гриды — ложная телеметрия

Автоматизация: Да
```

---

#### T-I-03 — Spawn via NATS → Telemetry появляется в DB

```
Цель: Полный flow от команды до данных в TimescaleDB.

Шаги:
1. Опубликовать se.commands.spawn с blueprintName = "TestGrid_v2_Single"
   (имя blueprint предоставляет Yevhe)
2. Ждать spawned event с нашим command_id (max 30s)
3. Ждать 5 секунд (telemetry throttle + batch interval)
4. Запросить TimescaleDB

Ожидаемый результат:
✓ spawned event содержит наш command_id
✓ В grids таблице: одна запись с is_active=true
✓ В telemetry: ≥1 запись для этого logical_id
✓ pos_x, pos_y, pos_z ≈ запрошенным координатам (±2.0 — SE может чуть двинуть грид)
✓ block_count > 0 (Phantom Grid = 0 — критический баг)
✓ Timestamp: lag от NOW() < 10 секунд

Типичные проблемы (ожидается):
⚠ P1: Blueprint не найден → плагин логирует ошибку, spawned event НЕ приходит
  → Диагностика: проверить PluginConfig.BlueprintsFolder, имя файла .sbc
⚠ P2: Phantom Grid → block_count = 0 в телеметрии
  → Диагностика: PostSpawnFixup не сработал, проверить ConfigureBuilder()
⚠ P3: EntityId мутирует при первом physics tick → logical_id всё равно должен быть стабилен
  → Диагностика: LogicalIdTracker.GetOrCreateLogicalId() вызывается до первого тика?

Автоматизация: Да — NatsTestHarness.SpawnGrid()
```

---

#### T-I-04 — Logical ID Stability при переименовании грида

```
Цель: logical_id не меняется при переименовании DisplayName через PB скрипт.

Шаги:
1. Спавнить грид, записать logical_id из spawned event
2. Через PB inject: Me.CubeGrid.CustomName = "NewName_12345"
3. Подождать 5 секунд
4. Проверить telemetry в БД

Ожидаемый результат:
✓ Новые записи telemetry: тот же logical_id (не изменился)
✓ В grids таблице: по-прежнему одна запись для этого logical_id
✗ НЕ должна появляться запись с logical_id = "NewName_12345"

Потенциальные проблемы:
⚠ Если приоритет логики разрешения — DisplayName вместо кокпита, id изменится
  → Решение: убедиться что PB блок называется уникально в blueprint

Автоматизация: Частично (PB скрипт через NatsSpawnedGrid.InjectScript)
```

---

#### T-I-05 — PB Inject → Echo Log в NATS

```
Цель: Echo() вывод из PB перехватывается и публикуется в se.logs.pb.*

Шаги:
1. Спавнить грид с PB блоком (TestGrid_v2_Single)
2. Опубликовать se.commands.pb.inject.<logical_id>:
   code = 'public void Main(string arg) { Echo("TEST_MARKER_V2_OK_" + arg); }'
   auto_run = true, run_argument = "hello"
3. Ждать se.logs.pb.<logical_id> с маркером (max 15s)

Ожидаемый результат:
✓ Сообщение содержит "TEST_MARKER_V2_OK_hello"
✓ log_type = "echo"
✓ timestamp актуален (< 20 секунд от NOW)

Типичные проблемы (ожидается — вероятность ВЫСОКАЯ):
⚠ P1: PB после inject не запускается автоматически — нужен Recompile() перед Run()
⚠ P2: DetailedInfo не изменяется если Echo() выводит тот же текст что и раньше
  → Решение: всегда публиковать если PB успешно скомпилировался, не только при diff
⚠ P3: PropertiesChanged не fires если PB не компилируется (синтаксическая ошибка в тесте)
  → Диагностика: проверить compile_error лог
⚠ P4: PB блок не найден на гриде (blueprint не содержит PB)
  → Убедиться что TestGrid_v2_Single содержит PB блок

Автоматизация: Да — NatsSpawnedGrid.InjectScript() + WaitForEcho()
```

---

#### T-I-06 — Despawn → Телеметрия прекращается

```
Цель: После despawn команды грид больше не публикует телеметрию.

Шаги:
1. Спавнить грид, дождаться телеметрии
2. Зафиксировать timestamp последней записи
3. Опубликовать se.commands.despawn
4. Подождать despawned event (max 10s)
5. Подождать ещё 10 секунд
6. Проверить timestamp последней записи в БД

Ожидаемый результат:
✓ despawned event приходит в NATS
✓ В grids таблице: is_active = FALSE
✓ Timestamp последней записи в telemetry не обновился после despawn
✓ Старые данные НЕ удалены (история сохранена)

Типичные проблемы:
⚠ P1: grid.Close() вызван не на game thread → SE crash
  → Диагностика: проверить что DespawnCommandHandler.Execute() вызывается из MainThreadQueue
⚠ P2: GridTracker.CleanupDead() срабатывает до публикации despawned event
  → Решение: публиковать event ДО вызова CleanupDead

Автоматизация: Да
```

---

#### T-I-07 — NATS Disconnect Recovery (КРИТИЧЕСКИЙ ТЕСТ)

```
Цель: SE не зависает при отключении NATS, и автоматически восстанавливается.

Шаги:
1. Запустить SE + плагин, убедиться что телеметрия идёт (gap < 2s в DB)
2. Остановить NATS: docker stop <nats_container_name>
3. Подождать 15 секунд (наблюдать TPS в SE, должен остаться стабильным)
4. Запустить NATS снова: docker start <nats_container_name>
5. Подождать 60 секунд
6. Проверить что телеметрия возобновилась

Ожидаемый результат:
✓ SE TPS не падает ниже 50 во время отключения NATS
✓ Лог плагина: "NATS disconnected" → "NATS reconnected"  
✓ Через ~60с после рестарта NATS: новые записи в telemetry
✓ Gap в данных допустим (максимум = время отключения + reconnect delay)

Типичные проблемы (ожидается — САМАЯ ВЕРОЯТНАЯ ПРОБЛЕМА):
⚠ P1 (критический): NATS.Client.Publish() блокирует при disconnect
  → Проявляется как: SE зависает на N секунд = TPS падает до 0
  → Решение: Publish() ТОЛЬКО в NatsBackgroundPublisher потоке, НИКОГДА не в UpdateAfterSimulation
⚠ P2: NatsBackgroundPublisher thread крашится при reconnect exception
  → Решение: try/catch в publish loop, логировать и ждать reconnect
⚠ P3: OutboundQueue overflow (default 10000) → данные теряются
  → Поведение должно быть graceful: log warning о потере данных, НЕ crash

Автоматизация: Частично (docker stop/start можно скриптовать в тесте)
```

---

#### T-I-08 — GC Pressure Test — 10 гридов × 5 минут

```
Цель: Телеметрия 10 одновременных гридов не вызывает GC паузы.

⚠️ Нужен от Yevhe: Blueprint TestGrid_v2_Light (минимум блоков)

Шаги:
1. Спавнить 10 копий TestGrid_v2_Light в разных точках пространства
2. Запустить perfmon или dotnet-counters:
   dotnet-counters monitor --process-id <SE_PID> 
     System.Runtime[gc-heap-size,gen-0-gc-count,gen-1-gc-count,gen-2-gc-count]
3. Запустить в течение 5 минут
4. Проверить метрики GC

Ожидаемый результат (при TelemetryThrottleTicks=30):
✓ Gen0 GC: не чаще 2 раз в секунду
✓ Gen2 GC: не чаще 1 раза в минуту
✓ SE TPS: остаётся ≥ 58 при 60 TPS серверной настройке
✓ Grafana: telemetry для всех 10 гридов, без gap > 5 секунд

Косвенная Grafana-диагностика:
  SELECT time_bucket('10 seconds', time) AS t, COUNT(DISTINCT logical_id) AS grids
  FROM telemetry WHERE time > NOW() - INTERVAL '5m'
  GROUP BY t ORDER BY t;
  -- Должно быть стабильно 10 гридов в каждом бакете

Типичные проблемы:
⚠ Если в TelemetryHarvester каждый цикл создаёт new string() → Gen0 спам
  → Решение: использовать IMemoryOwner<byte> / ArrayPool в TelemetrySerializer

Автоматизация: Нет (требует ручного наблюдения за GC метриками)
```

---

#### T-I-09 — Grid Split → LogicalId Continuity

```
Цель: После разделения грида history в БД не рвётся.

⚠️ Нужен от Yevhe: Blueprint TestGrid_v2_Multi (два суб-грида через Connector)

Шаги:
1. Спавнить TestGrid_v2_Multi, дождаться телеметрии для обоих гридов
2. Записать оба logical_id
3. Через PB скрипт на главном кокпите: отключить Connector (grid split)
4. Подождать 10 секунд
5. Проверить grid_events и telemetry

Ожидаемый результат:
✓ se.events.grid.* содержит event_type: "split"
✓ Оба logical_id продолжают получать телеметрию (у каждого отдельного грида теперь свой кокпит)
✓ В grid_events: предыдущий entity_id указан в metadata
✓ В grids таблице: обе записи is_active=true

Типичные проблемы (ожидается):
⚠ P1 (вероятный): OnGridGroupCreated fires до того как кокпит нового грида инициализирован
  → LogicalId fallback на entity-<id>
  → Нужен механизм: через несколько тиков попробовать переразрешить logical_id
⚠ P2: Два грида с одинаковым именем кокпита → коллизия logical_id
  → Диагностика: в логах плагина должен быть warn "LogicalId collision detected"
  → Решение: добавить суффикс -2, -3 при коллизии

Автоматизация: Частично
```

---

#### T-I-10 — Multi-Grid Spawn Blueprint

```
Цель: Blueprint с N гридами создаёт N уникальных logical_id и N телеметрий.

Шаги:
1. Опубликовать se.commands.spawn с TestGrid_v2_Multi
2. Ждать spawned events (должно прийти 2)
3. Проверить уникальность logical_ids
4. Дождаться телеметрии для каждого

Ожидаемый результат:
✓ Количество spawned events = количеству гридов в blueprint (2)
✓ Каждый logical_id уникален
✓ В telemetry: отдельные строки для каждого logical_id

Типичные проблемы:
⚠ EntityId collision при RemapObjectBuilderCollection — редко, но бывает
⚠ Один из гридов — Phantom Grid (check: block_count = 0)
⚠ Spawned event публикуется только для первого грида, остальные молчат

Автоматизация: Да
```

---

#### T-I-11 — Gateway REST Spawn с Correlation Wait

```
Цель: POST /api/v2/spawn блокирует и возвращает результат после spawned event.

Шаги:
1. POST /api/v2/spawn (с Authorization header)
2. Засечь время ответа
3. Проверить тело ответа

Ожидаемый результат:
✓ HTTP 200 ответ через ≤ 10 секунд
✓ Тело: { logical_id, entity_id, position, spawned_at }
✓ logical_id совпадает с тем что пришёл в se.events.grid.*

Негативные сценарии:
✓ Если плагин не запущен / NATS не отвечает → HTTP 504 через 30 секунд
✓ Неверный blueprint → HTTP 504 (плагин не публикует spawned event)

Автоматизация: Да
```

---

#### T-I-12 — Gateway Auth Rejection

```
Цель: Все endpoint кроме /health требуют API Key.

Тест-кейсы:
1. GET /api/v2/grids — без Authorization header → 401
2. GET /api/v2/grids — с неверным ключом → 401
3. GET /api/v2/health — без ключа → 200 (открытый endpoint)
4. GET /api/v2/grids — с правильным ключом → 200

Автоматизация: Да (простейшие HTTP тесты)
```

---

### 2.5 End-to-End Scenarios (Уровень 4)

#### E2E-01: «Классический запуск» — 5–10 минут ручного теста

```
1. .\scripts\run.ps1 -World "путь_от_Yevhe"
2. Grafana Fleet Overview → 0 гридов
3. Node-RED → Spawn UI → отправить спавн TestGrid_v2_Single
4. Grafana → через 5-10 секунд: 1 грид в Fleet Overview
5. Node-RED → PB Inject UI → загрузить Hello World скрипт
6. Node-RED → Live Logs → видеть Echo() в реальном времени
7. Grafana Grid Detail → battery timeline + скорость
8. Node-RED → Despawn
9. Grafana → грид пропадает из Fleet Overview
```

#### E2E-02: «Устойчивость к отключению NATS»

```
1. 5 гридов активно → телеметрия в Grafana
2. docker stop <nats>
3. SE TPS мониторинг (должен оставаться ≥ 58)
4. Через 30с: docker start <nats>
5. Через 60с: Grafana снова показывает телеметрию
```

#### E2E-03: «Нагрузка — 20 гридов»

```
1. Batch spawn 20 × TestGrid_v2_Light
2. Grafana → 20 гридов, все с телеметрией
3. 5 минут наблюдения:
   - NATS monitoring http://localhost:8222: messages/sec
   - TimescaleDB: скорость вставки (должна быть ≥ 50 records/sec)
   - SE TPS: не ниже 55
4. Despawn всех 20
```

---

### 2.6 Таблица ожидаемых проблем

| # | Проблема | Вероятность | Тяжесть | Выявляется в | Превентивное решение |
|---|----------|-------------|---------|-------------|----------------------|
| P1 | NATS.Publish() блокирует game thread | 🔴 Высокая | 🔴 Критическая | T-I-07 | Publish ТОЛЬКО в фоновом потоке |
| P2 | GC давление от аллокаций в hot path | 🟡 Средняя | 🟡 Высокая | T-I-08 | MessagePack + ArrayPool |
| P3 | Phantom Grid (block_count=0) | 🟡 Средняя | 🔴 Критическая | T-I-03 | PostSpawnFixup из v1 |
| P4 | EntityId мутирует при dock/split | 🔴 Высокая | 🟡 Высокая | T-I-09 | LogicalIdTracker |
| P5 | PB PropertiesChanged не fires | 🟡 Средняя | 🟡 Высокая | T-I-05 | Polling fallback каждые N тиков |
| P6 | Multi-grid: один грид Phantom | 🟢 Низкая | 🟡 Высокая | T-I-10 | Проверять не null после Create |
| P7 | NATS.Client reconnect — блокирующий | 🟡 Средняя | 🔴 Критическая | T-I-07 | Reconnect options в NatsConnectionManager |
| P8 | OutboundQueue overflow при NATS down | 🟢 Низкая | 🟢 Средняя | T-I-07 | MaxSize limit + drop oldest с метрикой |
| P9 | LogicalId коллизия (два грида одно имя) | 🟡 Средняя | 🟡 Высокая | T-I-10 | Суффикс при коллизии + warn log |
| P10 | Grid split: кокпит недоступен сразу | 🔴 Высокая | 🟢 Средняя | T-I-09 | Retry resolve через несколько тиков |
| P11 | PB echo: PublishedInfo не меняется если текст одинаковый | 🔴 Высокая | 🟡 Высокая | T-I-05 | Публиковать по timestamp, не по diff |
| P12 | Consumer теряет данные при рестарте | 🟡 Средняя | 🟢 Средняя | T-C-02 | JetStream AckExplicit + ON CONFLICT DO NOTHING |

---

## Часть 3 — Testing Tools: SDK v2 + AutoWorldLoader v2

### 3.1 Размещение

```
d:\repos\SE.Plugins\MySpawnerController\v2\
└── testing_tools\
    ├── README.md                           # Быстрый старт для тестов
    ├── build-config.v2.example.json        # Шаблон конфига (пути — от Yevhe)
    ├── IntegrationTestingSDK.v2\           # NATS-адаптированный SDK
    │   ├── NatsTestHarness.cs
    │   ├── NatsSpawnedGrid.cs
    │   ├── NatsTestHarnessFactory.cs
    │   ├── Assertions\
    │   │   ├── NatsAssert.cs
    │   │   └── TimescaleAssert.cs
    │   └── Config\
    │       └── V2TestConfig.cs
    └── AutoWorldLoader.v2\                 # Расширение для нового шаблона мира
        ├── WorldTemplate.ext.cs            # Extension с новым enum значением
        └── GridSpawnerV2World.cs           # IWorldTemplate реализация
```

### 3.2 build-config.v2.example.json

```json
{
  "seBin64": "REPLACE_WITH_YOUR_SE_BIN64_PATH",
  "natsUrl": "nats://localhost:4222",
  "dbConnectionString": "Host=localhost;Port=5432;Database=se_telemetry;Username=se;Password=REPLACE",
  "apiKey": "REPLACE_WITH_YOUR_API_KEY",
  "gatewayBaseUrl": "http://localhost:9997",

  "testWorldTemplatePath": "REPLACE_WITH_PATH_FROM_YEVHE",
  "blueprintSingle": "REPLACE_WITH_BLUEPRINT_NAME_FROM_YEVHE",
  "blueprintMulti": "REPLACE_WITH_MULTI_GRID_BLUEPRINT_FROM_YEVHE",
  "blueprintLight": "REPLACE_WITH_LIGHT_BLUEPRINT_FROM_YEVHE",

  "spawnTimeoutSeconds": 30,
  "echoTimeoutSeconds": 15,
  "telemetrySettleSeconds": 5
}
```

### 3.3 NatsTestHarness.cs (полный скелет)

```csharp
/// <summary>
/// Test harness for GridSpawner v2 integration tests.
/// Uses NATS for communication (not HTTP like v1 SDK).
///
/// ТРЕБУЕТСЯ ОТ YEVHE:
///   worldTemplatePath в StartWorld() — путь к папке тестового мира
///   blueprintName в SpawnGrid() — имя .sbc файла (без расширения)
/// </summary>
public class NatsTestHarness : IDisposable
{
    private readonly V2TestConfig _config;
    private IConnection _nats;
    private WorldSession _session;

    public static NatsTestHarness Create(V2TestConfig config = null)
        => new(config ?? V2TestConfig.FromFile("build-config.v2.json"));

    private NatsTestHarness(V2TestConfig config) { _config = config; }

    /// <summary>
    /// Запускает SE с тестовым миром. Блокирует до готовности плагина (max 3 мин).
    /// worldTemplatePath — запросить у Yevhe.
    /// </summary>
    public void StartWorld(string worldTemplatePath, string sessionName)
    {
        _session = WorldLoader.CreateSession(worldTemplatePath, sessionName);

        var opts = ConnectionFactory.GetDefaultOptions();
        opts.Url = _config.NatsUrl;
        _nats = new ConnectionFactory().CreateConnection(opts);

        WaitForPluginReady(TimeSpan.FromMinutes(3));
    }

    private void WaitForPluginReady(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
                var json = client.GetStringAsync($"{_config.GatewayBaseUrl}/api/v2/health").Result;
                if (json.Contains("\"connected\"")) return;
            }
            catch { }
            Thread.Sleep(2000);
        }
        throw new TimeoutException(
            "Plugin did not connect to NATS. Check: " +
            "1) Docker Compose up, 2) Plugin deployed to Bin64/Plugins, 3) Plugin logs");
    }

    /// <param name="blueprintName">Имя blueprint без .sbc — запросить у Yevhe</param>
    public NatsSpawnedGrid SpawnGrid(string blueprintName, double x = 0, double y = 0, double z = 0)
    {
        var cmdId = Guid.NewGuid();
        var tcs = new TaskCompletionSource<GridEventMsg>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        using var sub = _nats.SubscribeAsync("se.events.grid.*", (_, args) =>
        {
            try
            {
                var evt = JsonSerializer.Deserialize<GridEventMsg>(args.Message.Data);
                if (evt?.CommandId == cmdId && evt.EventType == "spawned")
                    tcs.TrySetResult(evt);
            }
            catch { /* ignore deserialize errors from other events */ }
        });

        _nats.Publish(NatsSubjects.CommandSpawn, JsonSerializer.SerializeToUtf8Bytes(new SpawnCommandDto
        {
            CommandId = cmdId, Blueprint = blueprintName,
            DisplayName = $"Test_{blueprintName}_{cmdId:N8}",
            Position = new Vector3Dto { X = x, Y = y, Z = z }
        }));

        if (!tcs.Task.Wait(TimeSpan.FromSeconds(_config.SpawnTimeoutSeconds)))
            throw new TimeoutException(
                $"Spawn timed out after {_config.SpawnTimeoutSeconds}s. Blueprint='{blueprintName}'. " +
                $"Check plugin log at %APPDATA%\\SpaceEngineers\\GridSpawner_v2.log");

        var ev = tcs.Task.Result;
        return new NatsSpawnedGrid(ev.LogicalId, ev.EntityId, _nats, _config);
    }

    public void DespawnGrid(string logicalId)
    {
        _nats.Publish(NatsSubjects.CommandDespawn,
            JsonSerializer.SerializeToUtf8Bytes(new DespawnCommandDto { LogicalId = logicalId }));
    }

    public void StopWorld()
    {
        _session?.Dispose();
        _session = null;
    }

    public void Dispose()
    {
        _nats?.Close();
        _nats?.Dispose();
        _session?.Dispose();
    }
}
```

### 3.4 NatsAssert.cs

```csharp
public static class NatsAssert
{
    /// <summary>Ждёт сообщение удовлетворяющее предикату. Бросает AssertionException при timeout.</summary>
    public static T WaitForMessage<T>(IConnection conn, string subject,
        Func<T, bool> predicate = null, TimeSpan? timeout = null)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sub = conn.SubscribeAsync(subject, (_, args) =>
        {
            try
            {
                var msg = JsonSerializer.Deserialize<T>(args.Message.Data);
                if (predicate == null || predicate(msg)) tcs.TrySetResult(msg);
            }
            catch { }
        });

        var t = timeout ?? TimeSpan.FromSeconds(10);
        if (!tcs.Task.Wait(t))
            throw new AssertionException(
                $"No matching message on '{subject}' within {t.TotalSeconds}s");
        return tcs.Task.Result;
    }

    /// <summary>Убеждается что за указанное время сообщений НЕ было.</summary>
    public static void AssertNoMessages(IConnection conn, string subject, TimeSpan? window = null)
    {
        bool received = false;
        using var sub = conn.SubscribeAsync(subject, (_, _) => received = true);
        Thread.Sleep(window ?? TimeSpan.FromSeconds(3));
        Assert.That(received, Is.False, $"Unexpected message received on '{subject}'");
    }
}
```

### 3.5 TimescaleAssert.cs

```csharp
public static class TimescaleAssert
{
    public static GridTelemetrySnapshot GetLatest(string connStr, string logicalId)
    {
        using var conn = new NpgsqlConnection(connStr);
        conn.Open();
        using var cmd = new NpgsqlCommand(
            @"SELECT pos_x, pos_y, pos_z, power_pct, block_count, time
              FROM telemetry WHERE logical_id = @id ORDER BY time DESC LIMIT 1", conn);
        cmd.Parameters.AddWithValue("id", logicalId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new GridTelemetrySnapshot
        {
            PosX = r.GetDouble(0), PosY = r.GetDouble(1), PosZ = r.GetDouble(2),
            PowerPct = r.GetFloat(3), BlockCount = r.GetInt32(4), Timestamp = r.GetDateTime(5)
        };
    }

    public static void AssertTelemetryFresh(string connStr, string logicalId,
        TimeSpan maxAge = default)
    {
        maxAge = maxAge == default ? TimeSpan.FromSeconds(15) : maxAge;
        var snap = GetLatest(connStr, logicalId);
        Assert.That(snap, Is.Not.Null, $"No telemetry found for logical_id='{logicalId}'");
        Assert.That((DateTime.UtcNow - snap.Timestamp).TotalSeconds, Is.LessThan(maxAge.TotalSeconds),
            $"Telemetry stale: last record is {(DateTime.UtcNow - snap.Timestamp).TotalSeconds:F1}s old");
        Assert.That(snap.BlockCount, Is.GreaterThan(0),
            $"PHANTOM GRID detected: block_count=0 for '{logicalId}'");
    }
}
```

### 3.6 Команды запуска тестов

```powershell
# === Unit тесты — мгновенно, без инфраструктуры ===
dotnet test .\GridSpawner.Tests\ --filter "Category=Unit"

# === Component тесты — нужен Docker Compose ===
docker compose -f .\docker\docker-compose.yml up -d
dotnet test .\GridSpawner.Tests\ --filter "Category=Component"

# === Integration тесты — нужен SE + Docker + Plugin ===
# 1. Проверь что Docker запущен
docker compose ps

# 2. Собери и задеплой плагин
.\scripts\build.ps1

# 3. Убедись что testing_tools/build-config.v2.json заполнен
#    (пути к миру и blueprints от Yevhe)

# 4. Запуск
dotnet test .\testing_tools\IntegrationTestingSDK.v2\ `
    --filter "Category=Integration" `
    --timeout 300000 `
    --logger "trx;LogFileName=results\integration-$(Get-Date -f yyyyMMdd-HHmm).trx"

# === Конкретный тест ===
dotnet test --filter "FullyQualifiedName~PBInject_EchoAppearsInNats"

# === Только быстрые (без E2E и GC теста) ===
dotnet test --filter "Category=Integration&Category!=Slow"
```

---

## Часть 4 — Что запросить у Yevhe

> Без этих данных integration тесты не запустить. Добавь в `build-config.v2.json`:

```
📋 CHECKLIST ДЛЯ YEVHE:

□ 1. Путь к тестовому шаблонному миру:
      Пустой мир, PB включён, Experimental Mode ON, Autosave OFF, No mods
      Пример: C:\Users\yevhe\AppData\Roaming\SpaceEngineers\Saves\GS_TestWorld

□ 2. Blueprint TestGrid_v2_Single:
      Состав: 1× кокпит (имя уникальное, e.g. "Alpha_Cockpit") + 1× батарея + 1× PB + броня
      Имя файла .sbc: ???
      (Blueprint кладётся в PluginConfig.BlueprintsFolder)

□ 3. Blueprint TestGrid_v2_Multi:
      Два суб-грида соединённых через Connector
      У каждого свой кокпит с уникальным именем
      Имя файла .sbc: ???

□ 4. Blueprint TestGrid_v2_Light:
      Минимум блоков: 1× кокпит + 1× батарея (никакого PB, никаких сложных блоков)
      Для нагрузочного теста — 20+ копий одновременно
      Имя файла .sbc: ???

□ 5. Путь к папке BlueprintsFolder:
      Куда плагин смотрит за .sbc файлами
      Пример: %APPDATA%\SpaceEngineers\Blueprints\local
      Актуальный путь: ???

□ 6. Если у тебя уже есть тестовые миры из v1 SDK — 
      они могут подойти. Сообщи их пути.
```
