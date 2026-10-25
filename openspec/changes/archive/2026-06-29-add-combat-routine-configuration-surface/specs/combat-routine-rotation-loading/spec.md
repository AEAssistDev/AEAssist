## MODIFIED Requirements

### Requirement: Rotation entries configure the routine service
The RotationManager SHALL instantiate exported `IRotationEntry` implementations and configure them with a rotation context containing the routine service and host-provided rotation resources.

#### Scenario: DLL exports a rotation entry
- **WHEN** a loaded assembly contains an exported concrete `IRotationEntry`
- **THEN** the entry is instantiated and can register slot resolvers through the routine service from its rotation context

#### Scenario: Rotation entry needs settings
- **WHEN** a rotation entry is configured
- **THEN** the context includes a stable writable setting folder for that rotation

### Requirement: Current rotation can be selected
The runtime SHALL track the current rotation, persist the selected rotation key, and support switching between loaded rotations from service APIs and the CombatRoutine UI.

#### Scenario: Switching rotation
- **WHEN** the user selects a loaded rotation
- **THEN** the previous rotation exits, its active state is cleared, the selected rotation enters, and the selected rotation key is saved

#### Scenario: Current rotation is displayed
- **WHEN** a rotation is selected
- **THEN** the CombatRoutine UI displays the selected rotation's folder, display name, type, and level range

### Requirement: Reload cleans active rotation state
Reloading SHALL safely handle entries that are currently active and attempt to restore the persisted current rotation when available.

#### Scenario: Active rotation folder is reloaded
- **WHEN** a folder containing the current rotation is reloaded
- **THEN** the current rotation exits before unloading and the manager attempts to select a valid replacement after reload

#### Scenario: Persisted rotation is available after reload all
- **WHEN** reload all completes and the persisted rotation key is loaded
- **THEN** the manager selects that rotation without requiring the user to select it again
