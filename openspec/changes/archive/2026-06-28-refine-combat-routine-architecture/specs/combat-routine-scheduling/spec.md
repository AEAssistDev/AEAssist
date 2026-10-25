## ADDED Requirements

### Requirement: Slot APIs use concise CombatRoutine-local names
The system SHALL expose CombatRoutine slot concepts with concise names within the `AEAssist4.CombatRoutine` namespace.

#### Scenario: Slot type names are concise
- **WHEN** a developer writes a resolver in an external ACR
- **THEN** the public API uses names such as `Slot`, `SlotAction`, `SlotMode`, and `ISlotResolver` instead of redundant `Combat*` prefixes

### Requirement: Scheduler owns queue state
The system SHALL keep forced queue, high-priority queues, current slot, and resolver selection state inside a scheduler component.

#### Scenario: External ACR inserts a forced slot
- **WHEN** an external ACR calls the routine service to enqueue a forced slot
- **THEN** the slot is stored through service APIs and external code does not directly mutate scheduler queues

### Requirement: Forced queue takes precedence
The scheduler SHALL process forced slots before high-priority queues and normal resolvers.

#### Scenario: Forced slot exists during normal resolver selection
- **WHEN** a forced slot is queued and normal resolvers are available
- **THEN** the forced slot is promoted before any normal resolver is evaluated

### Requirement: High-priority queues are separated by GCD window
The scheduler SHALL maintain separate high-priority queues for GCD and oGCD slots.

#### Scenario: GCD window is available
- **WHEN** the scheduler context reports that GCD actions can be queued
- **THEN** the scheduler checks the high-priority GCD queue before normal GCD resolvers

### Requirement: Resolver priority is explicit
The scheduler SHALL order normal resolvers by explicit priority and then by registration order.

#### Scenario: Multiple resolvers match
- **WHEN** two resolvers both pass their checks
- **THEN** the resolver with higher priority is selected first, and equal priorities preserve registration order

### Requirement: Slot retry and expiry are tracked
Slots SHALL support retry windows, expiry time, and last failure reason.

#### Scenario: Retryable action fails temporarily
- **WHEN** a retryable slot action cannot execute before its retry window expires
- **THEN** the scheduler retries it until the retry window ends and records a failure reason if it is dropped

### Requirement: SlotAction supports wait and virtual actions
The slot action model SHALL represent game actions, wait actions, and virtual actions without requiring an action ID for every step.

#### Scenario: A virtual action appears in a slot
- **WHEN** a slot contains a virtual action with no game action ID
- **THEN** the scheduler can complete it without calling `IMemApiAction.TryUseAction`

### Requirement: SlotSequence supports fixed action chains
The scheduler SHALL support fixed slot sequences with start and stop checks.

#### Scenario: Sequence start condition passes
- **WHEN** a registered sequence start check passes and no higher-priority slot is active
- **THEN** the scheduler builds the next sequence slot and executes it before normal resolvers

### Requirement: Rotation lifecycle events are available
The runtime SHALL provide hooks for rotation enter, exit, reset, battle update, before action, after action, and cast success events.

#### Scenario: Action succeeds
- **WHEN** a slot action succeeds through `IMemApiAction`
- **THEN** the runtime invokes the appropriate after-action event for the active rotation

### Requirement: Combat state drives scheduling
The routine service SHALL derive scheduler context from MemApi combat state, GCD state, animation lock, target state, death state, and stop state as those capabilities become available.

#### Scenario: Player is dead
- **WHEN** the combat context reports that the player is dead
- **THEN** the runtime clears active execution state and skips normal scheduling
