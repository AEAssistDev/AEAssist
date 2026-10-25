## Why

The current CombatRoutine prototype proves the loading and scheduling direction, but its names, file layout, and abstractions are still too noisy for long-term review and extension. We should stabilize the architecture now before adding more legacy CombatRoutine features on top of a flat and inconsistent foundation.

## What Changes

- **BREAKING**: Rename redundant CombatRoutine-local types to concise names, for example `CombatSlot` to `Slot`, `CombatSlotAction` to `SlotAction`, and `ICombatSlotResolver` to `ISlotResolver`.
- **BREAKING**: Remove the `ICombatActionExecutor` layer and let the scheduler execute game actions through `IMemApiAction`; simulators will override `IMemApiAction` instead of a second executor abstraction.
- **BREAKING**: Replace duplicate target enums with a single `TargetType` model used by slots, MemApi action execution, and external ACRs.
- Reorganize `src/AEAssist4/CombatRoutine` into reviewable subdirectories: `Slot`, `Scheduling`, `Execution`, `Rotation`, and `Targeting`.
- Extend the scheduling model toward legacy CombatRoutine capabilities: forced queue, high-priority GCD/oGCD queues, resolver priority, retry/expiry policy, wait actions, sequence support, and lifecycle events.
- Extend Rotation/ACR management beyond raw DLL loading: rotation metadata, current rotation selection, reload behavior, unload cleanup, and clearer load diagnostics.
- Update `AEAssist.ACR.Demo` to follow the new public API and directory conventions, keeping it as a working Bard ACR sample.

## Capabilities

### New Capabilities
- `combat-routine-scheduling`: Defines the slot, queue, resolver, sequence, event, retry, and execution behavior of the CombatRoutine runtime.
- `combat-routine-rotation-loading`: Defines external ACR discovery, loading, unloading, metadata, current rotation selection, and reload behavior.
- `combat-routine-targeting`: Defines the unified `TargetType` model and how slot actions resolve targets through MemApi.

### Modified Capabilities

None.

## Impact

- Affected Core module code under `src/AEAssist4/CombatRoutine`.
- Affected MemApi action contract under `src/AEAssist4/Framework/MemApiInterface/IMemApiAction.cs` and implementation under `src/AEAssist4/Framework/MemApi/MemApiAction.cs`.
- Affected Demo ACR project under `src/AEAssist.ACR.Demo`.
- External ACR API will change while the system is still pre-release; no compatibility shims are planned.
- Build verification remains `dotnet build src/AEAssist4/AEAssist4.csproj` and `dotnet build src/AEAssist.ACR.Demo/AEAssist.ACR.Demo.csproj`.
