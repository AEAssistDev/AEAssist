## ADDED Requirements

### Requirement: Hotkey configuration maps to utility actions
The system SHALL support a minimal persisted mapping from hotkey definitions to CombatRoutine utility action requests.

#### Scenario: Hotkey triggers a configured action
- **WHEN** a configured hotkey is pressed and CombatRoutine can accept utility actions
- **THEN** the runtime enqueues the configured action through `ICombatRoutineService.EnqueueHotkeyAction`

#### Scenario: Hotkey action is disabled
- **WHEN** a configured hotkey mapping is disabled
- **THEN** pressing the hotkey does not enqueue an action

### Requirement: Hotkey payload uses public action target model
Hotkey configuration SHALL represent action kind, action id, display name, forced mode, source name, and target using the public CombatRoutine/MemApi action target model.

#### Scenario: Hotkey targets current target
- **WHEN** a hotkey mapping specifies `TargetType.CurrentTarget`
- **THEN** the enqueued utility action preserves that target type for scheduler execution and diagnostics

### Requirement: Hotkey execution remains host-boundary safe
Hotkey input detection SHALL be implemented through Core framework or MemApi services and SHALL NOT directly couple CombatRoutine business code to Dalamud runtime objects.

#### Scenario: Runtime checks key state
- **WHEN** CombatRoutine evaluates whether a hotkey was pressed
- **THEN** it obtains key state through an injected abstraction rather than direct Dalamud or FFXIVClientStructs calls
