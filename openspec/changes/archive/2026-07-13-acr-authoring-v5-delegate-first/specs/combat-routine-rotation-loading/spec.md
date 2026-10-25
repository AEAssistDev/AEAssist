# combat-routine-rotation-loading Delta Specification

## MODIFIED Requirements

### Requirement: Loader consumes frozen fluent rotations
The loader SHALL accept only the Contracts-owned fluent `Rotation` built via the v5 parameterless `Rotation.Create()` delegate-first builder, validate non-static callback targets against the candidate ALC, and register only callbacks present in its frozen view. Each declared resolver key, command name, and plan key SHALL have a bound handler at freeze time; the loader SHALL reject any candidate whose declaration lacks a handler. Session close SHALL revoke and drain callbacks, deliver optional Exit, remove callback cells, clear all delegate roots, run cleanup, and unload the candidate ALC.

#### Scenario: Resolver-only callback registration
- **WHEN** a candidate publishes only its required resolver
- **THEN** the registry contains no Plan, command, lifecycle or event callback for that rotation

#### Scenario: Fluent package unload
- **WHEN** a composed rotation is replaced or deleted
- **THEN** all fluent and frozen delegate roots are cleared and its collectible ALC can be reclaimed

## ADDED Requirements

### Requirement: Package ABI major version gates loading
The Contracts assembly SHALL declare `AbiMajor = 5, AbiMinor = 0`. The loader SHALL reject any candidate whose assembly-level `[CombatRoutinePackage]` attribute declares a different ABI major version, before constructing the entry, and SHALL record the outcome as `PackageResultReason.AbiMismatch` in load diagnostics. The host SHALL NOT attempt partial loading or compatibility shim of a v4 package.

#### Scenario: v4 package loaded against v5 host
- **WHEN** a package declares `abiMajor = 4` against a host built with `AbiMajor = 5`
- **THEN** the candidate is rejected with `AbiMismatch` and no assembly types are instantiated

### Requirement: Rotation freeze validates cross-references
`Rotation.Freeze()` SHALL reject the complete candidate when any declared reference does not resolve to an already-declared set: every `PlanBinding.Request.PlanKey` SHALL reference a declared plan; every `RotationHotkey.Binding.Name` SHALL reference a declared Plan binding, Command, or PriorityRequestTemplate; every timeline `NamedPlanRequestActionV1`/`NamedCommandInvocationActionV1` target SHALL reference a declared binding/command; every `SettingMutationActionV1.SettingKey` SHALL reference a declared `NamedSettingMutation`; every `TimelineVariableMutationActionV1` variable name SHALL reference a declared timeline variable. A failed cross-reference SHALL throw `InvalidOperationException`, mapped by the loader to `PackageResultReason.InvalidDefinition` with full directory rollback.

#### Scenario: Hotkey references an undeclared binding
- **WHEN** a rotation declares a hotkey whose `Binding.Name` is `"start.opener.3g100"` but no Plan binding with that name exists
- **THEN** freeze throws and the candidate rolls back, instead of the hotkey silently never dispatching at runtime

#### Scenario: Timeline references an undeclared mutation
- **WHEN** a timeline `SettingMutationActionV1` uses key `"burst.on"` that is not among the declared `NamedSettingMutation` entries
- **THEN** freeze throws and the candidate rolls back, instead of the timeline action silently no-op'ing
