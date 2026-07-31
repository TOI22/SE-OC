# GridSpawner.Plugin v2 — Design Document

---

## 1. Обзор компонента

`GridSpawner.Plugin` — это VRage Plugin (.NET Framework 4.8), загружаемый Space Engineers. В v2 плагин выполняет роль **«умного моста»**: он переходит от HTTP-сервера к NATS Publisher/Subscriber, сохраняя при этом все критически важные инварианты v1 (SE API — только на game thread, non-blocking UpdateAfterSimulation).

**Что делает плагин:**
- Собирает телеметрию гридов → публикует в NATS (MessagePack)
- Перехватывает Echo() из PB → публикует в NATS (JSON)
- Слушает события движка (split, merge, dock) → публикует в NATS
- Подписывается на NATS commands → ставит в очередь на game thread
- Выполняет spawn/despawn/PB inject на game thread

**Что плагин НЕ делает:**
- Не хранит историю (это TimescaleDB)
- Не содержит HTTP-сервер (это Gateway)
- Не рендерит UI (это Grafana/Node-RED)

---

## 2. Структура проекта

```
GridSpawner.Plugin/
├── Plugin.cs                          # IPlugin entry point
├── SessionComponent.cs                # Composition Root, game loop
│
├── Nats/
│   ├── NatsConnectionManager.cs       # NATS lifecycle, reconnection
│   ├── NatsBackgroundPublisher.cs     # Background thread: queue → NATS publish
│   └── NatsCommandSubscriber.cs       # Background thread: NATS → command queue
│
├── Telemetry/
│   ├── TelemetryHarvester.cs          # Сбор данных гридов (game thread)
│   └── TelemetrySerializer.cs         # MessagePack сериализация (zero-alloc)
│
├── Events/
│   ├── GridEventHarvester.cs          # Подписка на SE engine events
│   └── GridEventPublisher.cs          # Форматирование и отправка в outbound queue
│
├── Commands/
│   ├── CommandDispatcher.cs           # Роутинг команд по типу
│   ├── SpawnCommandHandler.cs         # Обработчик se.commands.spawn
│   ├── DespawnCommandHandler.cs       # Обработчик se.commands.despawn
│   ├── PBInjectCommandHandler.cs      # Обработчик se.commands.pb.inject.*
│   └── PBRunCommandHandler.cs         # Обработчик se.commands.pb.run.*
│
├── Grid/
│   ├── LogicalIdTracker.cs            # EntityId ↔ LogicalId маппинг
│   ├── GridTracker.cs                 # In-memory реестр активных гридов (из v1)
│   ├── BlueprintDeserializer.cs       # SBC XML parsing (из v1, без изменений)
│   ├── PostSpawnFixup.cs              # Phantom grid mitigation (из v1)
│   └── GridEventListener.cs           # OnGridGroupCreated/Destroyed listener
│
├── PB/
│   ├── PBLogInterceptor.cs            # Перехват DetailedInfo изменений
│   └── PBService.cs                   # Inject code, Run, Recompile
│
├── Infrastructure/
│   ├── MainThreadQueue.cs             # ConcurrentQueue<Action> (command queue)
│   ├── OutboundQueue.cs               # ConcurrentQueue<NatsMessage> (publish queue)
│   ├── TimeBudgetGuard.cs             # Time-boxing для drain очереди команд
│   └── PluginLogger.cs                # MEL + Serilog sink wrapper
│
└── Configuration/
    └── PluginConfig.cs                # AppConfig расширение для NATS settings
```

---

## 3. Жизненный цикл плагина

```mermaid
sequenceDiagram
    participant SE as Space Engineers
    participant P as Plugin.cs
    participant SC as SessionComponent
    participant NATS as NatsConnectionManager
    participant PUB as NatsBackgroundPublisher
    participant SUB as NatsCommandSubscriber

    Note over SE,SUB: Phase 1 — Plugin Discovery
    SE->>P: Load assembly
    SE->>P: new Plugin()
    SE->>P: Init(game)
    P->>P: ConfigureLogging()

    Note over SE,SUB: Phase 2 — World Load
    SE->>SC: Create SessionComponent (via [MySessionComponentDescriptor])
    SC->>SC: LoadConfig()
    SC->>NATS: ConnectAsync()
    NATS-->>SC: Connected
    SC->>SUB: Start() [background thread]
    SUB->>NATS: Subscribe(se.commands.>)
    SC->>PUB: Start() [background thread]
    SC->>SC: RegisterGridEventListeners()
    SC->>SC: Ready

    Note over SE,SUB: Phase 3 — Game Loop
    loop Every tick
        SE->>SC: UpdateAfterSimulation()
        SC->>SC: DrainCommandQueue() [time-boxed]
        SC->>SC: TelemetryHarvest() [throttled, every N ticks]
        SC->>SC: CleanupDeadGrids() [throttled]
    end

    Note over SE,SUB: Phase 4 — Unload
    SE->>P: Dispose()
    SE->>SC: UnloadData()
    SC->>SUB: Stop()
    SC->>PUB: Stop() [drain remaining]
    SC->>NATS: Disconnect()
```

