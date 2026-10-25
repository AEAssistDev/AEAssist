# combat-routine-priority-requests Delta Specification

## ADDED Requirements

### Requirement: Forced work is represented by bounded priority requests
Contracts SHALL define a pure-value `PriorityRequest` containing host-issued request identity, stable rotation/session ownership, lane, source, catalog action key, explicit `ActionTarget`, priority, creation time, finite TTL, optional replacement key, and closed interruption policy. Requests SHALL enter the host scheduler and SHALL NOT expose or mutate its queue, weave count, attempts, slots, or game action API.

#### Scenario: Bard hotkey requests an emergency action
- **WHEN** an eligible Bard hotkey dispatches a valid high-priority request
- **THEN** the scheduler returns a structured accepted result and evaluates the request through the normal execution window and submission gate

#### Scenario: Request carries an unknown action key
- **WHEN** a request references no entry in the current frozen action catalog
- **THEN** it is rejected with a stable reason and no scheduler state changes

### Requirement: Request arbitration is deterministic and does not bypass safety
The scheduler SHALL arbitrate eligible requests by lane, priority descending, creation sequence ascending, and request identity ascending. A winning request SHALL still undergo current session/epoch checks, target resolution and freezing, execution-window checks, and final live validation through the one action submission path. Forced SHALL mean scheduler precedence only; it SHALL NOT bypass unlock, cooldown, range, target, window, reservation, pause, stop, or per-update submission limits.

#### Scenario: Forced request has an invalid target
- **WHEN** the highest-priority forced request resolves to a missing entity
- **THEN** no game request occurs and the request receives a stable validation result

#### Scenario: Two requests have equal priority
- **WHEN** two eligible requests in one lane have equal priority
- **THEN** the earlier creation sequence wins independent of collection iteration order

### Requirement: Replacement cancellation and expiry are session safe
A non-empty replacement key SHALL atomically replace only a pending request with the same owner session and key. Cancellation SHALL require request identity and owner session. TTL expiry, cancellation, replacement, session close, epoch change, stop, or incompatible publication SHALL terminally remove eligibility exactly once and record a structured result; no request SHALL migrate to a replacement session or be replayed after resume.

#### Scenario: Repeated song request replaces itself
- **WHEN** the same Bard session submits a new pending request with the same replacement key
- **THEN** the old request becomes `Replaced` and only the new request remains eligible

#### Scenario: Rotation reloads with pending requests
- **WHEN** publication replacement closes the old session
- **THEN** all its pending requests become terminal and none execute under the new session

### Requirement: Priority request outcomes are immutable host values
Submission SHALL return `Accepted`, `Rejected`, or `Unavailable` with a host-issued request identity and stable closed reason. Subsequent bounded history SHALL expose pending, selected, expired, cancelled, replaced, validation-blocked, submitted, and terminal-attempt outcomes as immutable values, and SHALL NOT retain delegates, exceptions, targets other than frozen values, or mutable scheduler objects.

#### Scenario: Accepted request expires before a window opens
- **WHEN** its TTL elapses while the required execution window remains closed
- **THEN** history records `Expired`, no attempt is created, and the action is never submitted later
