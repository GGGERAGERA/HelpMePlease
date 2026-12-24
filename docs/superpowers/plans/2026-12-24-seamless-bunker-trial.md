# Seamless bunker trial implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox syntax.

**Goal:** A true survival room in the existing bunker, entered physically rather than through a loading screen.

**Architecture:** Keep `TrialSession` and `TrialProgression`; compose the same production combat systems inside the existing room, in an active-only local context. Existing bunker navigation, actor, camera and panels remain authoritative outside the room; on exit all temporary combat state is disposed. Integrate with existing football geometry/door framing and the shared combat card prefab rather than copying mechanics.

**Tech Stack:** Unity 6000.3.13f1, C#, 2D URP, existing PlayMode test request queue. **Spec:** `docs/TrialChamber.md` first section supersedes prototype history.

## Global constraints

- Keep current work branch TestByDantes, commit checked stages, no separate Windows build or push without instruction; avoid refreshing while user is actively playing.
- 3 sec entry countdown, 90 sec / three 30 sec waves, 10/20/30 gold once on improved milestones, no surface progression; no new scene transition.
- Preserve the south route to arcade, existing actor selection, world/UI language, user saves, all other bunker functions, and football assets archived.
- Existing combat stack and reward card visual presets, actual game mines, actual local anomaly data/effects; no duplicate singleton stack or assets; only room-specific adapters where necessary.

## Tasks

### 1. Room trigger and state machine (tested without exposing old scene transition)
- [ ] Read current MainMenu authored football arena, `FootballPlayerArea`, `BunkerMinigame`, `BunkerTrialStation`, `ProductionBunkerFlowTests`, `TrialSessionTests`. Check physical bounds and gate using Unity editor inspection; do not make a new hard-coded fake room.
- [ ] Add failing EditMode tests of `TrialEntryState` in `TrialSessionTests`: `Enter`, `Leave`, `Advance(dt)`, `Finish`, `Reset` produce a single countdown/start; leave before 3s cancels; no immediate restart when inside; external pause does not advance timer; invalid delta ignored. Test multiple colliders separately in PlayMode as a single player.
- [ ] Implement `TrialEntryState` beside `TrialSession`, reusable room trigger using the bunker controlled player; no connection to `StartTrial()` until actual in-place combat exists. Run focused tests red/green. Commit.

### 2. In-place combat composition, cleanup and record
- [ ] Trace `CharacterSpawner.Start`, `OrbitalStationRuntime`, `BunkerPlayerLoadoutController`/`PlayerRuntimeReference`, `GameplayAreaService`, `EnemySpawner`, `ExperienceManager`, `UpgradeManager`, `RunStateManager.BeginTrialRun`/clear and `RunEndService`. Determine precisely which scene-local components are needed; share production prefab(s) and common initialization rather than duplicating a scene. Existing bunker actor holds camera/panel/intro references and must not be destroyed.
- [ ] Failing sandbox PlayMode test: actual bunker actor crosses inner trigger; same loaded scene and bunker objects; selected combat character available, real mouse-directed station and spawn within room; existing actor/camera/selection restored; death/cancel/completion cleanup and 10/20/30 lifetime reward exactly once; next normal surface run unaffected. Use separate coroutine after EnterPlayMode. Add guard against duplicate global context, partial startup and repeated trigger.
- [ ] Implement room-specific `BunkerTrialController` with scoped activation of the existing combat composition and shared `TrialSession`/`TrialProgression`; avoid normal RunEndService transition, preserve original transform/control/camera and restore on failure. Configure combat bounds to actual football room; keep actor safe outside. Reuse shared initialization via a narrow extracted helper if needed, not clone combat scripts. Keep old MVP trial entry until in-place test passes, then remove its player-facing invocation (retain legacy fixtures until migrated).
- [ ] Red/green focused lifecycle; verify ordinary surface and bunker minigame regressions; commit.

### 3. Real hazards, moving zones and difficulty
- [ ] Locate production anomaly prefabs/data and `LevelAnomalyController` site-scoped lifecycle; inspect existing `FootballMinigame` moving zone pattern without reactivating football. Inspect existing `p_EnvirMine2` and `p_Enemy_LandMine1` to choose actual environmental mine. Test actual spawned sites move within room, hazard and visual contour follow transform, enemies and bullets affected, no stray effects or mines outside room and safe entrance.
- [ ] Spawn in existing area from reusable assets; progressively introduce the three anomalies, pressure and distributed traps. Clear all owned objects on death, cancel, complete. Validate 90 game seconds with normal HP and real combat; confirm no permanent upgrades other than record gold. Record test evidence, commit.

### 4. Authored room and shared UX
- [ ] Use existing bunker floor, walls, industrial props and existing gate/actual minimap navigation. Mark inner entry on floor, show countdown, timer/wave/record, actual combat health, shared existing reward cards and presets; no surface route/weather/map. Keep protected southern navigation. Disable interaction in the arena while active.
- [ ] PlayMode: visual actual RU/EN captures of idle/entry/countdown/active room, moving boundary, actual reward card (frame, hover/disabled state), result; compare against current standard card prefab. Test wide/narrow HUD and camera, ordinary bunker panels/arcade route, reset and restart. Human visual review before treating this as final. Commit only verified changes.

### 5. Separate subsequent bunker life pass (not part of room runtime)
- [ ] Reuse existing NPC, dialogue/localization and story progression. First technician + existing sleeping NPC with contextual first attempt/return/record dialogue; no duplicated dialogue systems. Physical changes only after meaningful milestones. Make the room feel inhabited before proposing additional rooms; verify without adding new motion/character art requirements unless the user decides.
