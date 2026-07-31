# Shared Contracts — GridSpawner.Shared v2

---

## 1. Обзор

`GridSpawner.Shared` в v2 — это `netstandard2.0` библиотека, содержащая:
- **MessagePack-контракты** для высокочастотной телеметрии
- **JSON DTOs** для команд и событий
- **NATS Subject константы**
- **AppConfig** модели конфигурации
- **Общие утилиты** (Vector3D, sanitize helpers)

**Target frameworks:** `netstandard2.0` (совместимо с .NET 4.8 Plugin и .NET 8 Consumer/Gateway)

---

## 2. Структура проекта

```
GridSpawner.Shared/
├── Telemetry/
│   └── GridTelemetryMsg.cs            # MessagePack contract
├── Events/
│   └── GridEventMsg.cs                # JSON DTO для событий
├── Commands/
│   ├── SpawnCommandDto.cs             # JSON: se.commands.spawn
│   ├── DespawnCommandDto.cs           # JSON: se.commands.despawn
│   ├── PBInjectCommandDto.cs          # JSON: se.commands.pb.inject.*
│   └── PBRunCommandDto.cs             # JSON: se.commands.pb.run.*
├── Logs/
│   └── PBLogMsg.cs                    # JSON: se.logs.pb.*
├── Api/
│   ├── GridDto.cs                     # REST response: grid info
│   ├── SpawnResponseDto.cs            # REST response: spawn result
│   └── ErrorResponseDto.cs            # REST error format
├── Nats/
│   └── NatsSubjects.cs                # Константы топиков
├── Configuration/
│   ├── PluginConfig.cs                # Plugin configuration model
│   ├── ConsumerConfig.cs              # Consumer configuration model
│   └── GatewayConfig.cs              # Gateway configuration model
└── Common/
    ├── Vector3Dto.cs                  # Shared 3D vector DTO
    └── IdSanitizer.cs                 # logical_id validation helper
```

---

## 3. MessagePack Contracts

### `GridTelemetryMsg.cs`

```csharp
using MessagePack;

namespace GridSpawner.Shared.Telemetry
{
    [MessagePackObject]
    public class GridTelemetryMsg
    {
        [Key(0)] public string LogicalId { get; set; }
        [Key(1)] public long EntityId { get; set; }
        [Key(2)] public long TimestampMs { get; set; }    // Unix ms UTC
        [Key(3)] public double PosX { get; set; }
        [Key(4)] public double PosY { get; set; }
        [Key(5)] public double PosZ { get; set; }
        [Key(6)] public double VelX { get; set; }
        [Key(7)] public double VelY { get; set; }
        [Key(8)] public double VelZ { get; set; }
        [Key(9)] public double AngVelX { get; set; }
        [Key(10)] public double AngVelY { get; set; }
        [Key(11)] public double AngVelZ { get; set; }
        [Key(12)] public float PowerPct { get; set; }
        [Key(13)] public int BlockCount { get; set; }
        [Key(14)] public bool IsStatic { get; set; }
    }
}
```

> **Обоснование `[Key(N)]`:** Числовые ключи дают самый компактный MessagePack (без имён полей в payload). Размер одного сообщения: ~100–150 байт vs ~400+ байт JSON.

---

## 4. JSON DTOs (Commands)

### `SpawnCommandDto.cs`

```csharp
using System;
using System.Text.Json.Serialization;

namespace GridSpawner.Shared.Commands
{
    public class SpawnCommandDto
    {
        [JsonPropertyName("command_id")]
        public Guid CommandId { get; set; } = Guid.NewGuid();

        [JsonPropertyName("blueprint")]
        public string Blueprint { get; set; }

        [JsonPropertyName("display_name")]
        public string DisplayName { get; set; }

        [JsonPropertyName("position")]
        public Vector3Dto Position { get; set; } = new Vector3Dto();

        [JsonPropertyName("orientation")]
        public OrientationDto Orientation { get; set; }

        [JsonPropertyName("owner_id")]
        public long OwnerId { get; set; } = 0;

        [JsonPropertyName("requested_at")]
        public long RequestedAt { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    public class OrientationDto
    {
        [JsonPropertyName("forward")]
        public Vector3Dto Forward { get; set; } = new Vector3Dto { X = 0, Y = 0, Z = -1 };

        [JsonPropertyName("up")]
        public Vector3Dto Up { get; set; } = new Vector3Dto { X = 0, Y = 1, Z = 0 };
    }
}
```

