## ADDED Requirements

### Requirement: Authoring UI preferences persist globally
The CombatRoutine global configuration SHALL persist only host-level authoring UI preferences and SHALL NOT store private per-rotation QT or hotkey slot values.

#### Scenario: User changes authoring UI preference
- **WHEN** the user changes a host-level authoring UI preference such as expanded diagnostics visibility
- **THEN** the value is saved in `Configuration.CombatRoutine`

#### Scenario: Rotation stores private authoring state
- **WHEN** a rotation stores QT values or rotation-defined hotkey slot bindings
- **THEN** those values are saved under the rotation setting folder rather than the global CombatRoutine configuration
