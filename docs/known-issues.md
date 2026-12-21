# Known issues

Contested or previously misread game data, with the evidence that settles each one so it is not
re-litigated. Evidence comes from the shipped build: `scripts/*.vdata_c` and the map VPKs, read with
the mount's own readers.

This file holds the settled game-data questions only. The player-visible defects live in the project's
own register on the Capy Drive (`project-citadel-mount/docs/known-issues.md`), and the rule-level gaps are
rows in the parity documents beside it; a question lands here when the shipped data answers it and the
answer should stop being argued about.

## KI-008 — The shrine's three health fields

**Status:** settled. A shrine has one pool, the map's `building_health`. The class's three
`m_iMaxHealth*` fields are per-role defaults that no shipped map uses.

**Question.** `scripts/npc_units.vdata`'s `destroyable_building` entry carries
`m_iMaxHealthGenerator` 5000, `m_iMaxHealthGeneratorSecond` 10000 and `m_iMaxHealthFinal` 8775. Are
these three stages of one structure's health, or the health of separate structures?

**Evidence** (entity dump of the installed build, re-read 2026-12-21 against `pak01_dir.vpk` of
2026-12-02 and `server.dll` `d111f9d4…`):

- `dl_midtown` places four `destroyable_building` entities, two per team:
  `[PR#]amber_t3_generator_purple`, `[PR#]amber_t3_generator_yellow` and the Sapphire pair. Each is
  its own entity with its own `TrooperApproach`, `LaneNum` (1 or 6), `BackdoorProtectionTrigger`,
  barricade, model and `building_health = 8000`, `final = 0`. They are the two shrines of each base
  under names from the older generator design; the `approach_*_shrine` anchors, the
  `*_shrine_counter` they feed and the `shrine_*` models all say so.
- `new_player_basics` and `hero_testing` add the other role: `*_building_final`, `final = 1`,
  `building_health = 40000`, model `models/props_gameplay/base_core.vmdl`, with `OnUnderAttack` and
  `OnAttackSubsided` fog outputs. `dl_midtown` has no final building; its patron is `npc_boss_tier3`.
- No shipped map uses 5000, 10000 or 8775. Every map entity carries its own `building_health`: 8000
  on `final = 0` buildings, 40000 on `final = 1`.
- Nothing sends an input to a shrine in any map. A scan of all entities in `dl_midtown`,
  `new_player_basics` and `hero_testing` finds no connection whose target is a
  `destroyable_building`. Their `OnDestroyed` outputs reach only their own barricade brush
  (`Kill`), a per-team `math_counter` (`Add 1`, `max = 2`), their shrine lights, and, for the final
  building, a spawn template. No health handoff exists in either direction.
- The names are role names, not stage names. This data spells staged health with `Phase`: the
  patron's `m_nPhase2Health`, `m_flPhase1Dying*`, `m_flLaserDurationPhase2`. `Generator` and
  `GeneratorSecond` are two generators; `Final` is the final building.
- The three names are registered in the `destroyable_building` vdata schema field table, beside the
  entry's other fields. The only code that names `building_health` builds the entity class's key-value
  descriptor table, which is how a map's number reaches the entity. The three fields are parsed into
  the unit entry struct and picked up by nothing that ships a number of its own.

**Decision.** The fields are the health of separate structures. A shrine's health is the map's
`building_health` (8000 in `dl_midtown`), and the two shrines of a team are independent targets.
`m_iMaxHealthGeneratorSecond` belongs to a second generator instance and `m_iMaxHealthFinal` to the
final building; neither is a second or third pool of one shrine. Nothing in the game gives a
structure sequential health pools, so the mount does not either.

`Build/Tests/objective-check.csx:46` asserts 8000 for every `destroyable_building`, which matches the maps.

**Implementation.**

- `Editor/DeadlockMount/Resource/MountedStructure.cs:58-66`: the spawn menu's shrine prefab takes the
  maps' 8000, not the unit entry's 8775; the generator prefab keeps 8000 at the training maps' own
  generator model; the final building keeps 40000 at `base_core.vmdl`. `Health` at `:161-169` takes
  the prefab's own value and never reads `m_iMaxHealthFinal`.
- `Code/Deadlock/DeadlockPracticeTarget.Objective.cs:10`: the header states one pool.
- Map-placed shrines already matched the data and are unchanged: `MapLoader.Encounters.cs:318` takes
  `Capacity` from the entity's `building_health`, `Code/Deadlock/DeadlockShrineCounter.cs:8-14` counts
  the two per team, and the barricade brush, the shrine lights and the generator-to-titan beam all
  answer `OnDestroyed`.

**Not verified.** Which of the two generator fields a given generator uses. Both are read only by
the vdata parser's generic field table, no map exercises either, so whether `GeneratorSecond` is a
second generator or a later revision of the first cannot be read off the shipped data. No mount
code depends on the answer.
