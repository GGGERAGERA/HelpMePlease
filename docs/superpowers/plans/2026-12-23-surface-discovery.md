# Surface discovery — implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** After genuine first-clear victory, show the next real route in the existing bunker summary, so the player sees the world change.

**Architecture:** SurfaceMapService remains the authority for access; return only IDs that really transition Locked → Available. Pass through the finished RunSummary and render a localized, noninteractive line. No new persistence, gates, rewards, content or combat changes.

**Tech Stack:** Unity 6000.3, C#, TMPro, EditMode integration tests.

**Spec:** Existing Directed Station Contract; user requested discovery and story progression on 23.12.2026. Preserve A/C/D lanes, F1 and paid Escape Protocol. Long-term proposal (not implemented): give each unlocked route a different question/evidence, use the mission framework and proven Relay event, not the disabled False Signal mission, plus existing anomaly/weather/event combinations; add actual biomes only once playable. The first demo is a beginning with a visible locked destination, not a promise of finished world content.

## Global constraints
- Don't invent rewards, unlocks, plot or finished biomes. Keep save format and existing gates; no push.
- Text only on a real new route; never repeat on death, early extraction, dev victory, already-completed or already-available neighbor. F1 access remains governed by the real protocol.
- Preserve gold, core receipt, completion text, localization and the next-run graph.

## Task: first-clear feedback
- [x] Add failing GoldenPath assertion for route line and actual expected newly available IDs; no line on non-victory.
- [x] Run test, observe missing line.
- [x] Add service overload with newly-opened IDs, use it when publishing final run summary, add localized discovery line in existing notification with enough space for core receipt.
- [x] Add service assertions: no duplicate, death/return/dev cannot announce, unlocked neighbor not counted, reload still available.
- [x] Run targeted service/golden path tests, inspect screenshot and diff; commit verified step.

## Discovery roadmap (proposal, not live content)

1. First clear opens a specific next route with a visible reward receipt (this task). Existing entry A1/C1/D1 changes to its A2/C2/D2 successor. Those are layouts/conditions, not three finished biomes.
2. One real investigation in a later expedition, built from the already-tested Relay: recover a signal fragment and extract. The evidence reveals a new question, not just 100 gold. Signal Trace is currently unavailable because False Signal is disabled; do not unlock its old incomplete event just to populate the story. Mission target must remain reachable after a lane advances.
3. Three existing Escape Protocol stages 5/10/15 cores: each stage should eventually produce a meaningful briefing or real objective. The 15-core stage already opens the F1 final challenge when funded. Intermediate unlock IDs are currently empty. Do not promise rewards that do not exist; keep prices and current gates until human playtest.
4. Demo ends with one real revelation and a future destination. Full release adds artist-created biomes, encounters and story chapters incrementally; don't pad with recolors sold as new biomes.

Verification: expected missing-line failure at 16:19; 8/8 targeted tests at 16:23 (five map tests and three production transition outcomes). Victory capture shows NEW ROUTE OPEN: D2 alongside actual core and gold receipts.

## Follow-up: find the discovered route at the gate
- [x] Add failing real-entry assertion that the node badge and selected card identify the expedition, with RU/EN no overflow.
- [x] Show actual entry ID on the existing duration badge and route card; preserve internal sector numbering, durations, risk and reward.
- [x] Verify first and second runs; inspect real RU/EN captures.
- [x] Commit scoped presentation change.

Follow-up verified: first red exposed generic sector title; second red exposed a two-line badge. Final 3/3 production transition outcomes, both languages, actual D2 successor selected and launched; summary dismisses on opening route UI.

## Follow-up: narrative prototype at the existing terminal
- [x] Verify missing story briefing on first and intermediate stages, RU/EN and no overflow; verify ordinary Guardian victory doesn't pretend to fund the protocol.
- [x] Draft three short localized clues as optional authored briefings on each stage: lost outside connection, signal from sealed F1, signal repeats number 42. This is a working story hook, not final lore. No new gate, award, dialogue system, biome or mission requirement. Preserve funded/completed messages and all core costs.
- [x] Re-run the actual terminal/Relay/F1 integration and ordinary victory; capture the terminal. Commit.

Verified 16:42: both expected red failures, then 7/7 tests (terminal/F1, ordinary win and five state checks), both languages, actual terminal briefings and clean return receipt.
