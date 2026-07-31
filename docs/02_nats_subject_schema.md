# NATS Subject Schema — GridSpawner v2

---

## 1. Обзор

NATS JetStream — центральная шина данных GridSpawner v2. Все коммуникации между SE Plugin, Consumer, Gateway и Node-RED идут через строго типизированные **subjects** (топики).

Иерархия построена по принципу: `<домен>.<тип>.<сущность>.<идентификатор>`

---

## 2. Полная схема subjects

```
se.
├── telemetry.
│   └── grid.<logical_id>          # Высокочастотная физика/состояние грида
│
├── events.
│   └── grid.<logical_id>          # Разовые события жизненного цикла грида
│
├── logs.
│   └── pb.<logical_id>            # Echo() вывод из Programmable Block
│
└── commands.
    ├── spawn                       # Запрос на создание грида
    ├── despawn                     # Запрос на удаление грида
    └── pb.
        ├── inject.<logical_id>     # Загрузка C# кода в PB
        └── run.<logical_id>        # Запуск PB с аргументом
```

---

## 3. Подробное описание subjects

### 3.1 `se.telemetry.grid.<logical_id>`

**Направление:** Plugin → Consumer / Grafana / Node-RED  
**Частота:** Каждые 30–60 тиков (~0.5–1 сек при 60 TPS)  
**Сериализация:** **MessagePack** (binary, zero-alloc)  
**JetStream:** Да, retention = 1 час (не нужна вся история в брокере, она идёт в TimescaleDB)

**Payload (MessagePack schema):**

```
GridTelemetryMsg {
    logical_id:   string     // Логический ID грида (имя кокпита или GUID)
    entity_id:    int64      // Текущий SE EntityId (может меняться)
    timestamp:    int64      // Unix timestamp ms (UTC)
    pos_x:        float64
    pos_y:        float64
    pos_z:        float64
    vel_x:        float64    // LinearVelocity
    vel_y:        float64
    vel_z:        float64
    ang_vel_x:    float64    // AngularVelocity
    ang_vel_y:    float64
    ang_vel_z:    float64
    power_pct:    float32    // Заряд батарей 0.0–1.0
    block_count:  int32
    is_static:    bool
}
```

**Пример (JSON-представление для читаемости):**
```json
{
  "logical_id": "Drone_Alpha",
  "entity_id": 144115188075856001,
  "timestamp": 1722370800000,
  "pos_x": 1234.56, "pos_y": -890.12, "pos_z": 45678.9,
  "vel_x": 12.3, "vel_y": 0.0, "vel_z": -5.6,
  "ang_vel_x": 0.01, "ang_vel_y": 0.0, "ang_vel_z": 0.0,
  "power_pct": 0.87,
  "block_count": 142,
  "is_static": false
}
```

---

### 3.2 `se.events.grid.<logical_id>`

**Направление:** Plugin → All subscribers  
**Частота:** Событийно (редко)  
**Сериализация:** JSON (`System.Text.Json`)  
**JetStream:** Да, retention = 7 дней

**Payload:**

```json
{
  "logical_id": "Drone_Alpha",
  "entity_id": 144115188075856001,
  "event_type": "spawned",          // spawned | despawned | split | merged | docked | undocked
  "timestamp": 1722370800000,
  "metadata": {
    "blueprint": "TestGrid_SingleConnector",
    "display_name": "Drone Alpha",
    "owner_id": 0,
    "previous_entity_id": null      // для split/merge: предыдущий entity_id
  }
}
```

**Типы событий (`event_type`):**

| Значение | Когда публикуется |
|----------|-------------------|
| `spawned` | Успешный спавн грида |
| `despawned` | Удаление грида (Delete / CloseGrid) |
| `split` | Разделение грида (Grid Split) |
| `merged` | Слияние гридов (Merge Block) |
| `docked` | Стыковка через коннектор |
| `undocked` | Отстыковка |

---

### 3.3 `se.logs.pb.<logical_id>`

**Направление:** Plugin → Loki Forwarder / Node-RED  
**Частота:** При каждом Echo() вызове или ошибке компиляции PB  
**Сериализация:** JSON  
**JetStream:** Да, retention = 24 часа

**Payload:**

```json
{
  "logical_id": "Drone_Alpha",
  "entity_id": 144115188075856001,
  "pb_block_name": "Script Controller",
  "timestamp": 1722370800000,
  "log_type": "echo",               // echo | compile_error | runtime_error
  "message": "Speed: 12.3 m/s\nBattery: 87%"
}
```

**Типы логов:**

| `log_type` | Источник |
|------------|---------|
| `echo` | `IMyProgrammableBlock.DetailedInfo` (вывод Echo()) |
| `compile_error` | Ошибка компиляции при загрузке скрипта |
| `runtime_error` | Runtime исключение внутри PB |

---

### 3.4 `se.commands.spawn`

**Направление:** Gateway / Node-RED → Plugin  
**Частота:** По запросу  
**Сериализация:** JSON  
**JetStream:** Да, retention = 1 час, MaxPending = 100

**Payload:**

```json
{
  "command_id": "uuid-v4",          // Для correlation response
  "blueprint": "TestGrid_Alpha",    // Имя файла в BlueprintsFolder (без .sbc)
  "display_name": "My Ship",        // Отображаемое имя в игре
  "position": {
    "x": 0.0,
    "y": 0.0,
    "z": 0.0
  },
  "orientation": {                  // Опционально
    "forward": { "x": 0, "y": 0, "z": -1 },
    "up": { "x": 0, "y": 1, "z": 0 }
  },
  "owner_id": 0,                    // Steam ID владельца, 0 = no owner
  "requested_at": 1722370800000
}
```

