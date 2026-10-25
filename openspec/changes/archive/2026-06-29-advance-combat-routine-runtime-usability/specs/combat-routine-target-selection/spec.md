## ADDED Requirements

### Requirement: Runtime target selection service is available
The system SHALL provide a CombatRoutine-level target selection service for ACRs and utility actions.

#### Scenario: Current target is valid
- **WHEN** an ACR asks for the preferred hostile target and the current target is valid
- **THEN** the target selection service returns the current target as an `ActionTarget`

#### Scenario: Current target is missing
- **WHEN** an ACR asks for the preferred hostile target and no current target exists
- **THEN** the target selection service attempts the configured minimal fallback strategy instead of returning an arbitrary object

### Requirement: Target selection remains MemApi-backed
The target selection service SHALL use MemApi interfaces for game object queries and SHALL NOT directly call Dalamud runtime APIs or FFXIVClientStructs.

#### Scenario: Service needs party data
- **WHEN** target selection needs party member information
- **THEN** it obtains that information through `IMemApiParty` or another MemApi interface

### Requirement: Target selection has minimal configuration
The system SHALL expose only minimal target selection toggles required for runtime verification in this phase.

#### Scenario: Auto target selection is disabled
- **WHEN** auto target selection is disabled
- **THEN** CombatRoutine does not replace the user's target automatically
