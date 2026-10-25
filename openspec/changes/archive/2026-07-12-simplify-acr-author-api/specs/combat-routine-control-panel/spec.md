## ADDED Requirements

### Requirement: Settings snapshots use explicit runtime terminology
The control panel SHALL publish immutable typed `SettingsSnapshot` values and report found, unknown key, wrong kind or stale session without coercion. UI mutation SHALL become visible no earlier than the next Update boundary.

#### Scenario: Setting mutation
- **WHEN** a user changes a declared UI control during a callback frame
- **THEN** the current settings snapshot remains unchanged and the accepted value appears in a later snapshot