**Response** публикуется в `se.events.grid.<логический_id>` с `event_type: "spawned"` + `command_id` в metadata для correlation.

---

### 3.5 `se.commands.despawn`

**Направление:** Gateway / Node-RED → Plugin  
**Сериализация:** JSON

**Payload:**
```json
{
  "command_id": "uuid-v4",
  "logical_id": "Drone_Alpha",      // Логический ID для поиска
  "entity_id": null,                // Опционально: прямой EntityId
  "reason": "cleanup"               // Произвольная строка для логов
}
```

---

### 3.6 `se.commands.pb.inject.<logical_id>`

**Направление:** Gateway / Node-RED → Plugin  
**Сериализация:** JSON

**Payload:**
```json
{
  "command_id": "uuid-v4",
  "logical_id": "Drone_Alpha",
  "pb_block_name": "Script Controller",  // Имя PB блока, null = первый PB на гриде
  "code": "public void Main(string arg) { Echo(\"Hello World\"); }",
  "auto_run": true,                       // Запустить PB после загрузки кода
  "run_argument": ""
}
```

---

### 3.7 `se.commands.pb.run.<logical_id>`

**Направление:** Gateway / Node-RED → Plugin  
**Сериализация:** JSON

**Payload:**
```json
{
  "command_id": "uuid-v4",
  "logical_id": "Drone_Alpha",
  "pb_block_name": null,   // null = первый PB
  "argument": "start"
}
```

---

## 4. JetStream Streams Configuration

| Stream Name | Subjects | Retention | MaxAge | MaxBytes | Replicas |
|-------------|----------|-----------|--------|----------|----------|
| `SE_TELEMETRY` | `se.telemetry.>` | WorkQueue | 1h | 512MB | 1 |
| `SE_EVENTS` | `se.events.>` | Limits | 7d | 100MB | 1 |
| `SE_LOGS` | `se.logs.>` | Limits | 24h | 200MB | 1 |
| `SE_COMMANDS` | `se.commands.>` | WorkQueue | 1h | 10MB | 1 |

> **WorkQueue** retention: сообщение удаляется из стрима после того, как одним Consumer оно acknowledged. Подходит для команд (spawn, inject).
>
> **Limits** retention: сообщение хранится до истечения MaxAge или MaxBytes. Подходит для событий и логов.

---

## 5. Wildcards для подписчиков

| Паттерн подписки | Кто использует |
|-----------------|----------------|
| `se.telemetry.grid.*` | Telemetry Consumer (→ TimescaleDB) |
| `se.events.grid.*` | Grafana, Node-RED |
| `se.logs.pb.*` | Loki Forwarder, Node-RED Live Logs |
| `se.commands.>` | SE Plugin (все команды) |

---

## 6. Naming Convention для `logical_id`

Логический ID определяется по приоритету:
1. Значение `CustomData` ключа `LogicalId=<value>` в главном кокпите грида
2. Значение `CustomName` (DisplayName) главного кокпита
3. Значение `DisplayName` самого грида
4. `entity-<EntityId>` (fallback, нежелателен)

**Требования к logical_id:**
- Только `[a-zA-Z0-9_-]` символы
- Максимум 64 символа
- Уникален в рамках одной сессии (плагин логирует warn при коллизии)

---

## 7. Sequence: Command Flow (Spawn)

```mermaid
sequenceDiagram
    participant GW as Gateway REST
    participant NATS as NATS JetStream
    participant SUB as Plugin NATS Subscriber
    participant MT as Game Main Thread
    participant EVT as se.events.grid.*

    GW->>NATS: Publish se.commands.spawn {command_id, blueprint, position}
    NATS-->>SUB: Deliver message
    SUB->>SUB: Deserialize JSON
    SUB->>MT: Enqueue MainThreadTask(SpawnAction)

    Note over MT: Next UpdateAfterSimulation()
    MT->>MT: DeserializeBlueprint()
    MT->>MT: RemapObjectBuilderCollection()
    MT->>MT: CreateFromObjectBuilderAndAdd()
    MT->>MT: PostSpawnFixup.Apply()
    MT->>MT: LogicalIdTracker.Register()
    MT->>NATS: Publish se.events.grid.<logical_id> {event_type: "spawned", command_id}

    NATS-->>GW: (optional) consume event for HTTP response correlation
```

---

## 8. Telemetry Flow

```mermaid
sequenceDiagram
    participant MT as Game Main Thread
    participant OQ as "ConcurrentQueue<byte[]>"
    participant NPT as NATS Publisher Thread
    participant NATS as NATS JetStream
    participant TC as Telemetry Consumer
    participant DB as TimescaleDB

    loop Every 30-60 ticks
        MT->>MT: TelemetryHarvester.Collect()
        MT->>MT: MessagePack.Serialize(GridTelemetryMsg)
        MT->>OQ: Enqueue(bytes)  ← non-blocking
    end

    loop Continuously (background thread)
        NPT->>OQ: TryDequeue()
        OQ-->>NPT: bytes
        NPT->>NATS: connection.Publish("se.telemetry.grid.<id>", bytes)
    end

    loop Batch (500 records or 2 seconds)
        TC->>NATS: Subscribe se.telemetry.grid.*
        NATS-->>TC: messages
        TC->>TC: Buffer.Add(Deserialize(bytes))
        TC->>DB: COPY bulk insert
    end
```
