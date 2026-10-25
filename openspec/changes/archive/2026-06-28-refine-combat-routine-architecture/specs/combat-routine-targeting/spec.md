## ADDED Requirements

### Requirement: TargetType is the single target selector enum
The system SHALL use a single `TargetType` model for slot actions and MemApi action execution.

#### Scenario: Slot action targets self
- **WHEN** a slot action is created for a self-targeted action
- **THEN** the action uses `TargetType.Self` and no duplicate target enum is required

### Requirement: MemApi resolves targets for action execution
The `IMemApiAction` implementation SHALL resolve `TargetType` to the correct game object before calling game action APIs.

#### Scenario: Current target action executes
- **WHEN** `TryUseAction` is called with `TargetType.CurrentTarget`
- **THEN** MemApi attempts to execute the action on the player's current target

### Requirement: TargetType supports future expansion
The target model SHALL allow later expansion for target target, party slots, entity IDs, dynamic targets, and location targets without introducing duplicate enums.

#### Scenario: Location target support is added later
- **WHEN** location-based actions are implemented
- **THEN** they extend the unified target model instead of adding a second action target enum

### Requirement: Demo ACR uses the unified target model
The Demo Bard ACR SHALL use the same `TargetType` model as Core slot actions.

#### Scenario: Demo Bard builds Heavy Shot slot
- **WHEN** the Demo Bard resolver builds a Heavy Shot action
- **THEN** it uses `TargetType.CurrentTarget`
