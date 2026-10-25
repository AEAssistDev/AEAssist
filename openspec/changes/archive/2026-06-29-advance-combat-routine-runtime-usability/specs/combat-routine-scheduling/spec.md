## MODIFIED Requirements

### Requirement: Combat state drives scheduling
The routine service SHALL derive scheduler context from MemApi combat state, GCD state, animation lock, target state, death state, stop state, pause state, countdown state, and utility-action availability as those capabilities become available.

#### Scenario: Player is dead
- **WHEN** the combat context reports that the player is dead
- **THEN** the runtime clears active execution state and skips normal scheduling

#### Scenario: Routine is paused
- **WHEN** the combat context reports that the routine is paused
- **THEN** battle lifecycle events continue and scheduler execution is skipped

#### Scenario: Countdown inserts utility slot
- **WHEN** countdown state reaches a configured utility action timing
- **THEN** the routine service inserts the utility slot before normal resolver selection

## ADDED Requirements

### Requirement: Scheduler records action diagnostics
The scheduler SHALL record action-kind, target, failure, and retry diagnostics for UI and runtime verification.

#### Scenario: Target resolution fails
- **WHEN** an action cannot resolve its target
- **THEN** the scheduler records a failure reason that identifies target resolution as the blocker

### Requirement: Utility action queues preserve source information
Utility actions inserted by UI, countdown, or hotkey paths SHALL preserve their source in scheduler snapshots.

#### Scenario: Hotkey inserts action
- **WHEN** a hotkey inserts a forced action
- **THEN** the snapshot current slot source identifies the action as a hotkey-sourced slot
