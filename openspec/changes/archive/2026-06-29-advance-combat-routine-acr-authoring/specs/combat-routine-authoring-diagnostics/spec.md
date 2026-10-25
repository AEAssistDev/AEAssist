## ADDED Requirements

### Requirement: Authoring diagnostics snapshot is available
The system SHALL provide an authoring diagnostics snapshot for the selected rotation.

#### Scenario: UI draws selected rotation diagnostics
- **WHEN** a rotation is selected
- **THEN** the CombatRoutine UI can show registered resolvers, sequences, QT toggles, hotkey slots, lifecycle counters, load diagnostics, and recent action results

### Requirement: Lifecycle events are observable
The system SHALL record lightweight lifecycle diagnostics for rotation enter, exit, reset, battle update, before action, after action, and cast success callbacks.

#### Scenario: Action lifecycle runs
- **WHEN** a slot action executes and lifecycle callbacks are invoked
- **THEN** diagnostics update counters and last event details without changing scheduler behavior

### Requirement: Diagnostics failures do not break scheduling
The system SHALL isolate diagnostics collection from scheduler execution.

#### Scenario: Diagnostics rendering fails
- **WHEN** authoring diagnostics cannot render or format a record
- **THEN** CombatRoutine logs the diagnostics failure and keeps runtime scheduling stable