---

## 4. Threading Model (детально)

### 4.1 Game Main Thread

**UpdateAfterSimulation()** выполняется каждый тик (~16ms при 60 TPS):

```csharp
public override void UpdateAfterSimulation()
{
    // 1. Drain command queue (time-boxed)
    using var budget = new TimeBudgetGuard(maxMs: 5);
    while (!budget.Exceeded && _commandQueue.TryDequeue(out var cmd))
    {
        cmd.Execute();  // SE API calls (spawn, PB inject, etc.)
    }

    // 2. Telemetry harvest (throttled)
    _tickCounter++;
    if (_tickCounter % TelemetryThrottleTicks == 0)
    {
        _telemetryHarvester.Harvest(_outboundQueue);
    }

    // 3. Cleanup (throttled, every ~600 ticks = 10s)
    if (_tickCounter % CleanupThrottleTicks == 0)
    {
        _gridTracker.CleanupDead();
    }
}
```

### 4.2 NATS Publisher Thread

```csharp
// Запускается как Task.Run в фоне
private async Task PublishLoop(CancellationToken ct)
{
    while (!ct.IsCancellationRequested)
    {
        while (_outboundQueue.TryDequeue(out var msg))
        {
            try
            {
                _natsConnection.Publish(msg.Subject, msg.Payload);
            }
            catch (NATSConnectionClosedException)
            {
                // Reconnect handled by NatsConnectionManager
                await Task.Delay(100, ct);
                break;
            }
        }
        await Task.Delay(1, ct);  // yield CPU when queue empty
    }
}
```

### 4.3 NATS Subscriber Thread

```csharp
private void SubscribeLoop(CancellationToken ct)
{
    _subscription = _natsConnection.SubscribeAsync("se.commands.>", (sender, args) =>
    {
        // This callback runs on NATS thread pool
        var cmd = _dispatcher.Deserialize(args.Message);
        if (cmd != null)
        {
            // Enqueue for game thread execution — non-blocking
            _commandQueue.Enqueue(cmd);
        }
    });
}
```

---

## 5. Компоненты (детально)

### 5.1 `NatsConnectionManager`

**Ответственность:** Управление жизненным циклом NATS-соединения с автоматическим реконнектом.

```csharp
public class NatsConnectionManager : IDisposable
{
    private IConnection _connection;
    private readonly PluginConfig _config;

    public IConnection Connection => _connection 
        ?? throw new InvalidOperationException("NATS not connected");

    public void Connect()
    {
        var opts = ConnectionFactory.GetDefaultOptions();
        opts.Url = _config.NatsUrl;
        opts.User = _config.NatsUser;
        opts.Password = _config.NatsPassword;
        opts.MaxReconnect = -1;                    // Infinite reconnect
        opts.ReconnectWait = 2000;                 // 2s between attempts
        opts.DisconnectedEventHandler = OnDisconnected;
        opts.ReconnectedEventHandler = OnReconnected;
        opts.AsyncErrorEventHandler = OnError;

        _connection = new ConnectionFactory().CreateConnection(opts);
    }

    private void OnDisconnected(object sender, ConnEventArgs args)
    {
        PluginLogger.Warn("NATS disconnected. Outbound queue accumulating...");
        // Publisher thread will wait and retry
    }
}
```

### 5.2 `TelemetryHarvester`

**Ответственность:** Сбор данных гридов на game thread, запись сериализованных байт в outbound queue.

