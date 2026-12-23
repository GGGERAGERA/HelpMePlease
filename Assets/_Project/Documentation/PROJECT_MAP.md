# Subject#42 — project map

Current production and development navigation. Historical QA reports describe their own snapshots.

## Game design

[Directed Station Contract (23.12.2026)](../../../docs/DIRECTED_STATION_CONTRACT.md) is the current combat, hero, constructor, reward and progression contract. Read the relevant section only. [GDD Core](Subject42_Game_Design_Bible_Core.md) and [full Bible](Subject42_Game_Design_Bible.md) contain principles and historical rules; read matching sections for systems not covered by the new contract. Update accepted decisions in the same work, per [AGENTS.md](../../../AGENTS.md).

## Production flow

Enabled build scenes, in order:

1. `Scenes/MainBuild/StartScreen.unity` — entry and settings.
2. `Scenes/MainBuild/MainMenu.unity` — Bunker selection, progression, missions and minigames.
3. `Scenes/MainBuild/MVP.unity` — exploration, combat, world events and rewards.

Paths here are relative to `Assets/_Project`. `RunRoute` defines an optional tutorial sector 0 and five exploration sectors; exiting sector 5 leads to the final boss through `RunFlowController`. `RunStateManager` owns cross-scene state and run identity. `RunEndService` handles return, death and confirmed victory.

`ProductionSceneComposition` assigns typed services/configs and scene bindings before consumers run. Shared authored service prefabs are in `prefabs/Bootstrap`; readiness controls scene reveal. Character assets in `Data/Characters` hold prefab references and hero stats. `PlayerLoadoutFactory` builds the loadout. Production uses a mouse-directed `TelekineticRig`: a permanent grid (8 open placeable cells to 80), auto-fire, rewards into reserve and optional Tab placement. Older orbit paths are historical compatibility/lab behavior. WeaponData and Pistol/Laser prefabs still have live consumers; they are retained.

## Runtime ownership

| Domain | Sources and assets |
| --- | --- |
| Run/lifecycle | `scripts/Run`, `Data/Stages`, `Data/SurfaceMap` |
| Directed combat | `scripts/Combat/Telekinetic`, `scripts/Combat/OrbitalStation`, `scripts/Combat/Player`, `Data/Characters`, `prefabs/Orbital` |
| Bunker | `scripts/Bunker`, `prefabs/Bunker`, `Data/Meta` |
| World | `scripts/World`, `Data/World`, `Data/WorldEvents`, `prefabs/Environment` |
| UI/progression | `scripts/UI`, `scripts/Selection`, `scripts/Progression`, `prefabs/UI`, `Data/UI`, `Data/Upgrades` |

Production Corridor uses `Data/WorldEvents/Corridor` and `prefabs/Environment/WorldEvents/Corridor/PF_CorridorEvent.prefab`. Orbital Relay uses `prefabs/Environment/WorldEvents/OrbitalRelayEvent.prefab` and `Data/World/Events/OrbitalRelayConfig.asset`. Production, tutorial and WorldSystemsLab share these runtimes; Labs provide adapters and controls.

## Development

All development tools/scenes/tests live under `Dev` and are excluded from the production scene graph. Runtime tools are guarded for Editor/development builds.

| Entry | Location | Purpose |
| --- | --- | --- |
| Bunker debug | `Dev/Editor/BunkerDebugTools.cs` | Isolated test profiles, bunker smoke |
| GoldenPathLab | `Dev/Debug/GoldenPathLab`, `Dev/Tests/Core/Editor/Subject42GoldenPathTests.cs` | Opt-in bot and real directed route, outcomes, reset |
| OrbitalLab | `Dev/Labs/OrbitalLab` | Reward, enemy and custom orbit scenes |
| WorldSystemsLab | `Dev/Labs/WorldSystemsLab` | Shared world systems and event adapters |

Authoring/diagnostics are in `Dev/Editor` under `Tools > Subject42 > Dev`. See [Labs](../Dev/Labs/README.md) and [tests](../Dev/Tests/README.md). `Artifacts/GeneratedQA` is ignored reproducible output.

## Integrity boundary

`ProductionBoundaryAuthoringTests` checks saved production scenes/prefabs/configs and their serialized dependency closure for Dev dependencies, broken references and missing scripts. Explicit optional nulls are accepted. `Tools/QA/Test-ProductionScriptBoundary.ps1` compiles actual Unity response files with every project Dev source removed. The project retains Unity's predefined assemblies; the final asmdef decision and verification are in `docs/phase7-cleanup.md` at repository root.

Artist libraries, audio, gameplay balance and namespaces were not broadly reorganized. Dead assets were removed only after GUID and source-consumer audit; live import roles and moved identities are preserved.

[Repository audit](../../../docs/REPO_AUDIT_2026-12-23.md): historic generated QA is archived in Git; artist VFX library stays. Exclude vendor art and old reports from routine source searches.
