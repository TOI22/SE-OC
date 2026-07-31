# Gateway REST — Design Document

---

## 1. Обзор

`GridSpawner.Gateway` — лёгкий HTTP-сервис (.NET 8 / ASP.NET Core), который предоставляет **тонкий REST-прокси** над NATS. Он не содержит бизнес-логики и не общается с SE Plugin напрямую.

**Для чего нужен Gateway:**
- Совместимость с инструментами, которые умеют только HTTP (curl, PowerShell скрипты)
- Swagger UI для разработки и отладки
- Единая точка входа с аутентификацией (API Key)
- Синхронная семантика для клиентов: клиент отправил → подождал ответа (Gateway ждёт событие из NATS)

**Что Gateway НЕ делает:**
- Не хранит состояние гридов (читает из NATS или TimescaleDB через query-сервис)
- Не управляет Blueprint-файлами напрямую
- Не является primary интерфейсом в продакшне (Node-RED/Grafana — основной UI)

---

## 2. Структура проекта

```
GridSpawner.Gateway/
├── Program.cs                         # Точка входа, DI, pipeline
├── Controllers/
│   ├── HealthController.cs            # GET /api/v2/health
│   ├── SpawnController.cs             # POST /api/v2/spawn, DELETE /api/v2/grids/{id}
│   ├── BlueprintsController.cs        # GET /api/v2/blueprints
│   ├── GridsController.cs             # GET /api/v2/grids, GET /api/v2/grids/{id}
│   ├── BlocksController.cs            # GET/POST/PUT /api/v2/grids/{id}/blocks/...
│   └── PBController.cs               # PUT script, POST run, GET echo
├── Services/
│   ├── NatsPublisher.cs              # Публикация команд в NATS
│   ├── CommandCorrelator.cs          # Ожидание ответного события из NATS
│   └── GridQueryService.cs           # Чтение текущего состояния из TimescaleDB
├── Middleware/
│   ├── ApiKeyMiddleware.cs           # Аутентификация по API Key
│   └── ErrorHandlingMiddleware.cs    # Глобальная обработка ошибок
└── Configuration/
    └── GatewayConfig.cs              # Typed config
```

---

## 3. API Reference v2

### Health

| Method | Path | Description |
|--------|------|-------------|
| `GET` | `/api/v2/health` | Статус Gateway + NATS connectivity |

**Response:**
```json
{
  "gateway": "ok",
  "nats": "connected",
  "plugin_last_seen": "2024-07-30T21:00:00Z",
  "version": "2.0.0"
}
```

---

### Blueprints

| Method | Path | Description |
|--------|------|-------------|
| `GET` | `/api/v2/blueprints` | Список доступных blueprints |

**Response:**
```json
[
  { "name": "TestGrid_Alpha", "size_bytes": 12345, "last_modified": "2024-07-01T10:00:00Z" },
  { "name": "Drone_MK2", "size_bytes": 45678, "last_modified": "2024-07-15T14:30:00Z" }
]
```

> **Примечание:** Список читается из БД (`blueprints_registry` таблица) или через отдельный NATS request/reply `se.query.blueprints` (решение принимается в ADR-003).

---

### Grids

| Method | Path | Description |
|--------|------|-------------|
| `GET` | `/api/v2/grids` | Список активных гридов (из TimescaleDB: последний telemetry snapshot) |
| `GET` | `/api/v2/grids/{logicalId}` | Детали грида по logical ID |

**GET /api/v2/grids Response:**
```json
[
  {
    "logical_id": "Drone_Alpha",
    "entity_id": 144115188075856001,
    "display_name": "Drone Alpha",
    "position": { "x": 1234.5, "y": -890.1, "z": 45678.9 },
    "velocity": { "x": 12.3, "y": 0.0, "z": -5.6 },
    "power_pct": 0.87,
    "block_count": 142,
    "is_static": false,
    "last_seen": "2024-07-30T21:00:01Z"
  }
]
```

---

### Spawn / Despawn

| Method | Path | Description |
|--------|------|-------------|
| `POST` | `/api/v2/spawn` | Спавн грида из blueprint (fire-and-wait) |
| `DELETE` | `/api/v2/grids/{logicalId}` | Удаление грида |

**POST /api/v2/spawn Request:**
```json
{
  "blueprint": "TestGrid_Alpha",
  "display_name": "My Ship",
  "position": { "x": 0, "y": 0, "z": 0 },
  "orientation": {
    "forward": { "x": 0, "y": 0, "z": -1 },
    "up": { "x": 0, "y": 1, "z": 0 }
  },
  "owner_id": 0
}
```

**POST /api/v2/spawn Response (200 OK, sync wait up to 30s):**
```json
{
  "logical_id": "My_Ship",
  "entity_id": 144115188075856002,
  "display_name": "My Ship",
  "position": { "x": 0, "y": 0, "z": 0 },
  "spawned_at": "2024-07-30T21:00:05Z"
}
```

**Логика синхронного ожидания (CommandCorrelator):**
```
Gateway → NATS: Publish se.commands.spawn {command_id: "uuid-123", ...}
Gateway → Subscribe se.events.grid.* (filter by command_id)
Gateway → Wait up to 30s for event {event_type: "spawned", command_id: "uuid-123"}
→ Return event data as HTTP response
→ Timeout: 504 Gateway Timeout
```

