# GridSpawner v2 — Architecture Overview

---

## 1. Executive Summary

**GridSpawner v2** — это полная переработка архитектуры моста «игра ↔ реальный мир» для Space Engineers dedicated server.

Версия 1 доказала жизнеспособность концепции, но выявила критические ограничения: синхронный HTTP-шлюз блокировал игровой тред при перегрузке, монолитный `ISpawnService` нарушал ISP, отсутствовала аутентификация, а `Console.WriteLine`-логирование было бесполезно в продакшне.

Версия 2 меняет фундаментальную парадигму:

> **v1:** Клиент → HTTP → Плагин (блокирующий вызов)
>
> **v2:** Плагин = «тупой» Publisher/Subscriber на NATS. Вся бизнес-логика, маршрутизация, хранение и визуализация — во внешних лёгких сервисах.

### Ключевые цели v2

| Цель | Описание |
|------|----------|
| **Event-Driven** | Плагин публикует события и подписывается на команды через NATS message broker |
| **Non-Blocking Game Thread** | Никаких блокирующих вызовов внутри `UpdateAfterSimulation()` |
| **Telemetry Pipeline** | Непрерывный поток телеметрии в TimescaleDB через специализированный Consumer |
| **PB Log Streaming** | Реальное время перехвата `Echo()` из Programmable Block |
| **Zero-Downtime Commands** | Команды spawn/inject через NATS даже при временной недоступности клиента |
| **Observable System** | Grafana + Loki для мониторинга, дашборды вместо Swagger-only |
| **Auth & Security** | NATS credentials + TLS для всех внешних соединений |
| **Stable Grid Identity** | Логический ID поверх нестабильного `EntityId` |

---

## 2. Принципиальное архитектурное решение: NATS как шина

### Почему NATS, а не HTTP?

| Критерий | HTTP (v1) | NATS (v2) |
|----------|-----------|-----------|
| Игровой тред | Блокируется ожиданием ответа | Кладёт байты в очередь, не блокируется |
| Отказоустойчивость | Клиент должен быть онлайн | NATS буферизирует в JetStream при недоступности получателя |
| Масштабирование | Один HTTP-сервер | Множество подписчиков на один топик |
| Push-телеметрия | Polling или WebSocket велосипед | Нативный pub/sub |
| .NET 4.8 совместимость | Встроено | `NATS.Client` v1.x (net46+) ✓ |

### Почему оставляем HTTP (частично)?

HTTP-шлюз **сохраняется** в упрощённом виде (`GridSpawner.Gateway`) исключительно для:
- Совместимости с внешними инструментами (Swagger, простые скрипты)
- Health-check endpoint
- REST-прокси для разработки/отладки

Но теперь Gateway — это **тонкий транслятор** HTTP → NATS, а не прямой вызов в плагин.

---

## 3. Высокоуровневая архитектура системы

```
┌─────────────────────────────────────────────────────────────────────────┐
│                        GridSpawner v2 — System Map                      │
│                                                                         │
│  ┌──────────────────┐    ┌───────────────────────────────────────────┐  │
│  │  External Clients│    │            NATS Server (JetStream)        │  │
│  │  (Node-RED UI,   │    │  se.telemetry.grid.*                      │  │
│  │   Grafana,       │◄──►│  se.events.grid.*                         │  │
│  │   REST scripts,  │    │  se.logs.pb.*                             │  │
│  │   Gateway REST)  │    │  se.commands.spawn                        │  │
│  └──────────────────┘    │  se.commands.pb.inject                    │  │
│                          └───────────────────┬───────────────────────┘  │
│                                              │                          │
│            ┌─────────────────────────────────┼────────────────────┐     │
│            │                                 │                    │     │
│            ▼                                 ▼                    ▼     │
│  ┌─────────────────────┐  ┌────────────────────────┐  ┌────────────────┐│
│  │  SE Plugin (.NET48) │  │ Telemetry Consumer     │  │ Gateway REST   ││
│  │  Publisher+Sub      │  │ (.NET 8)               │  │ (.NET 8)       ││
│  │  MainThread-safe    │  │ NATS→TimescaleDB       │  │ HTTP→NATS proxy││
│  └─────────────────────┘  └────────────────────────┘  └────────────────┘│
│            │                        │                                   │
│            │                        ▼                                   │
│            │              ┌──────────────────────┐                      │
│            │              │  TimescaleDB         │                      │
│            │              │  (PostgreSQL+TS)      │                      │
│            │              └──────────────────────┘                      │
│            │                                                            │
│            └──► Loki (PB logs via Promtail/Log-forwarder)               │
└─────────────────────────────────────────────────────────────────────────┘
```

### Mermaid диаграмма

