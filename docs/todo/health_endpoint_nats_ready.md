# TODO: Улучшить /api/v2/health — добавить статус плагина

## Проблема

Текущий `/api/v2/health` возвращает только `200 OK` когда Gateway жив.  
Он **не знает** подключён ли SEOC.Plugin к NATS и готов ли принимать команды.

В E2E тестах это приводит к 504 на `/api/v2/spawn` — Gateway публикует команду в NATS,  
но плагин ещё не подписался (мир только что загрузился, плагин инициализируется).  
Текущий workaround: `await Task.Delay(15_000)` в OneTimeSetUp — хрупко.

---

## Что нужно сделать

### 1. Плагин публикует heartbeat в NATS

При старте `NatsCommandSubscriber` (после успешного `Start()`) плагин публикует:

```
Subject: se.status.plugin
Payload: { "status": "ready", "timestamp": <unix_ms> }
```

И повторяет каждые 5 секунд пока жив (или хотя бы раз при каждом реконнекте).

### 2. Gateway слушает se.status.plugin

Добавить `PluginStatusMonitor : BackgroundService` в Gateway:
- Подписывается на `se.status.plugin`
- При получении сообщения — обновляет `DateTime _lastPluginHeartbeat`
- Считается "plugin ready" если `_lastPluginHeartbeat` не старше 10 секунд

### 3. Обновить HealthController

```csharp
// Текущий ответ:
return Ok(new { status = "healthy", timestamp = DateTime.UtcNow });

// Новый ответ:
return Ok(new {
    status = "healthy",
    timestamp = DateTime.UtcNow,
    nats_connected = _nats.State == ConnState.CONNECTED,
    plugin_ready = _pluginMonitor.IsPluginReady,        // <--- НОВОЕ
    plugin_last_seen_ms = _pluginMonitor.LastSeenAgoMs  // <--- НОВОЕ
});
```

### 4. Обновить E2E тест — убрать Task.Delay

Заменить хрупкий `await Task.Delay(15_000)` на polling:

```csharp
// Вместо await Task.Delay(15_000):
var deadline = DateTime.UtcNow.AddSeconds(60);
while (DateTime.UtcNow < deadline)
{
    var h = await _httpClient.GetFromJsonAsync<JsonElement>("/api/v2/health");
    if (h.TryGetProperty("plugin_ready", out var ready) && ready.GetBoolean())
        break;
    await Task.Delay(2000);
}
```

---

## Приоритет

**Medium** — текущий `Task.Delay(15_000)` работает как workaround, но хрупок на медленных машинах.  
Без этого улучшения тесты могут флакировать.

## Файлы для изменения

- `SEOC.Plugin/Nats/NatsCommandSubscriber.cs` — добавить publish после `Start()`
- `SEOC.Gateway/Services/PluginStatusMonitor.cs` — новый файл
- `SEOC.Gateway/Controllers/HealthController.cs` — расширить ответ
- `SEOC.Gateway/Program.cs` — зарегистрировать `PluginStatusMonitor`
- `SEOC.Tests/Tests/E2EGameIntegrationTests.cs` — заменить Task.Delay на polling
