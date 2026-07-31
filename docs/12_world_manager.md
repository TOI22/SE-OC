# WorldManager — Design Document

> Эволюция AutoWorldLoader в полноценный менеджер жизненного цикла миров для тестирования.

---

## Проблема

`AutoWorldLoader` v1 делает одно: читает конфиг при старте → ждёт главного меню → загружает мир. 

Для тестовой инфраструктуры нужно больше:

| Операция | AutoWorldLoader v1 | WorldManager (нужно) |
|----------|-------------------|----------------------|
| Открыть игру | ❌ внешний скрипт | ✅ |
| Закрыть игру | ❌ внешний `Process.Kill` | ✅ |
| Загрузить конкретный мир | ✅ (только при старте) | ✅ (в любой момент) |
| Выйти в главное меню (без сохранения) | ❌ | ✅ |
| Загрузить другой мир (без рестарта игры) | ❌ | ✅ |
| Скопировать мир из шаблона | ✅ (только при старте) | ✅ (в любой момент) |
| Удалить мир | ✅ (только в Dispose) | ✅ (в любой момент) |
| Проверить что мы в главном меню | ✅ (internal) | ✅ (публично) |
| Проверить что мир загружен | ❌ | ✅ |

---

## Архитектура

### Два слоя

```
┌───────────────────────────────────────────────────────────────┐
│  Слой 1: ВНУТРИ SE (Plugin)                                   │
│                                                               │
│  WorldManagerPlugin (IPlugin)                                 │
│    ← Слушает команды через файл-очередь (commands/*.json)     │
│    → Выполняет: LoadWorld, UnloadWorld (→ главное меню)       │
│    → Пишет статус в status.json                               │
└───────────────────────────────────────────────────────────────┘
         ↑↓  файловая система (AppData)
┌───────────────────────────────────────────────────────────────┐
│  Слой 2: СНАРУЖИ SE (WorldManagerClient)                      │
│                                                               │
│  Используется из: тестов, скриптов, других инструментов       │
│    → OpenGame() / CloseGame()                                 │
│    → LoadWorld(name) / UnloadWorld()                          │
│    → CopyWorld(template, name) / DeleteWorld(name)            │
│    → WaitForMainMenu() / WaitForWorldLoaded()                 │
└───────────────────────────────────────────────────────────────┘
```

### Почему файловая система, а не HTTP/NATS?

- **Нет дополнительных зависимостей** в Plugin (нет HTTP сервера внутри WorldManager)
- **Работает до загрузки мира** — NATS подключается GridSpawner плагин только после загрузки мира, а WorldManager нужен раньше
- **Простота** — файл записал → плагин прочёл → статус обновил

> **Альтернатива рассматривалась:** Named Pipe или TCP socket внутри плагина.  
> Отклонена: сложнее, та же проблема с "раньше загрузки мира".

---

## API (внешний клиент)

```csharp
public interface IWorldManagerClient : IDisposable
{
    // ── Процесс ──────────────────────────────────────────────────────

    /// Запускает SpaceEngineersLauncher.exe. Ждёт появления процесса.
    void OpenGame();

    /// Убивает SE процесс (SpaceEngineers.exe + SpaceEngineersLauncher.exe).
    void CloseGame();

    /// True если SE процесс существует в списке процессов ОС.
    bool IsGameRunning { get; }

    /// True если плагин сообщил состояние AtMainMenu.
    bool IsAtMainMenu { get; }

    /// True если плагин сообщил состояние InWorld.
    bool IsWorldLoaded { get; }

    /// Текущее состояние по последнему status.json.
    GameState CurrentState { get; }

    // ── Миры (файловая система, не требует запущенной игры) ──────────

    /// Копирует templatePath → Saves/{name}. Обновляет SessionName в .sbc.
    /// Если name уже существует — удаляет и копирует заново.
    void CopyWorld(string templatePath, string name);

    /// Удаляет мир из Saves по имени. No-op если не найден.
    void DeleteWorld(string name);

    /// True если мир с таким именем существует в Saves.
    bool WorldExists(string name);

    // ── Загрузка миров (требует запущенной игры + плагин) ────────────

    /// Загружает мир по имени из Saves.
    /// Если сейчас загружен другой мир — сначала вызывает UnloadWorld().
    /// Бросает TimeoutException если мир не загрузился за timeout.
    void LoadWorld(string name, TimeSpan? timeout = null);

    /// Выходит в главное меню БЕЗ сохранения.
    /// Бросает TimeoutException если не вышел за timeout.
    void UnloadWorld(TimeSpan? timeout = null);

    // ── Ожидание состояний ────────────────────────────────────────────

    /// Ждёт AtMainMenu. Бросает TimeoutException.
    void WaitForMainMenu(TimeSpan? timeout = null);

    /// Ждёт InWorld. Бросает TimeoutException.
    void WaitForWorldLoaded(TimeSpan? timeout = null);
}

public enum GameState
{
    Unknown,       // status.json не существует или не читается
    NotRunning,    // процесс не запущен
    Starting,      // процесс запущен, плагин ещё не написал status.json
    AtMainMenu,    // главное меню (MySession.Static == null)
    LoadingWorld,  // мир загружается (команда принята, Static ещё null)
    InWorld,       // мир полностью загружен (MySession.Static != null)
}
```