```mermaid
graph TD
    subgraph ExternalClients["External Clients"]
        NR[Node-RED UI]
        GF[Grafana]
        REST[REST / curl]
    end

    subgraph NATS["NATS JetStream Broker"]
        TEL["se.telemetry.grid.*"]
        EVT["se.events.grid.*"]
        LOG["se.logs.pb.*"]
        CMD_SPAWN["se.commands.spawn"]
        CMD_PB["se.commands.pb.inject"]
    end

    subgraph Plugin["SE Plugin (.NET 4.8)"]
        SC[SessionComponent]
        TH[TelemetryHarvester]
        PBL[PBLogInterceptor]
        EH[EventHarvester]
        CH[CommandHandler]
        NB[NatsBackgroundPublisher]
        MQ["ConcurrentQueue&lt;byte[]&gt;"]
        LID[LogicalIdTracker]
    end

    subgraph Consumer["Telemetry Consumer (.NET 8)"]
        NS[NATS Subscriber]
        BUF[Batch Buffer]
        DB[(TimescaleDB)]
    end

    subgraph Gateway["Gateway REST (.NET 8)"]
        GW[HttpListener / ASP.NET]
        GWN[NATS Publisher]
    end

    subgraph Observability["Observability Stack"]
        LOKI[Loki]
        GFA[Grafana]
    end

    SC --> TH --> MQ
    SC --> PBL --> MQ
    SC --> EH --> MQ
    SC --> CH
    MQ --> NB
    NB --> TEL
    NB --> LOG
    NB --> EVT

    CMD_SPAWN --> CH
    CMD_PB --> CH
    CH --> MQ

    TEL --> NS --> BUF --> DB
    LOG --> LOKI
    GFA --> DB
    GFA --> LOKI

    REST --> GW --> GWN --> CMD_SPAWN
    NR --> NATS
```

---

## 4. Проекты решения

```
GridSpawner.sln
├── GridSpawner.Shared          (netstandard2.0)   — DTOs, контракты, NATS subjects
├── GridSpawner.Plugin          (.NET Framework 4.8) — SE Plugin, Publisher/Subscriber
├── GridSpawner.Consumer        (.NET 8.0)          — Telemetry ingestor → TimescaleDB
├── GridSpawner.Gateway         (.NET 8.0)          — REST → NATS thin proxy
└── GridSpawner.Tests           (net48 + net8)      — Unit / Integration tests
```

> **Примечание:** `GridSpawner.Swagger` из v1 **упразднён**. Swagger теперь встроен в `GridSpawner.Gateway` через Swashbuckle/NSwag.

---

## 5. Паттерны проектирования v2

### 5.1 Publisher / Subscriber (Pub/Sub)

Плагин **никогда не ждёт** ответа на публикацию. Он бросает байты в NATS и забывает.

```
UpdateAfterSimulation()
  → TelemetryHarvester.Collect()
  → serialize to MessagePack (zero-alloc)
  → ConcurrentQueue<byte[]>.Enqueue()        ← non-blocking, O(1)

NatsBackgroundPublisher (background thread)
  → Dequeue()
  → natsConnection.Publish(subject, payload)  ← network I/O off game thread
```

### 5.2 Non-Blocking Main Thread (Improved Queue Pattern)

Из v1 сохраняется `ConcurrentQueue<Action>` для SE-API вызовов (spawn, PB inject).
**Новинки:**
- Отдельная очередь `ConcurrentQueue<byte[]>` для исходящих NATS-сообщений (write-only из game thread)
- **Time-boxing**: если drain очереди команд занимает > N мс — обрываем, переносим остаток на следующий тик
- Watchdog-таймер: если команда висит > 30с, TCS отменяется с `TimeoutException`

### 5.3 Interface Segregation (ISP)

Монолитный `ISpawnService` из v1 разбит:

| Интерфейс | Ответственность |
|-----------|-----------------|
| `ISpawnService` | Спавн грида из blueprint |
| `IGridQueryService` | Чтение состояния гридов |
| `IBlockService` | Чтение/запись terminal blocks |
| `IPBService` | Загрузка скриптов, запуск PB |
| `ITelemetryService` | Сбор и публикация телеметрии |
| `IEventService` | Подписка на события движка (split, merge, close) |

### 5.4 Logical Grid Identity

`EntityId` в SE нестабилен (меняется при split/merge/dock). Плагин поддерживает:

```
LogicalIdTracker:
  EntityId → LogicalGridId (GUID или имя главного кокпита)

При OnGridGroupCreated/OnGridGroupDestroyed:
  - обновляет маппинг
  - публикует se.events.grid.<entityId> с полем logicalId для склейки истории в БД
```

### 5.5 Binary Serialization (Zero-Alloc Telemetry)

Для высокочастотных топиков (`se.telemetry.*`) — **только MessagePack**.
JSON допустим только для:
- `se.logs.pb.*` (редкие события, текстовые)
- `se.commands.*` (входящие команды, редкие)
- REST Gateway responses

### 5.6 Structured Logging

