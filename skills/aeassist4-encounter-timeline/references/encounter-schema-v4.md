# AEAssist4 Encounter Schema v4 Reference

An `.encounter.json` document describes boss/encounter facts only (job-agnostic).

## Top-Level Whitelist (`TimelineDocumentValidator`)

| Field | Required | Description |
|---|---|---|
| `schemaVersion` | Yes | Must be `4` |
| `kind` | Recommended | `"encounter"` |
| `id` | Recommended | Encounter identifier (e.g., `"m2s"`, `"fru"`) |
| `title` | Optional | Human-readable title |
| `territoryId` | Optional | Game TerritoryType row ID (`uint`) |
| `contentId` | Optional | Game ContentFinderCondition row ID (`uint`) |
| `encounter` | Optional | FFLogs encounter ID (`int`) |
| `zone` | Optional | FFLogs zone ID (`int`) |
| `patch` | Optional | Patch label (e.g., `"7.5"`) |
| `layout` | Optional | Spatial arena layout metadata |
| `schedule` | Yes | Encounter schedule object (see below) |
| `evidence` | Optional | Array of `{ kind, claim, sources?, metrics? }` provenance records |
| `unresolved` | Optional | Array of `{ id, kind, detail, currentDefault? }` open questions |

Unknown top-level properties are rejected.

## `schedule` Object (`TimelineScheduleReader`)

Allowed properties: `lengthMs`, `segments`, `dotBlacklist`, `targets`, `events`, `phaseGraph` (`burstWindows` is forbidden in encounter schedules).

- `lengthMs`: positive integer total fight length in milliseconds.
- `segments[]`: sorted, non-overlapping global windows `{ startMs, endMs, window }`:
  - `window`: `+`-separated flags from `untargetable | invulnerable | action-locked | player-dead`.
- `dotBlacklist[]`: `{ dataId, name? }` enemies immune to DoTs (unique `dataId`).
- `targets[]`: `{ id, dataId, role, spawnMs, despawnMs?, targetable?, bnpcNameId?, name? }`:
  - `role`: `"focus"` or `"aoe"` (at most 2 `focus` targets may be targetable concurrently).
  - `targetable`: optional `[[startMs, endMs], ...]` intervals within `[spawnMs, despawnMs ?? lengthMs]`.
- `events[]`: global encounter mechanics (see Event Schema below).
- `phaseGraph`: `{ initialPhaseId, phases[] }`.

## `phaseGraph.phases[]`

Allowed properties per phase:

| Field | Type | Notes |
|---|---|---|
| `id` | `string` | Unique phase ID |
| `name` | `string?` | Display name |
| `entryTrigger` | `Trigger?` | Optional entry trigger metadata |
| `windows` | `PhaseWindow[]` | `{ offsetMs, durationMs, window, targetId? }`, sorted & non-overlapping per `targetId` |
| `events` | `Event[]` | Phase-local mechanics ordered by non-decreasing `offsetMs` |
| `transitions` | `Transition[]` | `{ targetPhaseId, trigger, priority? }` (highest `priority` wins on ties; declaration order breaks ties) |
| `syncPoints` | `SyncPoint[]` | `{ expectedOffsetMs, windowBeforeMs?, windowAfterMs?, trigger }` |
| `reentrant` | `bool` | `true` allows re-entering the phase (e.g., unordered phase pools) |

## Trigger Kinds (`trigger.kind`)

- `time`: `{ "kind": "time", "atMs": <long>=0 }`
- `hp-below`: `{ "kind": "hp-below", "hpPercent": <0..100], "entityDataId"?: <uint>, "bnpcNameId"?: <uint> }`
- `ability-cast`: `{ "kind": "ability-cast", "actionId": <uint>0, "entityDataId"?: <uint>, "bnpcNameId"?: <uint> }`
- `action-effect`: `{ "kind": "action-effect", "actionId": <uint>0, "entityDataId"?: <uint>, "bnpcNameId"?: <uint> }`
- `actor-spawn`: `{ "kind": "actor-spawn", "nameId"?: <uint>, "entityDataId"?: <uint> }`
- `targetable-changed`: `{ "kind": "targetable-changed", "targetable": <bool>, "entityDataId"?: <uint>, "bnpcNameId"?: <uint> }`
- `voice-line`: `{ "kind": "voice-line", "text": "<string>" }`
- `variable`: `{ "kind": "variable", "variableName": "<string>", "variableValue": <scalar> }`
- `any` / `all`: `{ "kind": "any"|"all", "children": [ <Trigger>, ... ] }`

## Event Schema (`events[]`)

Allowed properties:

- `id` (`string`, globally unique across all phases & root)
- `offsetMs` (`long >= 0`, relative to phase start or fight start)
- `actionId` (`uint >= 0`, `0` if untyped)
- `name` (`string?`)
- `castMs` (`long >= 0`, default `0`)
- `impactOffsetMs` (`long >= 0`, default `castMs`)
- `kind`: `Raidwide | TankBuster | Bleed | MultiHit | Knockback | Stack | Spread | Enrage | Mechanic`
- `damageType`: `Unknown | Physical | Magical | Darkness`
- `severity`: `Low | Medium | High | Lethal`
- `phaseId` (`string?`)
- `skippable` (`bool`, default `false`)
- `tags` (`string[]?`)
