## ADDED Requirements

### Requirement: CombatRoutine UI exposes runtime control
The system SHALL expose runtime controls for enabling, pausing, stopping, clearing, reloading ACRs, and selecting the current rotation.

#### Scenario: User selects a loaded rotation
- **WHEN** multiple rotations are loaded and the user selects one in the CombatRoutine UI
- **THEN** the selected rotation becomes the current rotation and the previous rotation exits before the new one enters

#### Scenario: User reloads all ACRs
- **WHEN** the user clicks reload all ACRs in the CombatRoutine UI
- **THEN** the UI displays loaded, skipped, or failed records and shows `Demo Bard` when the demo DLL is available

### Requirement: Runtime snapshot is observable
The system SHALL expose enough snapshot data to explain the current scheduler and rotation state.

#### Scenario: Scheduler is executing a sequence
- **WHEN** a sequence slot is active
- **THEN** the UI can show current state, current rotation, current sequence, current slot source, current action, queue counts, and last failure reason

### Requirement: Runtime stop and pause are explicit
The system SHALL distinguish disabled, paused, and stopped states in the routine service and UI.

#### Scenario: Routine is paused
- **WHEN** the user pauses CombatRoutine
- **THEN** battle update events continue but normal scheduler execution is skipped

#### Scenario: Routine is stopped
- **WHEN** the user stops CombatRoutine
- **THEN** active scheduler state is cleared and no new resolver slot is built until stop is disabled