```csharp
public class TelemetryHarvester
{
    private readonly GridTracker _gridTracker;
    private readonly LogicalIdTracker _logicalIdTracker;
    private readonly OutboundQueue _outboundQueue;

    // Reusable buffer — избегаем аллокаций
    private readonly MessagePackWriter _mpWriter;

    public void Harvest()
    {
        foreach (var grid in _gridTracker.ActiveGrids)
        {
            if (grid == null || grid.Closed) continue;

            var logicalId = _logicalIdTracker.GetLogicalId(grid.EntityId);
            var subject = $"se.telemetry.grid.{logicalId}";

            // Сериализуем прямо в ArrayPool-буфер
            var bytes = TelemetrySerializer.Serialize(grid, logicalId);
            _outboundQueue.Enqueue(subject, bytes);
        }
    }
}
```

### 5.3 `LogicalIdTracker`

**Ответственность:** Поддержка стабильного логического ID поверх нестабильного `EntityId`.

```csharp
public class LogicalIdTracker
{
    // EntityId → LogicalId
    private readonly ConcurrentDictionary<long, string> _entityToLogical = new();
    // LogicalId → EntityId (для команд по имени)
    private readonly ConcurrentDictionary<string, long> _logicalToEntity = new();

    public void RegisterGridEvents()
    {
        MyAPIGateway.GridGroups.OnGridGroupCreated += OnGridGroupCreated;
        MyAPIGateway.GridGroups.OnGridGroupDestroyed += OnGridGroupDestroyed;
    }

    public string GetOrCreateLogicalId(IMyCubeGrid grid)
    {
        if (_entityToLogical.TryGetValue(grid.EntityId, out var existing))
            return existing;

        var logicalId = ResolveLogicalId(grid);
        _entityToLogical[grid.EntityId] = logicalId;
        _logicalToEntity[logicalId] = grid.EntityId;
        return logicalId;
    }

    private string ResolveLogicalId(IMyCubeGrid grid)
    {
        // Priority 1: CustomData "LogicalId=xxx" в главном кокпите
        var cockpit = FindMainCockpit(grid);
        if (cockpit != null)
        {
            var customData = cockpit.CustomData;
            var match = Regex.Match(customData, @"LogicalId=([A-Za-z0-9_\-]+)");
            if (match.Success) return match.Groups[1].Value;

            // Priority 2: Имя кокпита
            if (!string.IsNullOrWhiteSpace(cockpit.CustomName))
                return Sanitize(cockpit.CustomName);
        }

        // Priority 3: DisplayName грида
        if (!string.IsNullOrWhiteSpace(grid.DisplayName))
            return Sanitize(grid.DisplayName);

        // Fallback
        return $"entity-{grid.EntityId}";
    }

    private static string Sanitize(string raw)
        => Regex.Replace(raw, @"[^A-Za-z0-9_\-]", "_").TrimEnd('_')[..Math.Min(raw.Length, 64)];
}
```

### 5.4 `TimeBudgetGuard`

**Ответственность:** Предотвращение блокировки game thread при большой очереди команд.

```csharp
public struct TimeBudgetGuard : IDisposable
{
    private readonly long _deadline;

    public TimeBudgetGuard(int maxMs)
    {
        _deadline = Stopwatch.GetTimestamp() + 
                    (long)(maxMs * Stopwatch.Frequency / 1000.0);
    }

    public bool Exceeded => Stopwatch.GetTimestamp() >= _deadline;

    public void Dispose() { }
}
```

### 5.5 `PBLogInterceptor`

**Ответственность:** Перехват Echo()-вывода из PB без polling.

```csharp
public class PBLogInterceptor
{
    private readonly OutboundQueue _outboundQueue;
    private readonly LogicalIdTracker _logicalIdTracker;
    private readonly Dictionary<long, string> _lastKnownDetailedInfo = new();

    public void AttachToGrid(IMyCubeGrid grid)
    {
        var blocks = new List<IMyTerminalBlock>();
        grid.GetTerminalSystem().GetBlocksOfType<IMyProgrammableBlock>(blocks);

        foreach (IMyProgrammableBlock pb in blocks.OfType<IMyProgrammableBlock>())
        {
            pb.PropertiesChanged += (block) => OnPBChanged(pb);
        }
    }

    private void OnPBChanged(IMyProgrammableBlock pb)
    {
        // Этот callback может вызываться с game thread
        var current = pb.DetailedInfo;
        if (_lastKnownDetailedInfo.TryGetValue(pb.EntityId, out var prev) && prev == current)
            return;

        _lastKnownDetailedInfo[pb.EntityId] = current;

        var logicalId = _logicalIdTracker.GetLogicalId(pb.CubeGrid.EntityId);
        var subject = $"se.logs.pb.{logicalId}";
        var payload = BuildLogPayload(pb, current, logicalId);
        _outboundQueue.Enqueue(subject, payload);
    }
}
```

