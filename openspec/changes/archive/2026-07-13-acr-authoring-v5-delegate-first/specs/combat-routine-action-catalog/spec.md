# combat-routine-action-catalog Delta Specification

## MODIFIED Requirements

### Requirement: Rotations declare a bounded immutable action catalog
Each rotation SHALL declare every spell, item, potion, and virtual action it may emit as a Contracts-owned pure-value `ActionCatalog`. Each entry SHALL have a rotation-unique stable key (an `ActionCatalogKey`), canonical action identity, action kind, target compatibility, and whether replacement resolution is required. `ActionCatalogKey` SHALL be the sole currency used to reference an action across resolver intents, plan step actions, priority-request templates, action-state lookups, and execution history entries; bare `string` action identifiers SHALL NOT appear in rotation source except as the constructor argument to a `static readonly ActionCatalogKey` constant. Keys and action identities SHALL be unique, catalog size SHALL be bounded by the host profile, and invalid or over-capacity catalogs SHALL reject the complete package-directory candidate.

#### Scenario: Bard declares a replaceable action
- **WHEN** the Bard catalog declares a base action whose live game action may be replaced
- **THEN** the host accepts one stable catalog entry and samples both its canonical identity and current resolved identity without changing the stable key

#### Scenario: Catalog exceeds sampler capacity
- **WHEN** the deduplicated catalog requires more action-state entries than the host profile permits
- **THEN** candidate preparation fails and the current production publication remains unchanged

#### Scenario: Catalog key referenced as a constant
- **WHEN** a resolver builds an intent for the Bard Iron Jaws action
- **THEN** it references `BardActions.IronJawsKey` (a `static readonly ActionCatalogKey`) and no bare `"iron-jaws"` literal appears at the intent construction site
