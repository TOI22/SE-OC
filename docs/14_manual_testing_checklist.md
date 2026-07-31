# Ручной план тестирования Phase 1 — GridSpawner v2

> **Для кого:** Человек с клавиатурой, браузером и открытым Docker Desktop.  
> **Цель:** Убедиться что весь Phase 1 MVP работает от старта до Grafana.  
> **Время:** ~2–3 часа при первом прогоне.

---

## Шаг 0 — Подготовка (один раз)

### 0.1 Поднять инфраструктуру

Открой терминал в папке `docker/` и выполни:

```powershell
cd d:\repos\SE.Plugins\TOI22\SE-OC\docker
docker compose up -d
```

Подожди ~30 секунд, потом проверь что все контейнеры зелёные:

```powershell
docker compose ps
```

**Ожидаешь:** `nats-jetstream`, `timescaledb`, `grafana`, `loki`, `node-red` — все в статусе `running`.  
Если какой-то `exited` — смотри `docker compose logs <имя_контейнера>`.

---

### 0.2 Проверить NATS работает

```powershell
nats pub test.hello "world"
```

**Ожидаешь:** Нет ошибки подключения. Если `nats` CLI нет — скачай с https://nats.io/download/ и положи в PATH.

---

### 0.3 Проверить TimescaleDB

Открой DBeaver или любой PostgreSQL клиент:
- Host: `localhost:5432`
- User: `se`
- Password: из `.env` (поле `DB_PASSWORD`)
- Database: `se_telemetry`

Выполни запрос:

```sql
SELECT table_name FROM information_schema.tables WHERE table_schema = 'public';
```

**Ожидаешь:** Таблицы `grids`, `telemetry`, `grid_events`, `pb_logs`.  
Если таблиц нет — примени вручную: `Database/Migrations/001_initial_schema.sql`.

---

## Шаг 1 — Запустить Space Engineers с плагином

1. Собери проект `SEOC.Plugin` (Release).
2. Скопируй DLL в папку плагинов SE (как обычно для твоих плагинов).
3. Запусти SE, загрузи мир.
4. Открой лог плагина.

**Ожидаешь в логе:**

```
[INFO] NATS connected to nats://localhost:4222
[INFO] SessionComponent started
[INFO] NatsCommandSubscriber listening
```

Если видишь `NATS connection failed` — проверь что Docker запущен и порт 4222 открыт.

---

## Шаг 2 — Проверить телеметрию (самое важное)

### 2.1 Любой грид в игре → данные в БД

Заспавни любой корабль в SE вручную (через меню или консоль), подожди 10 секунд, потом в БД:

```sql
SELECT logical_id, time, pos_x, vel_x, power_pct, block_count
FROM telemetry
ORDER BY time DESC
LIMIT 10;
```

**Ожидаешь:** Строки появляются. `time` должен быть не старше 5 секунд от текущего момента.

### 2.2 Проверить лаг телеметрии

```sql
SELECT MAX(time), NOW() - MAX(time) AS lag FROM telemetry;
```

**Ожидаешь:** `lag` меньше 5 секунд. Если больше 30 секунд — Consumer не работает.

> **Замечание:** Consumer (`SEOC.Consumer`) — это отдельный .NET процесс, не Docker контейнер. Его нужно запустить отдельно если он не в compose.

---

## Шаг 3 — Запустить Consumer (если не запущен)

```powershell
cd d:\repos\SE.Plugins\TOI22\SE-OC\SEOC.Consumer
dotnet run
```

**Ожидаешь в консоли:**

```
[INFO] Connected to NATS
[INFO] Subscribing to se.telemetry.grid.>
[INFO] TimescaleWriter ready
```

Вернись к шагу 2.2 и перепроверь лаг.

---

## Шаг 4 — Запустить Gateway (если не запущен)

```powershell
cd d:\repos\SE.Plugins\TOI22\SE-OC\SEOC.Gateway
dotnet run
```

**Ожидаешь:** `Now listening on: http://localhost:5000` (или другой порт из конфига).

---

## Шаг 5 — Проверить Gateway REST API

Открой в браузере: **http://localhost:5000/swagger**

### 5.1 Health check

```
GET /api/v2/health
```

**Ожидаешь:** `200 OK`, JSON с `status: "healthy"`.

### 5.2 Получить список гридов

```
GET /api/v2/grids
Header: X-Api-Key: <твой ключ из конфига>
```

**Ожидаешь:** JSON массив с гридами которые есть в мире.

### 5.3 Спавн через API

```powershell
$headers = @{ "X-Api-Key" = "твой-ключ"; "Content-Type" = "application/json" }
$body = '{"blueprint":"TestGrid","display_name":"API_Spawned","position":{"x":0,"y":0,"z":0}}'
Invoke-WebRequest -Uri "http://localhost:5000/api/v2/spawn" -Method POST -Headers $headers -Body $body
```

