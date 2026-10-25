## MODIFIED Requirements

### Requirement: Forced work is represented by bounded priority requests
Contracts SHALL define pure-value priority-request declarations: `PriorityRequestTemplate`, with `PriorityRequestDeclaration` as the declaration-named alias. A declaration SHALL carry `ActionCatalogKey`, `ActionLane`, `PriorityClass`, a numeric priority, an explicit `ActionTarget`, `WeaveTiming`, a finite TTL, an optional replacement key, a closed interruption policy, and `ConfirmPolicy`. Host-issued `RequestId`, owner session, creation time, and expiry are attached by the host when it accepts a request, and are observable only through the submit result and the bounded `PriorityRequestHistory`. Requests SHALL enter the host scheduler and SHALL NOT expose or mutate its queue, weave count, attempts, slots, or game action API.

#### Scenario: Bard hotkey requests an emergency action
- **WHEN** an eligible Bard hotkey dispatches a valid high-priority request
- **THEN** the scheduler returns a structured accepted result and evaluates the request through the normal execution window and submission gate

#### Scenario: Request carries an unknown action key
- **WHEN** a request references no entry in the current frozen action catalog
- **THEN** it is rejected with a stable reason and no scheduler state changes
