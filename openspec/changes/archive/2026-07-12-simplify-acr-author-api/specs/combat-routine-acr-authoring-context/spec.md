## ADDED Requirements

### Requirement: Runtime settings accompany opted-in UI
A rotation SHALL opt into runtime controls by chaining a `RotationUi` pure-value declaration. The host SHALL combine its controls, settings and host preferences into one immutable session-bound `SettingsSnapshot` supplied through callback contexts on the next Update boundary.

#### Scenario: Rotation omits UI
- **WHEN** a rotation does not chain a UI declaration
- **THEN** its callbacks remain usable with no author control publication or mutable registry pull
