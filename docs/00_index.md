# GridSpawner v2 — Design Documents Index

> **Статус:** Design Phase Complete  
> **Версия дизайна:** 2.0.0  
> **Дата:** 2026-07-30

---

## Навигация

| # | Документ | Содержание |
|---|----------|-----------|
| 01 | [Architecture Overview](./01_architecture_overview.md) | Высокоуровневая архитектура, сравнение v1 vs v2, обзор всех компонентов |
| 02 | [NATS Subject Schema](./02_nats_subject_schema.md) | Полная иерархия топиков, форматы payload, JetStream config |
| 03 | [Plugin Design](./03_plugin_design.md) | SE Plugin: структура проекта, threading model, все компоненты с кодом |
| 04 | [Telemetry Consumer](./04_telemetry_consumer.md) | Consumer: NATS → TimescaleDB pipeline, bulk COPY |
| 05 | [Gateway REST](./05_gateway_rest.md) | REST API v2: маршруты, auth, Swagger |
| 06 | [Database Schema](./06_database_schema.md) | TimescaleDB: схема, hypertables, continuous aggregates |
| 07 | [Observability](./07_observability.md) | Grafana дашборды, Loki, Node-RED flows |
| 08 | [Shared Contracts](./08_shared_contracts.md) | DTOs, MessagePack, NATS subjects константы |
| 09 | [Deployment](./09_deployment.md) | Docker Compose, build scripts, checklist |
| 10 | [ADR](./10_adr.md) | 12 Architecture Decision Records с обоснованиями |

---

## Краткая суть v2

```
v1: Клиент → HTTP → SE Plugin (блокирующий, монолитный)
v2: SE Plugin → NATS → [Consumer, Gateway, Grafana, Node-RED]
```

SE Plugin становится «тупым» издателем телеметрии и подписчиком на команды. Никакой блокировки game thread. Вся бизнес-логика и UI — во внешних сервисах.

---

## MVP (Phase 1) — Минимальный жизнеспособный продукт

**Цель Phase 1:** Непрерывный поток телеметрии + базовые команды.

### Включено в Phase 1:

- [x] **Plugin:** NATS подключение, `TelemetryHarvester`, `NatsBackgroundPublisher`, `NatsCommandSubscriber`
- [x] **Plugin:** `SpawnCommandHandler`, `DespawnCommandHandler`
- [x] **Plugin:** `PBLogInterceptor`, `PBInjectCommandHandler`, `PBRunCommandHandler`
- [x] **Plugin:** `LogicalIdTracker` с GridGroup event subscription
- [x] **Consumer:** NATS subscribe + batch buffer + TimescaleDB COPY
- [x] **Database:** Схема `grids`, `telemetry`, `grid_events`, `pb_logs`
- [x] **Gateway:** `GET /health`, `POST /spawn`, `DELETE /grids/{id}`, `GET /grids`
- [x] **Gateway:** API Key auth, Swagger UI
- [x] **Grafana:** Fleet Overview и Grid Detail дашборды
- [x] **Node-RED:** Spawn UI, PB Inject UI, Live Logs flow
- [x] **Docker Compose:** Все сервисы + provisioning

### Откладывается на Phase 2:

- [ ] **Gateway:** `GET /grids/{id}/blocks` (требует NATS request/reply — ADR-004)
- [ ] **Gateway:** Block property read/write endpoints
- [ ] **Grafana:** Events Log дашборд (нужен `grid_events` Consumer)
- [ ] **Loki:** Интеграция PB-логов (Log Forwarder microservice)
- [ ] **NATS:** Аутентификация (users config) — Phase 1 работает без auth для LAN

---

## Ключевые инварианты (нарушение = критический баг)

1. **SE API ТОЛЬКО на game thread.** Нет исключений.
2. **`UpdateAfterSimulation()` не блокируется.** Всё, что требует I/O — в фоновых потоках.
3. **MessagePack для телеметрии.** Никакого JSON на hot path в плагине.
4. **Phantom Grid защита.** `PostSpawnFixup.Apply()` и `ConfigureBuilder()` вызываются при каждом спавне.
5. **`logical_id` стабилен при split/merge.** `LogicalIdTracker` обновляет маппинг по GridGroup событиям.