---

### Blocks

| Method | Path | Description |
|--------|------|-------------|
| `GET` | `/api/v2/grids/{logicalId}/blocks` | Список terminal blocks грида |
| `GET` | `/api/v2/grids/{logicalId}/blocks/{x}/{y}/{z}` | Детали блока |
| `POST` | `/api/v2/grids/{logicalId}/blocks/{x}/{y}/{z}/action` | Выполнить действие блока |
| `GET` | `/api/v2/grids/{logicalId}/blocks/{x}/{y}/{z}/properties/{propId}` | Прочитать свойство |
| `PUT` | `/api/v2/grids/{logicalId}/blocks/{x}/{y}/{z}/properties/{propId}` | Установить свойство |

> **Примечание:** Block endpoints используют NATS request/reply `se.query.blocks.<logicalId>` (синхронный запрос к плагину) — этот механизм требует дополнительного проектирования (см. ADR-004 о request/reply vs polling TimescaleDB).

---

### Programmable Block

| Method | Path | Description |
|--------|------|-------------|
| `PUT` | `/api/v2/grids/{logicalId}/script` | Загрузить C# код в первый PB |
| `POST` | `/api/v2/grids/{logicalId}/run` | Запустить PB с аргументом |
| `GET` | `/api/v2/grids/{logicalId}/echo` | Получить последний Echo() вывод (из Loki или TimescaleDB) |

**PUT /api/v2/grids/{logicalId}/script Request:**
```json
{
  "pb_block_name": null,
  "code": "public void Main(string arg) { Echo(\"Running: \" + arg); }",
  "auto_run": true,
  "run_argument": "start"
}
```

---

## 4. Аутентификация

### API Key Middleware

Все запросы (кроме `/api/v2/health`) требуют заголовка:
```
Authorization: Bearer <api-key>
```

Или query parameter (для Swagger UI):
```
GET /api/v2/grids?api_key=<api-key>
```

API ключи хранятся в конфигурации (в v2 нет БД для ключей — простой подход):
```json
{
  "Auth": {
    "ApiKeys": ["key-admin-xxx", "key-readonly-yyy"]
  }
}
```

```csharp
public class ApiKeyMiddleware
{
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        if (context.Request.Path.StartsWithSegments("/api/v2/health"))
        {
            await next(context);
            return;
        }

        var key = ExtractKey(context);
        if (!_config.ApiKeys.Contains(key))
        {
            context.Response.StatusCode = 401;
            await context.Response.WriteAsJsonAsync(new { error = "Unauthorized" });
            return;
        }

        await next(context);
    }
}
```

---

## 5. Swagger / OpenAPI

Swagger автоматически генерируется через **Swashbuckle.AspNetCore**:

```csharp
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v2", new OpenApiInfo
    {
        Title = "GridSpawner API",
        Version = "v2",
        Description = "Space Engineers Grid Management Bridge"
    });
    c.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.ApiKey,
        In = ParameterLocation.Header,
        Name = "Authorization",
        Scheme = "Bearer"
    });
});
```

Swagger UI доступен по: `http://localhost:9998/swagger`

**Преимущество перед v1:** Swagger-документация **всегда актуальна**, так как генерируется из кода, а не поддерживается вручную.

---

## 6. Error Responses

Все ошибки возвращаются в едином формате:

```json
{
  "error": "Grid not found",
  "code": "GRID_NOT_FOUND",
  "request_id": "trace-uuid"
}
```

| HTTP Status | Код | Когда |
|-------------|-----|-------|
| `400` | `INVALID_REQUEST` | Невалидный JSON, обязательные поля |
| `401` | `UNAUTHORIZED` | Неверный API key |
| `404` | `GRID_NOT_FOUND` | Гри с логическим ID не найден |
| `408` | `PLUGIN_TIMEOUT` | Плагин не ответил за 30с |
| `500` | `INTERNAL_ERROR` | Непредвиденная ошибка |
| `503` | `NATS_UNAVAILABLE` | NATS broker недоступен |

---

## 7. Конфигурация

**`appsettings.json`:**

```json
{
  "Gateway": {
    "HttpPort": 9997,
    "SwaggerPort": 9998,
    "NatsUrl": "nats://localhost:4222",
    "NatsUser": "gateway",
    "NatsPassword": "***",
    "DbConnectionString": "Host=localhost;...",
    "CommandTimeoutSeconds": 30,
    "Auth": {
      "ApiKeys": ["change-me-in-production"]
    }
  }
}
```

---

## 8. Отличия от v1 API

| Аспект | v1 | v2 Gateway |
|--------|----|----|
| Base path | `/api/v1/` | `/api/v2/` |
| Grid identification | `EntityId` (long) | `logicalId` (string) |
| Spawn response | Немедленно синхронно | Ждёт NATS event (до 30с) |
| Block endpoint | `{x}/{y}/{z}` координаты | Те же `{x}/{y}/{z}` (сохранено из v1) |
| Swagger | Внешний процесс | Встроен (Swashbuckle) |
| Auth | Нет | API Key обязателен |
| CORS | Ручной | ASP.NET Core CORS middleware |
