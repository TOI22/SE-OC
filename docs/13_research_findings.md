# TOI22 Research Findings & Implementation Notes

Research performed using DeepSeek v4 Pro for `d:\repos\SE.Plugins\TOI22\openquestions.md`.

---

## Summary of Findings

### 1. WM-01 — Exit to Main Menu Method
- **Standard Call:** `MySessionLoader.UnloadAndExitToMenu()` (calls `MySession.Static.Save()` then exits).
- **No-Save Exit:** Call private `MySession.Static.Unload()` directly, followed by `MySandboxGame.Static.ExitToMainMenu()`.
- Implementation: `TOI22.WorldManager.Helpers.SessionControl.ExitToMainMenu(saveWorld: false)`.

### 2. WM-02 — UnloadSession Save Behavior
- `UnloadSession` **always saves** by default.
- To avoid overwriting template save files during automated testing:
  1. Call `MySession.Static.SetAsNotReady()`.
  2. Invoke `Unload()` via reflection on `MySession.Static`.
  3. Invoke `ExitToMainMenu()` on `MySandboxGame.Static`.

### 3. WM-03 — FileSystemWatcher Thread Safety
- `FileSystemWatcher` works inside SE without OS file lock conflicts.
- **Thread Safety:** FSW events trigger on `ThreadPool` background threads.
- Direct calls to game objects from FSW thread will crash or corrupt SE state.
- **Solution:** Enqueue file events in a `ConcurrentQueue<string>` and process during the main game loop (`Update()`).
- Implementation: `TOI22.WorldManager.Helpers.ThreadSafeCommandWatcher`.

### 4. WM-04 — Game State Detection
- `MySession.Static == null` -> **AtMainMenu** (world fully unloaded).
- `MySession.Static != null && !MySession.Static.Ready` -> **LoadingWorld**.
- `MySession.Static != null && MySession.Static.Ready` -> **InWorld** (fully loaded and playable).
- Implementation: `TOI22.WorldManager.Helpers.WorldStateDetector`.

### 5. WM-05 — Status Writer without Constant Polling
- Use atomic file writes (`File.WriteAllText` to temp file + `File.Replace`/`File.Move`).
- Only emit updates when `WorldState` actually transitions.
- Implementation: `TOI22.WorldManager.Helpers.AtomicStatusWriter`.

### 6. GS-01 — Reflection Targets for GridSpawner v2
- `MyEntities.GetEntityById(long entityId)` -> Static public method on `Sandbox.Game.Entities.MyEntities`.
- `MyCubeGrid.DisplayName` -> Standard public getter/setter inherited from `VRage.Game.Entity.MyEntity`.
- `MyVisualScriptLogicProvider.ShowNotification` -> Public static method on `Sandbox.Game.GameSystems.MyVisualScriptLogicProvider`.
- Implementation: `TOI22.GridSpawner.Helpers.GridSpawnerReflection`.

### 7. GS-02 — EntityId Stability Across Save/Load
- `EntityId` **is stable** across reloads of the **same world save file** (stored in `.sbs` XML).
- `EntityId` **changes** when spawning grids dynamically or initializing from template worlds.
- **Solution:** Use `LogicalId` stored in `CustomData` (e.g., `LogicalId=TestGrid_01`) or `DisplayName`.
- Implementation: `TOI22.GridSpawner.Helpers.LogicalIdTracker`.

---

Generated files in `temp4`:
- [WorldManagerHelpers.cs](file:///d:/repos/SE.Plugins/temp4/WorldManagerHelpers.cs)
- [GridSpawnerHelpers.cs](file:///d:/repos/SE.Plugins/temp4/GridSpawnerHelpers.cs)
- [RESEARCH_SUMMARY.md](file:///d:/repos/SE.Plugins/temp4/RESEARCH_SUMMARY.md)
