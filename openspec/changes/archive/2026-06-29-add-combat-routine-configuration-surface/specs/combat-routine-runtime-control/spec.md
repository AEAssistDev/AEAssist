## MODIFIED Requirements

### Requirement: CombatRoutine UI exposes runtime control
The system SHALL expose runtime controls for enabling, pausing, stopping, clearing, reloading ACRs, selecting the current rotation, and editing persisted lightweight CombatRoutine settings.

#### Scenario: User selects a loaded rotation
- **WHEN** multiple rotations are loaded and the user selects one in the CombatRoutine UI
- **THEN** the selected rotation becomes the current rotation, the previous rotation exits before the new one enters, and the selected rotation key is saved

#### Scenario: User reloads all ACRs
- **WHEN** the user clicks reload all ACRs in the CombatRoutine UI
- **THEN** the UI displays loaded, skipped, or failed records and shows `Demo Bard` when the demo DLL is available

#### Scenario: User changes a persisted runtime toggle
- **WHEN** the user changes enabled state or auto-target state in the CombatRoutine UI
- **THEN** the value is saved and restored on the next startup

## ADDED Requirements

### Requirement: Runtime control restores persisted state
The CombatRoutine runtime SHALL apply persisted host-level settings during initialization before user interaction.

#### Scenario: Saved current rotation exists
- **WHEN** ACR reload completes and the saved rotation key is present in loaded rotations
- **THEN** the runtime selects that rotation automatically

#### Scenario: Saved current rotation is missing
- **WHEN** ACR reload completes and the saved rotation key is not present
- **THEN** the runtime remains stable, records a diagnostic, and does not select an arbitrary missing rotation
