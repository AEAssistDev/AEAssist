## MODIFIED Requirements

### Requirement: Rotations declare a bounded immutable action catalog
Each rotation SHALL declare every spell, item, potion, and virtual action it may emit as a Contracts-owned pure-value `ActionCatalog`. Each entry SHALL have a rotation-unique stable key (an `ActionCatalogKey`), canonical action identity, action kind, target compatibility, and whether replacement resolution is required. **`CanonicalId == 0` SHALL be permitted only for `ActionKind.Potion`**, where it means "the item id is resolved by the host from the user's configuration"; every other kind SHALL still require a non-zero canonical identity, because those ids are known to the author and do not vary with user preference. `ActionCatalogKey` SHALL be the sole currency used to reference an action across resolver intents, plan step actions, priority-request templates, action-state lookups, and execution history entries; bare `string` action identifiers SHALL NOT appear in rotation source except as the constructor argument to a `static readonly ActionCatalogKey` constant. Keys SHALL be unique, catalog size SHALL be bounded by the host profile, and invalid or over-capacity catalogs SHALL reject the complete package-directory candidate. The same-canonical-identity grouping used to detect one physical action declared twice SHALL skip entries whose canonical identity is zero.

#### Scenario: Bard declares a replaceable action
- **WHEN** the Bard catalog declares a base action whose live game action may be replaced
- **THEN** the host accepts one stable catalog entry and samples both its canonical identity and current resolved identity without changing the stable key

#### Scenario: Catalog exceeds sampler capacity
- **WHEN** the deduplicated catalog requires more action-state entries than the host profile permits
- **THEN** candidate preparation fails and the current production publication remains unchanged

#### Scenario: Catalog key referenced as a constant
- **WHEN** a resolver builds an intent for the Bard Iron Jaws action
- **THEN** it references `BardActions.IronJawsKey` (a `static readonly ActionCatalogKey`) and no bare `"iron-jaws"` literal appears at the intent construction site

#### Scenario: Author declares a potion without naming an item
- **WHEN** a rotation declares an `ActionKind.Potion` entry with `CanonicalId == 0` and a catalog key
- **THEN** the catalog is accepted, the key resolves to a sampled action state whose resolved identity is the item the user configured for the current job

#### Scenario: Non-potion entry omits its action id
- **WHEN** a rotation declares a GCD, oGCD, or item entry with `CanonicalId == 0`
- **THEN** candidate preparation rejects the whole package-directory candidate

#### Scenario: Two host-resolved potions in one catalog
- **WHEN** a catalog declares more than one `CanonicalId == 0` potion entry
- **THEN** they are not merged into a single "same action declared twice" group, and each keeps its own key

### Requirement: Action state reports real availability and replacement facts
For each frozen catalog entry, `CombatFrame` SHALL report source availability and, when available, canonical and resolved action identity, unlock state, current usability, cooldown duration and remaining time in milliseconds, maximum and current charges, next-charge remaining time, cast time, recast group, range, and target compatibility where the game exposes those facts. Missing or unreadable facts SHALL be nullable or `Unavailable`; the host SHALL NOT substitute zero, `true`, or an empty collection. **For a potion entry whose declared canonical identity is zero, the host SHALL resolve the item id from the user's configuration for the current job before every sample and SHALL report the declared zero as canonical identity and the resolved item (or `null`) as resolved identity; a potion the host cannot resolve SHALL report a null resolved identity rather than a substitute item.** Recent-use queries SHALL derive from bounded submitted and confirmed history and SHALL identify which evidence was used.

#### Scenario: Action-state source is unavailable
- **WHEN** the production sampler cannot read cooldown state for a declared Bard action
- **THEN** that action state reports unavailable and the resolver cannot mistake it for ready

#### Scenario: Replaced action is ready
- **WHEN** the game currently replaces a declared base action with an unlocked upgraded action
- **THEN** the frame preserves the catalog key, reports the resolved action identity, and final execution validates that resolved identity

#### Scenario: Confirmation is delayed
- **WHEN** a request was submitted recently but no compatible confirmation has arrived
- **THEN** submitted-history reports the request while confirmed-history does not report a confirmed use

#### Scenario: User has not configured a potion for this job's attribute
- **WHEN** the host samples a host-resolved potion entry and the user has no item chosen for the current job's main attribute
- **THEN** the entry reports a null resolved identity, author-side availability is false, and no item is submitted — the failure lands on "no potion", never on a default or wrong item

#### Scenario: User changes the configured potion while the rotation is running
- **WHEN** the user picks a different item for an attribute in the host settings
- **THEN** the very next sample reports the new item as the resolved identity, without reloading the rotation
