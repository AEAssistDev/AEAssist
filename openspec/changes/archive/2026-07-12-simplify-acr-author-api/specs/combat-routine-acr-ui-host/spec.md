## ADDED Requirements

### Requirement: Standard UI renders rotation controls
Standard SHALL render the closed `RotationUi` schema made of `UiControl`, settings and hotkeys. The host SHALL deep-copy values and SHALL NOT retain package predicates, renderers or delegates in UI declarations.

#### Scenario: Fluent UI publication
- **WHEN** a candidate chains a valid `RotationUi`
- **THEN** the host renders its controls and settings using the shared Standard components
