# AEAssist4 Timeline Reactive Rules & Script Cheatsheet

## Part 1: Supported Schema v4 JSON DSL (Available Now)

### Condition Kinds (`when` / `wait.condition`)

- **Logical**:
  - `constant`: `{ "kind": "constant", "value": "True" | "False" | "Unknown" }`
  - `not`: `{ "kind": "not", "operand": <Condition> }`
  - `all` / `any`: `{ "kind": "all"|"any", "operands": [ <Condition>, ... ] }`
- **Phase & Encounter**:
  - `phase`: `{ "kind": "phase", "fact": "PhaseId", "op": "Equal"|"NotEqual", "value": "<phaseId>" }`
  - `phase`: `{ "kind": "phase", "fact": "PhaseElapsedMs", "op": "GreaterOrEqual", "value": 15000 }`
  - `encounter`: `{ "kind": "encounter", "fact": "CombatElapsedMs"|"InCombat"|"CountdownRemainingMs"|"TerritoryId"|"ContentId"|"IsPvp"|"IsHighEndDuty"|"IsLevelSynced", "op": "<op>", "value": <int64> }`
- **Entity & Status**:
  - `entity`: `{ "kind": "entity", "bossOnly": true, "fact": "Exists"|"HpPercent"|"HpPermille"|"IsTargetable"|"IsCasting"|"CastActionId"|"CastRemainingMs"|"Count", "op": "<op>", "value": <int64>, "dataId"?: <uint>, "bnpcNameId"?: <uint> }`
  - `statusByDataId` / `sourceStatus`: `{ "kind": "statusByDataId", "statusId": <uint>, "targetScope": "player"|"currentTarget"|"boss"|"anyParty", "targetDataId"?: <uint>, "minimumRemainingMs"?: <long> }`
  - `event`: `{ "kind": "event", "eventKind": <byte>, "dataId"?: <uint>, "actorDataId"?: <uint>, "rejected"?: <bool> }`
- **ACR & Job**:
  - `action`: `{ "kind": "action", "actionKey": "<key>", "fact": "Available"|"Unlocked"|"Usable"|"CooldownRemainingMs"|"Charges"|"ResolvedId", "op": "<op>", "value": <int64> }`
  - `jobGauge`: `{ "kind": "jobGauge", "fact": "<gaugeField>", "op": "<op>", "value": <int64> }`
    - `ai.bard`: `ActiveSong`, `SongRemainingMs`, `Repertoire`, `SoulVoice`, `CodaCount`
    - `ai.war`: `beast`
    - `ai.whm`: `lily`, `bloodLily`, `lilyRemainingMs`
    - `ai.mch`: *(none currently exposed)*
  - `fact`: `{ "kind": "fact", "name": "<factName>", "op": "<op>", "valueKind": "Bool", "value": true }`
  - `variable`: `{ "kind": "variable", "name": "<varName>", "op": "<op>", "valueKind": "Bool", "value": true }`

Operators (`op`): `Equal`, `NotEqual`, `Less`, `LessOrEqual`, `Greater`, `GreaterOrEqual`.

### Action Kinds (`then` / `action.actions`)

- `command`: `{ "kind": "command", "name": "mit.party.troubadour" }`
- `setting`: `{ "kind": "setting", "mutationKey": "burst.off" | "burst.on" | "<acrMutation>" }`
- `hotkey`: `{ "kind": "hotkey", "hotkeyKey": "<acrHotkey>" }`
- `variable`: `{ "kind": "variable", "name": "<declaredVar>", "valueKind": "Bool", "value": true }`

### Common Patterns

1. **Edge-triggered boss cast reaction**:
```json
{
  "kind": "sequence",
  "children": [
    { "kind": "wait", "condition": { "kind": "entity", "bossOnly": true, "fact": "CastActionId", "op": "Equal", "value": 12345 } },
    { "kind": "action", "actions": [ { "kind": "command", "name": "util.anti_kb" } ] }
  ]
}
```

2. **Safe infinite reactive loop (must contain `wait` or `delay`)**:
```json
{
  "when": { "kind": "statusByDataId", "statusId": 1001, "targetScope": "anyParty" },
  "then": [ { "kind": "command", "name": "util.cleanse.wardens_paean" } ],
  "repeat": "cooldown",
  "cooldownMs": 45000
}
```

- `script`: `{ "kind": "script", "entry": "<hookName>" }` (condition) / `{ "kind": "script", "entry": "<hookName>" }` (action)

---

## Part 2: Controlled C# Timeline Scripts (Phase 4 Active)

`.job.json` can attach sandboxed C# scripts via top-level `"scripts": [ "scripts/MyHelper.cs" ]` (relative `.cs` paths inside the timeline directory; `..` traversal is rejected) and optionally invoke hooks via `{ "kind": "script", "entry": "<hookName>" }` in `rules[]` or `root`.

### Contract & Sandbox Rules

