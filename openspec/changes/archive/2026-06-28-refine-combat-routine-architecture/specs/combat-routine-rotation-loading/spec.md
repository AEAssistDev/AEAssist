## ADDED Requirements

### Requirement: ACR folders follow folder-name equals DLL-name rule
The RotationManager SHALL load only ACR folders where the child DLL name matches the folder name.

#### Scenario: Folder and DLL names match
- **WHEN** the ACR root contains `AEAssist.ACR.Demo/AEAssist.ACR.Demo.dll`
- **THEN** the RotationManager attempts to load that DLL

#### Scenario: Folder and DLL names differ
- **WHEN** the ACR root contains `Foo/Bar.dll` but no `Foo/Foo.dll`
- **THEN** the RotationManager skips the folder and records the skip reason

### Requirement: ACR loading is isolated per folder
The RotationManager SHALL load each valid ACR folder into its own collectible assembly load context.

#### Scenario: Reloading one folder
- **WHEN** a specific ACR folder is reloaded
- **THEN** only that folder's previous entries are disposed and its load context is unloaded before loading the folder again

### Requirement: Rotation entries configure the routine service
The RotationManager SHALL instantiate exported `IRotationEntry` implementations and call their configure method with the routine service.

#### Scenario: DLL exports a rotation entry
- **WHEN** a loaded assembly contains an exported concrete `IRotationEntry`
- **THEN** the entry is instantiated and can register slot resolvers through the routine service

### Requirement: Rotation metadata is available
Rotation entries SHALL expose metadata for name, author, version, supported jobs, level range, and ACR type once rotation selection is implemented.

#### Scenario: UI displays loaded rotations
- **WHEN** rotations are loaded
- **THEN** the UI can display rotation metadata without inspecting implementation types

### Requirement: Current rotation can be selected
The runtime SHALL track the current rotation and support switching between loaded rotations.

#### Scenario: Switching rotation
- **WHEN** the user selects a loaded rotation
- **THEN** the previous rotation exits, its active state is cleared, and the selected rotation enters

### Requirement: Reload cleans active rotation state
Reloading SHALL safely handle entries that are currently active.

#### Scenario: Active rotation folder is reloaded
- **WHEN** a folder containing the current rotation is reloaded
- **THEN** the current rotation exits before unloading and the manager attempts to select a valid replacement after reload

### Requirement: Load diagnostics are retained
The RotationManager SHALL record loaded, skipped, and failed folder results for UI and logs.

#### Scenario: ACR load fails
- **WHEN** an ACR DLL throws during load or entry creation
- **THEN** the manager records a failed load record with a useful message and continues processing other folders