### `DespawnCommandDto.cs`

```csharp
public class DespawnCommandDto
{
    [JsonPropertyName("command_id")]
    public Guid CommandId { get; set; } = Guid.NewGuid();

    [JsonPropertyName("logical_id")]
    public string LogicalId { get; set; }

    [JsonPropertyName("entity_id")]
    public long? EntityId { get; set; }

    [JsonPropertyName("reason")]
    public string Reason { get; set; } = "unspecified";
}
```

### `PBInjectCommandDto.cs`

```csharp
public class PBInjectCommandDto
{
    [JsonPropertyName("command_id")]
    public Guid CommandId { get; set; } = Guid.NewGuid();

    [JsonPropertyName("logical_id")]
    public string LogicalId { get; set; }

    [JsonPropertyName("pb_block_name")]
    public string PBBlockName { get; set; }    // null = первый PB на гриде

    [JsonPropertyName("code")]
    public string Code { get; set; }

    [JsonPropertyName("auto_run")]
    public bool AutoRun { get; set; } = false;

    [JsonPropertyName("run_argument")]
    public string RunArgument { get; set; } = "";
}
```

### `PBRunCommandDto.cs`

```csharp
public class PBRunCommandDto
{
    [JsonPropertyName("command_id")]
    public Guid CommandId { get; set; } = Guid.NewGuid();

    [JsonPropertyName("logical_id")]
    public string LogicalId { get; set; }

    [JsonPropertyName("pb_block_name")]
    public string PBBlockName { get; set; }    // null = первый PB

    [JsonPropertyName("argument")]
    public string Argument { get; set; } = "";
}
```

---

## 5. JSON DTOs (Events & Logs)

### `GridEventMsg.cs`

```csharp
public class GridEventMsg
{
    [JsonPropertyName("logical_id")]
    public string LogicalId { get; set; }

    [JsonPropertyName("entity_id")]
    public long EntityId { get; set; }

    [JsonPropertyName("event_type")]
    public string EventType { get; set; }  // spawned | despawned | split | merged | docked | undocked

    [JsonPropertyName("timestamp")]
    public long Timestamp { get; set; }

    [JsonPropertyName("command_id")]
    public Guid? CommandId { get; set; }   // Correlation ID

    [JsonPropertyName("metadata")]
    public GridEventMetadata Metadata { get; set; }
}

public class GridEventMetadata
{
    [JsonPropertyName("blueprint")]
    public string Blueprint { get; set; }

    [JsonPropertyName("display_name")]
    public string DisplayName { get; set; }

    [JsonPropertyName("owner_id")]
    public long? OwnerId { get; set; }

    [JsonPropertyName("previous_entity_id")]
    public long? PreviousEntityId { get; set; }
}
```

### `PBLogMsg.cs`

```csharp
public class PBLogMsg
{
    [JsonPropertyName("logical_id")]
    public string LogicalId { get; set; }

    [JsonPropertyName("entity_id")]
    public long EntityId { get; set; }

    [JsonPropertyName("pb_block_name")]
    public string PBBlockName { get; set; }

    [JsonPropertyName("timestamp")]
    public long Timestamp { get; set; }

    [JsonPropertyName("log_type")]
    public string LogType { get; set; }    // echo | compile_error | runtime_error

    [JsonPropertyName("message")]
    public string Message { get; set; }
}
```

---

## 6. NATS Subject Constants