`Microsoft.Extensions.Logging` абстракция с sink в файл (через `Serilog.Sinks.File` или `NLog`), совместимым с .NET 4.8. PB Echo перехватывается отдельно и публикуется в NATS `se.logs.pb.*`, откуда Loki-forwarder отправляет в Loki.

---

## 6. Threading Model v2

| Поток | Задача | SE API доступ |
|-------|--------|---------------|
| **Game Main Thread** | `UpdateAfterSimulation()` — сбор телеметрии, drain command queue, запись в outbound queue | ✅ Да |
| **NATS Publisher Thread** | Вычитывает `ConcurrentQueue<byte[]>`, отправляет в NATS | ❌ Нет |
| **NATS Subscriber Thread** | Получает команды из NATS, десериализует, кладёт в command queue | ❌ Нет |
| **HTTP Thread Pool** (Gateway) | Обрабатывает REST запросы, публикует в NATS | ❌ Нет (отдельный процесс) |

**Инвариант:** SE API вызывается **только** на Game Main Thread. Нет исключений.

---

## 7. Сравнение v1 vs v2

| Аспект | v1 | v2 |
|--------|----|----|
| Транспорт | HTTP (HttpListener) | NATS pub/sub + HTTP thin proxy |
| Сериализация телеметрии | JSON | MessagePack (binary, zero-alloc) |
| Блокировка game thread | Возможна при перегрузке | Невозможна (write-only queue) |
| Логирование | Console.WriteLine | MEL + Serilog → файл + Loki |
| Аутентификация | Отсутствует | NATS credentials + TLS |
| Хранение данных | Нет (только in-memory) | TimescaleDB (time-series) |
| Идентификация грида | `EntityId` (нестабилен) | `LogicalGridId` + `EntityId` |
| Визуализация | Swagger UI | Grafana dashboards + Node-RED |
| Архитектура сервисов | Монолитный `ISpawnService` | ISP-разделённые интерфейсы |
| Swagger | Внешний процесс (drift риск) | Встроен в Gateway (Swashbuckle) |

---

## 8. Уроки v1, учтённые в v2

| # | Проблема v1 | Решение v2 |
|---|-------------|------------|
| 1 | Блокировка game thread | Non-blocking outbound queue + time-boxing drain |
| 2 | Нет аутентификации | NATS credentials + TLS + Gateway token middleware |
| 3 | Монолитный `ISpawnService` | ISP: 6 специализированных интерфейсов |
| 4 | Ручная JSON-сериализация | MessagePack (telemetry) + `System.Text.Json` (commands) |
| 5 | Swagger как отдельный процесс | Swashbuckle встроен в Gateway |
| 6 | Console.WriteLine | MEL + Serilog (файл) + Loki (PB logs) |
| 7 | Единая FIFO очередь | Раздельные очереди: команды (MainThread) + телеметрия (outbound) |
| 8 | netstandard2.0 ограничения | Multi-targeting: `netstandard2.0` + `net8` где применимо |
| 9 | EntityId нестабилен | LogicalIdTracker + GridGroup event tracking |
| 10 | GC давление от JSON | MessagePack, ArrayPool<byte>, struct DTOs для hot paths |

---

## 9. Риски и их митигации

| Риск | Серьёзность | Митигация |
|------|-------------|-----------|
| NATS-контейнер недоступен | 🔴 Критический | Outbound queue накапливает пока NATS down; Publisher thread реконнектится по экспоненте; при overflow queue — drop with metric |
| Блокировка NATS.Publish() | 🔴 Критический | Публикация ТОЛЬКО в фоновом потоке, никогда в UpdateAfterSimulation |
| GC паузы от аллокаций | 🟡 Высокий | MessagePack + ArrayPool + struct telemetry DTOs |
| EntityId mutation | 🟡 Высокий | LogicalIdTracker с GridGroup event subscription |
| Phantom Grid при спавне | 🟡 Высокий | PostSpawnFixup сохраняется из v1 (проверенное решение) |
| Drift openapi.json | 🟢 Низкий | Swashbuckle генерирует из кода автоматически |

---

## 10. Навигация по документам v2

| Документ | Содержание |
|----------|-----------|
| `01_architecture_overview.md` | **Этот документ** — высокоуровневая архитектура |
| `02_nats_subject_schema.md` | Полная иерархия NATS subjects, форматы payload |
| `03_plugin_design.md` | SE Plugin: компоненты, threading, lifecycle |
| `04_telemetry_consumer.md` | Consumer: NATS → TimescaleDB pipeline |
| `05_gateway_rest.md` | REST Gateway: маршруты, auth, Swagger |
| `06_database_schema.md` | TimescaleDB схема, hypertables, индексы |
| `07_observability.md` | Grafana + Loki: дашборды, алерты |
| `08_shared_contracts.md` | DTOs, MessagePack contracts, конфигурация |
| `09_deployment.md` | Docker Compose, build scripts, checklist |
| `10_adr.md` | Architecture Decision Records |