**Ожидаешь:** `200 OK` с `logical_id` в ответе. В SE должен появиться грид.  
Если таймаут 30 секунд — спавн вылетел или Event не вернулся от плагина.

### 5.4 Удаление грида через API

```powershell
Invoke-WebRequest -Uri "http://localhost:5000/api/v2/grids/API_Spawned" -Method DELETE -Headers $headers
```

**Ожидаешь:** `200 OK`. Грид исчезает из SE.

---

## Шаг 6 — Проверить PB (Programmable Block)

### 6.1 Inject скрипта

Убедись что в мире есть грид с PB. Отправь команду через NATS CLI.  
В отдельном окне сначала подпишись:

```powershell
nats sub "se.logs.pb.>"
```

Потом в другом окне:

```powershell
$code = 'public void Main(string a) { Echo(\"v2 works!\"); }'
$payload = "{""logical_id"":""ИМЯ_ГРИДА"",""code"":""$code"",""auto_run"":true}"
nats pub "se.commands.pb.inject.ИМЯ_ГРИДА" $payload
```

**Ожидаешь:** В окне с `nats sub` приходит сообщение с текстом `v2 works!`.  
В PB блоке в SE скрипт появился и выполнился.

### 6.2 Run команда

```powershell
$run = '{"logical_id":"ИМЯ_ГРИДА","argument":"test"}'
nats pub "se.commands.pb.run.ИМЯ_ГРИДА" $run
```

**Ожидаешь:** PB выполняется с аргументом `test`, лог снова приходит в NATS.

---

## Шаг 7 — Grafana

Открой: **http://localhost:3000**  
Логин: `admin` / пароль из `.env` (поле `GRAFANA_ADMIN_PASSWORD`).

### 7.1 Datasource

Перейди: `Connections → Data sources`

**Ожидаешь:** Datasource `TimescaleDB` (PostgreSQL) настроен и показывает зелёный статус при "Save & Test".

### 7.2 Дашборды

Перейди: `Dashboards`

**Ожидаешь:** Два дашборда — `Fleet Overview` и `Grid Detail`.

Открой `Fleet Overview` — должны быть видны активные гриды с телеметрией (позиция, мощность, блоки).

---

## Шаг 8 — Node-RED (бонус)

Открой: **http://localhost:1880**

**Ожидаешь:** Flows загружены — видны Spawn UI, PB Inject UI, Live Logs flows.  
Если flows пустые — импортируй вручную: меню `Import` → загрузи `docker/node-red/flows.json`.

---

## Шаг 9 — Тест устойчивости

### 9.1 NATS рестарт → Plugin восстанавливается

```powershell
docker compose restart nats
```

Подожди 15 секунд. Смотри лог плагина.

**Ожидаешь:** Plugin логирует `NATS disconnected`, потом `NATS reconnected`. SE не крашится. Телеметрия возобновляется.

### 9.2 Много гридов

Заспавни 5–10 гридов в SE вручную. Подожди 2 минуты.

```sql
SELECT COUNT(*), MAX(time), NOW() - MAX(time) AS lag FROM telemetry;
```

**Ожидаешь:** Все гриды есть в БД, лаг остаётся < 5 секунд.

---

## Итоговый чеклист

| # | Что проверил | Прошло? |
|---|---|---|
| 0.1 | Docker stack up, все контейнеры running | ☐ |
| 0.2 | NATS CLI pub без ошибки | ☐ |
| 0.3 | Таблицы в TimescaleDB созданы | ☐ |
| 1 | Plugin загружается, `NATS connected` в логе | ☐ |
| 2 | Телеметрия пишется в БД, лаг < 5с | ☐ |
| 5.1 | Gateway `/health` возвращает 200 | ☐ |
| 5.2 | `GET /grids` возвращает список | ☐ |
| 5.3 | `POST /spawn` спавнит грид в SE | ☐ |
| 5.4 | `DELETE /grids/{id}` удаляет грид | ☐ |
| 6.1 | PB inject — скрипт появляется и запускается | ☐ |
| 6.2 | PB логи приходят в `se.logs.pb.*` | ☐ |
| 7.1 | Grafana datasource зелёный | ☐ |
| 7.2 | Grafana дашборды показывают телеметрию | ☐ |
| 9.1 | NATS рестарт → Plugin reconnects, SE живёт | ☐ |

---

## Что делать если что-то не работает

| Симптом | Куда смотреть |
|---|---|
| Нет строк в `telemetry` | Consumer не запущен или не подключился к NATS |
| Plugin крашит SE | Лог `%AppData%\SpaceEngineers\Logs\` |
| Gateway 401 | Проверь `X-Api-Key` заголовок и конфиг |
| Gateway таймаут на `/spawn` | Plugin не отвечает событием — смотри лог плагина |
| Grafana "No data" | Datasource битый или таблица пустая |
| Node-RED пустые flows | Импортировать `docker/node-red/flows.json` вручную |
