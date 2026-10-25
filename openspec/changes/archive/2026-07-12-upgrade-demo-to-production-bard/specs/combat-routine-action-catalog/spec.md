# combat-routine-action-catalog Delta Specification

## ADDED Requirements

### Requirement: Rotations declare a bounded immutable action catalog
Each rotation SHALL declare every spell, item, potion, and virtual action it may emit as a Contracts-owned pure-value `ActionCatalog`. Each entry SHALL have a rotation-unique stable key, canonical action identity, action kind, target compatibility, and whether replacement resolution is required. Keys and action identities SHALL be unique, catalog size SHALL be bounded by the host profile, and invalid or over-capacity catalogs SHALL reject the complete package-directory candidate.

#### Scenario: Bard declares a replaceable action
- **WHEN** the Bard catalog declares a base action whose live game action may be replaced
- **THEN** the host accepts one stable catalog entry and samples both its canonical identity and current resolved identity without changing the stable key

#### Scenario: Catalog exceeds sampler capacity
- **WHEN** the deduplicated catalog requires more action-state entries than the host profile permits
- **THEN** candidate preparation fails and the current production publication remains unchanged

### Requirement: Catalog publication and live sampler configuration are atomic
Candidate preparation SHALL validate and privately compile all rotation catalogs before publication. A successful package snapshot swap SHALL atomically replace the selected rotation's sampler configuration with exactly its frozen catalog; failure SHALL publish neither callbacks nor catalog changes. Readers SHALL observe either the complete old catalog and sampler generation or the complete new catalog and sampler generation.

#### Scenario: Reload changes the Bard catalog
- **WHEN** a replacement session adds and removes actions and commits successfully
- **THEN** the next frame is sampled from the complete replacement catalog and contains no state requested only by the old publication

#### Scenario: Catalog compilation fails
- **WHEN** one rotation in a package has an invalid action entry
- **THEN** the whole directory candidate rolls back and the live sampler continues using the old configuration

### Requirement: Action state reports real availability and replacement facts
For each frozen catalog entry, `CombatFrame` SHALL report source availability and, when available, canonical and resolved action identity, unlock state, current usability, cooldown duration and remaining time in milliseconds, maximum and current charges, next-charge remaining time, cast time, recast group, range, and target compatibility where the game exposes those facts. Missing or unreadable facts SHALL be nullable or `Unavailable`; the host SHALL NOT substitute zero, `true`, or an empty collection. Recent-use queries SHALL derive from bounded submitted and confirmed history and SHALL identify which evidence was used.

#### Scenario: Action-state source is unavailable
- **WHEN** the production sampler cannot read cooldown state for a declared Bard action
- **THEN** that action state reports unavailable and the resolver cannot mistake it for ready

#### Scenario: Replaced action is ready
- **WHEN** the game currently replaces a declared base action with an unlocked upgraded action
- **THEN** the frame preserves the catalog key, reports the resolved action identity, and final execution validates that resolved identity

#### Scenario: Confirmation is delayed
- **WHEN** a request was submitted recently but no compatible confirmation has arrived
- **THEN** submitted-history reports the request while confirmed-history does not report a confirmed use
