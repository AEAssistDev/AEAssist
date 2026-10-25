# combat-routine-job-gauges Delta Specification

## ADDED Requirements

### Requirement: Job gauges are versioned closed pure-value payloads
`CombatFrame` SHALL expose job gauge data as a closed versioned Contracts union containing only immutable scalars and bounded value collections. A payload SHALL identify its job and schema version; a job/payload mismatch, unknown version, torn read, or unavailable source SHALL produce `Unavailable` with no fabricated payload. Contracts SHALL NOT expose pointers, Dalamud objects, Core types, services, or mutable gauge wrappers.

#### Scenario: Current job is Bard
- **WHEN** the gauge source returns a coherent supported Bard sample
- **THEN** the frame publishes an available Bard payload with the supported schema version

#### Scenario: Gauge read tears
- **WHEN** the gauge generation changes across a read and bounded retries are exhausted
- **THEN** the gauge partition is unavailable and no mixed-generation Bard payload is published

### Requirement: Bard gauge exposes all rotation decision facts
The Bard gauge payload SHALL expose the active song as a closed value, song remaining time in milliseconds, repertoire count, Soul Voice in its game-defined integer range, and each coda as an explicit closed value. It SHALL distinguish no active song from unavailable gauge data, validate finite/ranged values, and preserve the sampled game facts without deriving policy decisions such as desired song or burst readiness.

#### Scenario: No song is active
- **WHEN** the gauge is readable and Bard has no active song
- **THEN** availability is `Available`, active song is `None`, and song time and repertoire reflect valid no-song values

#### Scenario: Three coda are present
- **WHEN** the gauge reports three valid coda identities
- **THEN** the payload preserves their identities in defined slots without converting them into a package-specific global flag

#### Scenario: Soul Voice is out of range
- **WHEN** a source sample contains an invalid Soul Voice value
- **THEN** the Bard gauge payload is rejected as unavailable rather than clamped

### Requirement: Gauge lifetime is frame and session isolated
Gauge payloads and their collections SHALL obey the `CombatFrame` callback lifetime and SHALL NOT be retained by the package. Reload, job change, territory change, or runtime-session change SHALL prevent any prior gauge-derived entity or state from being reused as current truth; package-owned long-lived state MAY retain only copied scalar decisions and stable configuration keys.

#### Scenario: Job changes after a Bard frame
- **WHEN** the next update is sampled for a non-Bard player
- **THEN** callbacks receive the new job-appropriate gauge state and cannot query or mutate the prior Bard payload
