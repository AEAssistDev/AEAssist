## ADDED Requirements

### Requirement: CombatRoutine UI exposes authoring surface
The CombatRoutine UI SHALL expose selected-rotation authoring controls and diagnostics in addition to runtime controls.

#### Scenario: Selected rotation defines QT toggles
- **WHEN** the selected rotation has registered QT toggles
- **THEN** the CombatRoutine UI renders editable toggle controls in the selected rotation section

#### Scenario: Selected rotation defines hotkey slots
- **WHEN** the selected rotation has registered hotkey slots
- **THEN** the CombatRoutine UI renders their enabled state, binding, source name, and recent activation status

#### Scenario: Selected rotation has diagnostics
- **WHEN** diagnostics are available for the selected rotation
- **THEN** the CombatRoutine UI renders a developer diagnostics section without requiring an external overlay
