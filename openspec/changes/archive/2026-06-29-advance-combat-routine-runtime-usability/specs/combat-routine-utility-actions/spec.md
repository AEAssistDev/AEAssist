## ADDED Requirements

### Requirement: Utility actions use service APIs
The system SHALL provide public service APIs for queuing common utility actions without exposing scheduler internals.

#### Scenario: User queues Sprint
- **WHEN** the user clicks the Sprint test action
- **THEN** CombatRoutine queues a forced utility slot with action kind `Action` and target `Self`

#### Scenario: ACR queues potion
- **WHEN** an ACR requests a potion action
- **THEN** CombatRoutine queues an item action with action kind `Potion` and self target

### Requirement: Countdown actions can be preinserted
The system SHALL allow utility actions to be scheduled relative to countdown time.

#### Scenario: Countdown potion is configured
- **WHEN** a countdown reaches the configured potion timing
- **THEN** CombatRoutine inserts the potion slot through the same scheduler queue API used by runtime actions

### Requirement: Hotkey queue actions are supported minimally
The system SHALL provide a minimal hotkey/queue action path for manually triggered forced or high-priority slots.

#### Scenario: Hotkey requests a forced action
- **WHEN** a hotkey handler requests a forced action
- **THEN** CombatRoutine creates a sourced slot and enqueues it through `ICombatRoutineService`