- Entry class: at least one `public sealed class` implementing `AEAssist4.CombatRoutine.Contracts.ITimelineScript` with a `public` parameterless constructor.
- Allowed references: minimal BCL whitelist (`System.Private.CoreLib`, `System.Runtime`, `System.Collections`, `System.Linq`, `System.Numerics`, `System.Memory`, `netstandard`) + `AEAssist4.CombatRoutine.Contracts` + `AEAssist4.JobPack.Contracts`.
- Forbidden at compile time (`TimelineScriptSecurityAnalyzer`): `unsafe`, pointers, `fixed`, pointer `stackalloc`, `DllImport`/`LibraryImport`/`UnmanagedCallersOnly`, `System.IO.*`, `System.Net.*`, `System.Reflection.*`, `System.Threading.*`, `System.Diagnostics.Process`, `System.Runtime.InteropServices.*`, `System.Environment`, `System.AppDomain`, `System.GC`.
- Runtime circuit breaker: 3 consecutive callback exceptions (or 1 constructor exception) OR 5 consecutive frames `> 1.0ms` trips the script extension while the declarative timeline and ACR keep running.
- L4 validation gate: zero exceptions, `< 0.2ms` average frame time across 200 synthetic frames, and clean collectible `AssemblyLoadContext` unload.

### `ITimelineScript` & `ITimelineScriptContext` Surface

```csharp
public interface ITimelineScript
{
    void OnFightStart(ITimelineScriptContext context);
    void OnPhaseEnter(string phaseId, ITimelineScriptContext context);
    void OnFrame(in CombatFrame frame, ITimelineScriptContext context);
    void OnFightEnd(ITimelineScriptContext context);
    bool EvaluateCondition(string name, in CombatFrame frame, ITimelineScriptContext context) => false;
    void ExecuteAction(string name, in CombatFrame frame, ITimelineScriptContext context) { }
}

public interface ITimelineScriptContext
{
    TimelinePhaseState PhaseState { get; }
    TimelineSchedule? Schedule { get; }
    long CombatElapsedMs { get; }
    bool TryGetVariable(string name, out TimelineValue value);
    bool TryGetFact(string name, out TimelineValue value);
    void SetVariable(string name, TimelineValue value);
    void ApplyMutation(string mutationKey);
    void InvokeCommand(string commandName);
    void InvokeHotkey(string hotkeyKey);
    void SetBurstHold(bool hold);
    void LogInfo(string message);
    void LogWarning(string message);
}
```

### Example 1: Party HP Variance Reactive Mitigation (`scripts/PartyVarianceMitigation.cs`)

```csharp
using System;
using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts;

public sealed class PartyVarianceMitigation : ITimelineScript
{
    private long _lastMitMs = long.MinValue;

    public void OnFightStart(ITimelineScriptContext context)
    {
        _lastMitMs = long.MinValue;
    }

    public void OnPhaseEnter(string phaseId, ITimelineScriptContext context) { }

    public void OnFrame(in CombatFrame frame, ITimelineScriptContext context)
    {
        // Zero-allocation scan over party HP ratios.
        var party = frame.Party.Span;
        if (party.Length < 2)
            return;

        double minRatio = 1.0;
        double maxRatio = 0.0;
        int injuredCount = 0;

        for (int i = 0; i < party.Length; i++)
        {
            ref readonly var member = ref party[i];
            if (member.IsDead == true || member.CurrentHp is not { } cur || member.MaxHp is not (> 0 and var max))
                continue;

            double ratio = (double)cur / max;
            if (ratio < minRatio) minRatio = ratio;
            if (ratio > maxRatio) maxRatio = ratio;
            if (ratio < 0.70) injuredCount++;
        }

        double spread = maxRatio - minRatio;
        long nowMs = context.CombatElapsedMs;
        if (injuredCount >= 2 && spread >= 0.25 && (_lastMitMs == long.MinValue || nowMs - _lastMitMs >= 90_000))
        {
            _lastMitMs = nowMs;
            context.InvokeCommand("mit.party.troubadour");
            context.LogInfo("Triggered party mitigation on uneven HP spread.");
        }
    }

    public void OnFightEnd(ITimelineScriptContext context) { }
}
```

### Example 2: Debuff-Targeted Condition & Action Hook (`scripts/DebuffUtilityHook.cs`)

Wired from `.job.json`:
```json
{
  "scripts": [ "scripts/DebuffUtilityHook.cs" ],
  "rules": [
    {
      "when": { "kind": "script", "entry": "HasCriticalDebuff" },
      "then": [ { "kind": "script", "entry": "TriggerCleanseAndHoldBurst" } ],
      "repeat": "cooldown",
      "cooldownMs": 45000
    }
  ]
}
```

```csharp
using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts;

public sealed class DebuffUtilityHook : ITimelineScript
{
    private const uint TargetDebuffStatusId = 1001;

    public void OnFightStart(ITimelineScriptContext context) { }
    public void OnPhaseEnter(string phaseId, ITimelineScriptContext context) { }
    public void OnFrame(in CombatFrame frame, ITimelineScriptContext context) { }
    public void OnFightEnd(ITimelineScriptContext context) { }

    public bool EvaluateCondition(string name, in CombatFrame frame, ITimelineScriptContext context)
    {
        if (name != "HasCriticalDebuff")
            return false;

        var statuses = frame.Statuses.Span;
        for (int i = 0; i < statuses.Length; i++)
        {
            ref readonly var st = ref statuses[i];
            if (st.StatusId == TargetDebuffStatusId && st.RemainingMs >= 1_500)
                return true;
        }
        return false;
    }

    public void ExecuteAction(string name, in CombatFrame frame, ITimelineScriptContext context)
    {
        if (name == "TriggerCleanseAndHoldBurst")
            context.InvokeCommand("util.cleanse.wardens_paean");
    }
}
```