### 5.6 `SpawnCommandHandler`

**Ответственность:** Выполнение спавна на game thread (перенесено из v1 SpawnService).

```csharp
public class SpawnCommandHandler : ICommandHandler
{
    public string SubjectPattern => "se.commands.spawn";

    // Вызывается на NATS thread — только десериализация
    public MainThreadCommand Deserialize(Msg natsMsg)
    {
        var req = JsonSerializer.Deserialize<SpawnCommandDto>(natsMsg.Data);
        return new SpawnCommand(req, _blueprintDeserializer, _gridTracker, _logicalIdTracker, _outboundQueue);
    }
}

// Выполняется на game thread
public class SpawnCommand : MainThreadCommand
{
    public override void Execute()
    {
        // Всё то же что в v1 SpawnService, но результат идёт в NATS, не в TCS
        var gridBuilders = _deserializer.Deserialize(_req.Blueprint);
        MyAPIGateway.Entities.RemapObjectBuilderCollection(gridBuilders);
        
        foreach (var gb in gridBuilders)
        {
            ConfigureBuilder(gb, _req.Position.ToVector3D());
            var entity = MyAPIGateway.Entities.CreateFromObjectBuilderAndAdd(gb);
            var grid = entity as MyCubeGrid;
            if (grid == null) continue;

            PostSpawnFixup.Apply(grid);
            _gridTracker.Track(grid);
            var logicalId = _logicalIdTracker.GetOrCreateLogicalId(grid);
            
            // Публикуем событие spawned
            var evt = BuildSpawnedEvent(grid, logicalId, _req.CommandId);
            _outboundQueue.Enqueue($"se.events.grid.{logicalId}", evt);
        }
    }
}
```

---

## 6. Конфигурация плагина

**`%APPDATA%\SpaceEngineers\GridSpawnerV2.json`:**

```json
{
  "natsUrl": "nats://localhost:4222",
  "natsUser": "se_plugin",
  "natsPassword": "***",
  "telemetryThrottleTicks": 30,
  "commandQueueMaxDrainMs": 5,
  "outboundQueueMaxSize": 10000,
  "blueprintsFolder": "%APPDATA%\\SpaceEngineers\\Blueprints\\local",
  "maxBlueprintFileSizeBytes": 52428800,
  "maxGridsPerBlueprint": 50,
  "logLevel": "Information",
  "logFilePath": "%APPDATA%\\SpaceEngineers\\GridSpawner_v2.log"
}
```

---

## 7. Сохранённые решения из v1

| Компонент v1 | Статус в v2 | Примечание |
|-------------|-------------|------------|
| `BlueprintDeserializer` | ✅ Без изменений | `VRage.ObjectBuilders.Private.MyObjectBuilderSerializerKeen.DeserializeXML` по-прежнему единственный рабочий способ |
| `PostSpawnFixup` | ✅ Без изменений | `CreatePhysics=true`, `Editable=true` и `DestructibleBlocks=true` критичны против Phantom Grid |
| `GridTracker` | ✅ Рефакторинг | Добавлен `LogicalIdTracker`, CleanupDead сохранён |
| `MainThreadTask` | ✅ Рефакторинг | Переименован в `MainThreadCommand`, паттерн тот же |
| `TerminalBlockService` | ✅ Выделен в `IBlockService` | PB операции выделены в отдельный `IPBService` |

---

## 8. Known Constraints (.NET Framework 4.8)

| Ограничение | Решение |
|-------------|---------|
| `NATS.Net` v2 требует .NET 6+ | Используем `NATS.Client` v1.x (поддерживает .NET 4.6+) |
| `System.Text.Json` отсутствует в .NET 4.8 нативно | Добавляем NuGet пакет `System.Text.Json` (работает на .NET 4.8 как backport) |
| `MessagePack-CSharp` требует .NET Standard 2.0 | Используем `MessagePack` v2.x, таргет `netstandard2.0` в Shared |
| `Serilog.Sinks.File` | Совместим с .NET 4.8 ✅ |
| `async/await` в .NET 4.8 | Работает, но без `IAsyncEnumerable`. Используем `Task.Run` + `CancellationToken` |