---

## Протокол: Plugin ↔ Client

Обмен через файлы в `%APPDATA%\SpaceEngineers\WorldManager\`:

```
WorldManager\
├── status.json          ← плагин пишет каждые ~0.5с
├── commands\
│   └── <guid>.json      ← клиент пишет команду, плагин удаляет после обработки
└── WorldManager.log     ← лог плагина
```

### `status.json`

```json
{
  "state": "InWorld",
  "world_name": "Test_Alpha",
  "plugin_version": "1.0.0",
  "updated_at": "2026-07-31T07:15:00Z"
}
```

`state` значения: `"AtMainMenu"` | `"LoadingWorld"` | `"InWorld"`

**Запись статуса — только при смене состояния (state transition):**

```
NotRunning → Starting     : Plugin.Init() — первый write
Starting   → AtMainMenu   : Update() детектирует MySession.Static == null
AtMainMenu → LoadingWorld : CommandDispatcher получил LoadWorld команду
LoadingWorld → InWorld    : Update() детектирует MySession.Static != null
InWorld    → AtMainMenu   : UnloadWorldHandler завершил выгрузку
```

Запись атомарная: `write(temp_file)` → `File.Move(temp, status.json)`, чтобы клиент никогда не прочитал частичный JSON.

**Клиент:**
- `FileSystemWatcher` на `status.json` для мгновенной реакции на переход
- Fallback polling раз в 2с (если FSW событие пропустило)
- `IsAtMainMenu` / `IsWorldLoaded` — computed properties из последнего `CurrentState`

> Это закрывает вопрос: **постоянный I/O каждые 0.5с — плохая практика**.
> Плагин пишет файл только когда что-то изменилось — обычно 4-5 раз за весь тест.

### Команды (`commands/<guid>.json`)

**LoadWorld:**
```json
{
  "command": "LoadWorld",
  "world_name": "Test_Alpha",
  "issued_at": "2026-07-31T07:15:00Z"
}
```

**UnloadWorld (выход в меню без сохранения):**
```json
{
  "command": "UnloadWorld",
  "issued_at": "2026-07-31T07:15:30Z"
}
```

Плагин обрабатывает команду → удаляет файл → обновляет `status.json`.

---

## Плагин: что меняется vs AutoWorldLoader v1

| | AutoWorldLoader v1 | WorldManagerPlugin v2 |
|---|---|---|
| Конфиг | `AutoWorldLoader.json` (один раз при Init) | Нет стартового конфига, команды в реальном времени |
| LoadWorld | `WorldLoader.LoadByPath()` через reflection | То же + команды из файловой очереди |
| UnloadWorld | ❌ | `MySession.Static.Save(false)` → `MySessionLoader.UnloadSession()` через reflection |
| Статус | ❌ | Пишет `status.json` каждые ~500ms в `Update()` |
| Автозапуск мира | ✅ из конфига | Опционально (обратная совместимость) |

### Новый reflection target для UnloadWorld

```csharp
// Выход в главное меню без сохранения
// Аналог того что делает SE при нажатии "Exit to Main Menu"
Type.GetType("Sandbox.Game.World.MySessionLoader, Sandbox.Game")
    .GetMethod("UnloadSession", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
    .Invoke(null, null);
```

> ⚠️ **Нужно проверить имя метода в актуальной версии SE** — это может быть `UnloadSession`, `ExitToMenu`, `UnloadAndExitToMenu` или аналог. Добавить в `PluginConsts` и верифицировать при первом тесте.

---

## Клиент: интеграция с NUnit тестами

```csharp
[TestFixture, Category("Integration")]
public class TelemetryTests
{
    private static IWorldManagerClient _wm;

    [OneTimeSetUp]
    public void FixtureSetUp()
    {
        var config = TestConfig.Load();
        _wm = WorldManagerClientFactory.Create(config);

        // Копируем шаблон мира
        _wm.CopyWorld(config.TestWorldTemplatePath, "Test_Telemetry");

        // Запускаем SE (AutoWorldLoader + WorldManager + GridSpawner плагины установлены)
        _wm.OpenGame();

        // Ждём главного меню (SE стартовал, плагины инициализированы)
        _wm.WaitForMainMenu(TimeSpan.FromMinutes(3));

        // Загружаем наш тестовый мир
        _wm.LoadWorld("Test_Telemetry", TimeSpan.FromMinutes(2));
    }

    [OneTimeTearDown]
    public void FixtureTearDown()
    {
        _wm?.UnloadWorld(TimeSpan.FromSeconds(30));
        _wm?.CloseGame();
        _wm?.DeleteWorld("Test_Telemetry");
        _wm?.Dispose();
    }

    // Между тестами одного Fixture — мир НЕ перегружается (быстро)
    // Для другого Fixture с другим миром:

    [Test]
    public void Telemetry_FlowsToDatabase() { /* ... */ }
}

[TestFixture, Category("Integration")]
public class SplitGridTests
{
    private static IWorldManagerClient _wm;

    [OneTimeSetUp]
    public void FixtureSetUp()
    {
        var config = TestConfig.Load();
        _wm = WorldManagerClientFactory.Create(config);

        // Другой мир для этого Fixture — без рестарта игры!
        _wm.CopyWorld(config.MultiGridWorldTemplate, "Test_Split");
        _wm.UnloadWorld();                              // выходим из предыдущего мира
        _wm.LoadWorld("Test_Split");                    // загружаем новый
    }
    // ...
}
```

---

## Структура проекта

```
WorldManager/                          ← отдельный репозиторий в TOI22 org
├── WorldManager.sln
├── WorldManager.Plugin/               ← net48, SE Plugin
│   ├── Plugin.cs                      ← IPlugin entry point
│   ├── Application/
│   │   ├── CommandDispatcher.cs       ← читает commands/*.json, роутит
│   │   ├── StatusWriter.cs            ← пишет status.json каждые 500ms
│   │   ├── LoadWorldHandler.cs        ← reflection → MySessionLoader.LoadSessionByPath
│   │   └── UnloadWorldHandler.cs      ← MySession.SetAsNotReady() + Unload() + MySandboxGame.ExitToMainMenu()
│   └── Domain/
│       ├── PluginConsts.cs
│       └── GameState.cs
│
└── WorldManager.Client/               ← netstandard2.0, для тестов и скриптов
    ├── IWorldManagerClient.cs
    ├── WorldManagerClient.cs
    │   ├── OpenGame()                 ← Process.Start(SpaceEngineersLauncher.exe)
    │   ├── CloseGame()                ← Process.Kill(SpaceEngineers)
    │   ├── CopyWorld()                ← файловая система (нет зависимости на SE)
    │   ├── DeleteWorld()              ← файловая система
    │   ├── LoadWorld()                ← пишет command json → ждёт status InWorld
    │   ├── UnloadWorld()              ← пишет command json → ждёт status AtMainMenu
    │   ├── WaitForMainMenu()          ← FileSystemWatcher на status.json + fallback polling 2s
    │   └── WaitForWorldLoaded()       ← FileSystemWatcher на status.json + fallback polling 2s
    ├── WorldManagerClientFactory.cs
    ├── WorldManagerConfig.cs
    └── GameState.cs                   ← shared enum (дублируется или через shared DLL)
```

---

## Что происходит с AutoWorldLoader?

**Вариант A (принятый): WorldManager полностью поглощает AutoWorldLoader.**

- `AutoWorldLoader` репозиторий остаётся как есть (архив, read-only)
- `WorldManager.Plugin` устанавливается вместо него в тестовой конфигурации
- Старый режим "загрузить мир при старте" поддерживается через `commands/startup.json`  
  (если файл существует при `Init()` — обрабатывается как `LoadWorld` команда)

---

## Вопросы — закрыты ✅

Подробности и ссылки на код: [`openquestions.md`](../../openquestions.md)

| ID | Вопрос | Ответ |
|----|--------|-------|
| WM-01 | Метод выхода в меню | **Без сохранения:** `MySession.SetAsNotReady()` → private `MySession.Unload()` → private `MySandboxGame.ExitToMainMenu()` |
| WM-02 | Сохраняет ли `UnloadAndExitToMenu`? | **Да, всегда.** Для тестов использовать `SessionControl.ExitToMainMenu(saveWorld: false)` |
| WM-03 | FileSystemWatcher внутри SE? | **Работает.** FSW события на ThreadPool → `ConcurrentQueue` → `Update()` на game thread |
| WM-04 | `MySession.Static == null` = главное меню? | **Да.** `Static == null` → AtMainMenu; `!Ready` → LoadingWorld; `Ready` → InWorld |
| GS-01 | Reflection targets GridSpawner | `MyEntities.GetEntityById` — public static; `DisplayName` — public setter; `ShowNotification` — public static |

**Реализация:** [`WorldManagerHelpers.cs`](../../WorldManager/WorldManager.Plugin/Application/WorldManagerHelpers.cs) · [`GridSpawnerHelpers.cs`](../SEOC.Plugin/GridSpawnerHelpers.cs)
