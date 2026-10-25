## MODIFIED Requirements

### Requirement: TargetType supports future expansion
The target model SHALL support target target, party slots, entity IDs, dynamic targets, and location targets without introducing duplicate enums.

#### Scenario: Location target support is added later
- **WHEN** location-based actions are implemented
- **THEN** they extend the unified target model instead of adding a second action target enum

#### Scenario: Target target is used
- **WHEN** an action uses `TargetType.TargetTarget`
- **THEN** MemApi resolves the current target's target or reports target resolution failure

#### Scenario: Party member target is used
- **WHEN** an action uses `TargetType.PartyMember` with a party index
- **THEN** MemApi resolves the matching party member or reports target resolution failure

#### Scenario: Dynamic target is used
- **WHEN** an action provides a dynamic target resolver
- **THEN** the resolver is evaluated at execution time and the returned `ActionTarget` is used

#### Scenario: Location target cannot be executed
- **WHEN** a location target cannot be executed by the available MemApi implementation
- **THEN** the action fails with an explicit unsupported location target reason instead of falling back to another target

## ADDED Requirements

### Requirement: Action kinds are executable through one action model
The system SHALL express spell, item, potion, and virtual actions through `SlotAction` without reintroducing spell-only naming at call sites.

#### Scenario: Potion action executes
- **WHEN** a potion `SlotAction` is executed
- **THEN** MemApi uses item execution semantics and does not run spell-only unlock or level checks
