# SE-OC.Tests

Интеграционные NUnit тесты для SE-OC.

## Зависимости

- **IntegrationTestingSDK** (этой же организации) — общая инфраструктура
- **SE-OC.Shared** — MessagePack контракты, NatsSubjects, DTOs
- **WorldManager.Client** — управление мирами
- **NATS.Client** v1 (net48)
- **NUnit** 4.x

## Структура

```
SE-OC.Tests.sln
└── SE-OC.Tests/
    ├── Harness/
    │   ├── NatsTestHarness.cs     ← SpawnGrid, DespawnGrid, InjectScript (SE-OC specific)
    │   └── NatsSpawnedGrid.cs     ← WaitForEcho, GetLatestTelemetry
    └── Tests/
        ├── PluginStartupTests.cs  ← T-I-01
        ├── TelemetryTests.cs      ← T-I-02, T-I-03, T-I-08
        ├── SpawnTests.cs          ← T-I-03, T-I-10
        ├── PbTests.cs             ← T-I-05
        ├── DespawnTests.cs        ← T-I-06
        ├── LogicalIdTests.cs      ← T-I-04, T-I-09
        ├── GatewayTests.cs        ← T-I-11, T-I-12
        └── ResilienceTests.cs     ← T-I-07
```

## Запуск

```powershell
copy build-config.example.json build-config.json
# заполнить пути (от Yevhe)

docker compose -f ..\SE-OC\docker\docker-compose.yml up -d
dotnet test --filter "Category=Integration" --timeout 300000
```
