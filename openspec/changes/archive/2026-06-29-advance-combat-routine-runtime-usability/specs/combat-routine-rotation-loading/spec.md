## MODIFIED Requirements

### Requirement: Current rotation can be selected
The runtime SHALL track the current rotation and support switching between loaded rotations from service APIs and the CombatRoutine UI.

#### Scenario: Switching rotation
- **WHEN** the user selects a loaded rotation
- **THEN** the previous rotation exits, its active state is cleared, and the selected rotation enters

#### Scenario: Current rotation is displayed
- **WHEN** a rotation is selected
- **THEN** the CombatRoutine UI displays the selected rotation's folder, display name, type, and level range

### Requirement: Load diagnostics are retained
The RotationManager SHALL record loaded, skipped, and failed folder results for UI and logs, and the UI SHALL display enough diagnostics to validate reload behavior.

#### Scenario: ACR load fails
- **WHEN** an ACR DLL throws during load or entry creation
- **THEN** the manager records a failed load record with a useful message and continues processing other folders

#### Scenario: Demo ACR loads
- **WHEN** `AEAssist.ACR.Demo/AEAssist.ACR.Demo.dll` exists and reload all is triggered
- **THEN** the UI shows a loaded record and displays `Demo Bard` as an available rotation