```csharp
namespace GridSpawner.Shared.Nats
{
    public static class NatsSubjects
    {
        // Telemetry
        public const string TelemetryGridPrefix = "se.telemetry.grid.";
        public static string TelemetryGrid(string logicalId) => $"{TelemetryGridPrefix}{logicalId}";
        public const string TelemetryGridWildcard = "se.telemetry.grid.*";

        // Events
        public const string EventGridPrefix = "se.events.grid.";
        public static string EventGrid(string logicalId) => $"{EventGridPrefix}{logicalId}";
        public const string EventGridWildcard = "se.events.grid.*";

        // Logs
        public const string LogPbPrefix = "se.logs.pb.";
        public static string LogPb(string logicalId) => $"{LogPbPrefix}{logicalId}";
        public const string LogPbWildcard = "se.logs.pb.*";

        // Commands
        public const string CommandSpawn = "se.commands.spawn";
        public const string CommandDespawn = "se.commands.despawn";
        public const string CommandPbInjectPrefix = "se.commands.pb.inject.";
        public const string CommandPbRunPrefix = "se.commands.pb.run.";
        public const string CommandWildcard = "se.commands.>";

        public static string CommandPbInject(string logicalId) => $"{CommandPbInjectPrefix}{logicalId}";
        public static string CommandPbRun(string logicalId) => $"{CommandPbRunPrefix}{logicalId}";
    }
}
```

---

## 7. Common Models

### `Vector3Dto.cs`

```csharp
public class Vector3Dto
{
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("y")] public double Y { get; set; }
    [JsonPropertyName("z")] public double Z { get; set; }

    // Для совместимости с SE VRage.Math.Vector3D
    public Vector3D ToVector3D() => new Vector3D(X, Y, Z);
}
```

### `IdSanitizer.cs`

```csharp
using System.Text.RegularExpressions;

namespace GridSpawner.Shared.Common
{
    public static class IdSanitizer
    {
        private static readonly Regex _invalid = new Regex(@"[^A-Za-z0-9_\-]", RegexOptions.Compiled);
        private const int MaxLength = 64;

        public static string Sanitize(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return "unnamed";

            var sanitized = _invalid.Replace(raw.Trim(), "_");
            sanitized = sanitized.Trim('_');

            if (sanitized.Length > MaxLength)
                sanitized = sanitized.Substring(0, MaxLength);

            return string.IsNullOrEmpty(sanitized) ? "unnamed" : sanitized;
        }

        public static bool IsValid(string id)
            => !string.IsNullOrWhiteSpace(id) &&
               id.Length <= MaxLength &&
               !_invalid.IsMatch(id);
    }
}
```

---

## 8. API Response DTOs

### `GridDto.cs` (REST response)

```csharp
public class GridDto
{
    [JsonPropertyName("logical_id")]     public string LogicalId { get; set; }
    [JsonPropertyName("entity_id")]      public long EntityId { get; set; }
    [JsonPropertyName("display_name")]   public string DisplayName { get; set; }
    [JsonPropertyName("blueprint")]      public string Blueprint { get; set; }
    [JsonPropertyName("position")]       public Vector3Dto Position { get; set; }
    [JsonPropertyName("velocity")]       public Vector3Dto Velocity { get; set; }
    [JsonPropertyName("power_pct")]      public float PowerPct { get; set; }
    [JsonPropertyName("block_count")]    public int BlockCount { get; set; }
    [JsonPropertyName("is_static")]      public bool IsStatic { get; set; }
    [JsonPropertyName("last_seen")]      public DateTime LastSeen { get; set; }
}
```

### `ErrorResponseDto.cs`

```csharp
public class ErrorResponseDto
{
    [JsonPropertyName("error")]       public string Error { get; set; }
    [JsonPropertyName("code")]        public string Code { get; set; }
    [JsonPropertyName("request_id")]  public string RequestId { get; set; }
}
```

---

## 9. NuGet Dependencies

| Package | Version | Target | Назначение |
|---------|---------|--------|-----------|
| `MessagePack` | 2.5.x | netstandard2.0 | Бинарная сериализация телеметрии |
| `System.Text.Json` | 8.x (backport) | netstandard2.0 | JSON для команд/событий |
| `NATS.Client` | 1.1.x | net46+ | NATS-клиент для .NET 4.8 плагина |
| `NATS.Net` | 3.x | net8.0 | NATS-клиент для Consumer/Gateway |
| `Npgsql` | 8.x | net8.0 | PostgreSQL для Consumer/Gateway |
| `Serilog` | 3.x | netstandard2.0+ | Структурированное логирование |
| `Serilog.Sinks.File` | 5.x | netstandard2.0+ | Лог в файл |

> **Примечание:** `GridSpawner.Shared` сам использует только `MessagePack` и `System.Text.Json` — нет зависимостей от NATS или БД.
