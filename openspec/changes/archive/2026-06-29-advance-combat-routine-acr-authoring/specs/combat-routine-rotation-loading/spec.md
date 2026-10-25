## ADDED Requirements

### Requirement: Rotation loading binds authoring services
The RotationManager SHALL bind rotation-scoped authoring services when configuring a loaded rotation entry.

#### Scenario: DLL exports rotation entry
- **WHEN** `RotationManager` instantiates an `IRotationEntry`
- **THEN** it creates a `RotationContext` that includes the routine service, setting folder, and authoring services scoped to that loaded entry

#### Scenario: Rotation unloads
- **WHEN** a loaded rotation entry is unloaded
- **THEN** RotationManager disposes the entry and clears rotation-scoped authoring registrations before unloading the assembly load context
