# AEAssist4 Job Timeline Schema v4 Reference

A `.job.json` document binds a specific `acrId` to an encounter (`encounterId` + `encounterHash`) and lowers deterministically via `TimelineJobLowering` into host `TimelineNode` trees (`NodeCapacity=1024`, `ActionCapacity=1024`, `VariableCapacity=64`).

## Top-Level Whitelist (`TimelineDocumentValidator`)

| Field | Required | Description |
|---|---|---|
| `schemaVersion` | Yes | Must be `4` |
| `kind` | Recommended | `"job"` |
| `acrId` | Yes | Target rotation ID (e.g. `"ai.bard"`, `"ai.mch"`, `"ai.pct"`, `"ai.war"`, `"ai.whm"`) |
| `id` | Recommended | Document identifier (e.g. `"bard-m2s"`) |
| `title` | Optional | Display title |
| `encounterId` | Recommended | Paired `.encounter.json` ID |
| `encounterHash` | Recommended | 16-hex-char `TimelineScheduleHash` of the paired encounter schedule |
| `variables` | Optional | Array of `{ name, kind, default }` (`kind` in `Bool | Int64 | FiniteDouble | Utf8String | DurationMs`) |
| `burstPlan` | Optional | `{ windows: [ { startMs, endMs, mode, phaseId?, offsetMs?, action?, reason?, origin?, locked? } ] }` or bare array `[ ... ]` (`mode` in `allowed \| forbidden \| Allowed \| Forbidden`) |
| `mitigationPlan` | Optional | Array of `{ id?, eventId, phaseId?, offsetMs?, leadMs?, command\|setting\|hotkey\|action\|actions, actionKey?, scope?, exclusivityGroup?, origin?, locked? }` |
| `jobResponse` | Optional | Job-specific response payload bound to `scheduleHash` |
| `rules` | Optional | Array of `{ id?, when\|condition, then\|actions, repeat?, cooldownMs?, origin?, locked? }` |
| `scripts` | Optional | Array of unique relative `.cs` script file paths inside the timeline directory (no `..` traversal) |
| `root` | Optional | Explicit `TimelineNode` tree |
| `schedule` | Optional | Optional embedded `TimelineSchedule` (for unified job+schedule documents) |
| `evidence` | Optional | Provenance entries |
| `unresolved` | Optional | Open items / uncovered mechanics |

## `origin` and `locked` Merge Semantics

- Auto-generated entries carry `"origin": "auto", "locked": false`.
- User-edited or pinned entries carry `"origin": "manual"` and/or `"locked": true`.
- Re-running `generate-job --existing <old.job.json>` preserves all manual/locked entries and warns if a locked event moved by `> 2000ms` or was removed.

## `rules[]` Format

- `when` (or `condition`): any valid condition tree (`phase`, `encounter`, `entity`, `action`, `jobGauge`, `bardGauge`, `statusByDataId`, `sourceStatus`, `target`, `event`, `variable`, `fact`, `compare`, `constant`, `not`, `all`, `any`, `script`).
- `then` (or `actions`): non-empty array of action entries:
  - `{ "kind": "command", "name": "<commandName>" }`
  - `{ "kind": "setting", "mutationKey": "<mutationKey>" }` (`burst.off` / `burst.on` built-in for all ACRs)
  - `{ "kind": "hotkey", "hotkeyKey": "<hotkeyKey>" }`
  - `{ "kind": "variable", "name": "<varName>", "valueKind"?: "Bool", "value": true }`
  - `{ "kind": "script", "entry": "<hookName>" }`
- `repeat`: `"once"` (default), `"everyFrame"`, or `"cooldown"` (with `cooldownMs`).

## Node Kinds (`root`)

| `kind` | Fields | Notes |
|---|---|---|
| `sequence` | `children[]` | Executes children sequentially; blocks until child finishes |
| `parallel` | `children[]`, `mode?` (`WaitAll` \| `FirstWins`) | Runs branches concurrently |
| `loop` | `times` (`0..1024`), `children[]` | `times=0` is infinite and MUST contain a `wait`, `delay`, or `confirmed` |
| `scope` | `timeoutMs` (`1..3600000`), `holdBurst?`, `phaseBound?`, `children[]` | Scoped child sequence with timeout; `phaseBound: true` requires encounter `phaseGraph` |
| `confirmed` | `actionKey` | Must sit inside `scope` and immediately follow an ordered `action` node with a `command` entry |
| `wait` | `condition` | Blocks until condition evaluates to `True` (max once per frame) |
| `delay` | `durationMs` (`0..3600000`) | Waits `durationMs` on frame clock |
| `action` | `actions[]` | Dispatches all actions in the same frame |
