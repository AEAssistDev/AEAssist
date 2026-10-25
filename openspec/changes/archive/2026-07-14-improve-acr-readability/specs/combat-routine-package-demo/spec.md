## MODIFIED Requirements

### Requirement: Demo production code is concise elegant and readable
Demo SHALL organize production Bard behavior into cohesive domain-oriented files. Ordered combat decisions SHALL use table-driven resolvers where that makes priority explicit. The implementation SHALL minimize types and layers, share pure helpers for repeated combat predicates (via `FrameQuery`/`IntentBuild` from Contracts), use intent-revealing names, avoid a one-class-per-action mechanical port, and introduce no speculative generic abstraction. Comments SHALL be sparse and explain only non-obvious combat policy, while the rotation entry SHALL remain a straightforward fluent composition.

Demo resolver methods SHALL NOT contain single-line ternary chains longer than one level of nesting or single-line `if` conditions with more than three predicates. Complex boolean decisions SHALL use early-return with named local variables or named helper methods. Demo SHALL NOT declare private helpers that duplicate Contracts-provided `FrameQuery` or `IntentBuild` methods; all action-readiness, status-presence, recent-use, target-presence and intent-construction calls SHALL use the shared helpers.

Demo resolvers SHALL be split across multiple files organized by lane or by feature domain (e.g. `GcdResolvers.cs`, `OgcdResolvers.cs`, `AlwaysResolvers.cs`), not crammed into a single `BardResolvers.cs`. Each `.cs` source file in the Demo (excluding configuration/schema definition files such as `BardActions.cs` and `BardSettings.cs`) SHALL NOT exceed 500 lines.

#### Scenario: Reviewer traces a Bard decision
- **WHEN** a reviewer traces why a song, DoT refresh, spender, utility, or filler wins
- **THEN** the relevant domain file, ordered resolver declaration, named predicate, and policy comment reveal the decision without traversing mechanical action classes or unrelated abstraction layers

#### Scenario: Author changes a Bard rule
- **WHEN** an author adds or changes one priority rule or repeated combat predicate
- **THEN** the edit is localized to the owning domain resolver table and, when shared, one pure helper plus focused tests

#### Scenario: Resolver uses shared helpers
- **WHEN** a resolver checks if Iron Jaws is ready
- **THEN** it calls `FrameQuery.ActionReady(frame, BardActions.IronJawsKey)` instead of a private `Ready()` helper

#### Scenario: No private duplicate helpers
- **WHEN** a reviewer searches Demo source for private helper methods
- **THEN** there are no private `Ready()`, `HasSelfStatus()`, `OwnedStatus()`, `RecentlyActive()`, `Gcd()`, `Ogcd()` or similar helpers that duplicate Contracts-provided `FrameQuery` or `IntentBuild` methods

#### Scenario: No mega ternary chains
- **WHEN** a reviewer inspects any Demo resolver method
- **THEN** no single expression contains nested ternary operators (`? :`) more than one level deep, and no single `if` condition spans more than three predicates on one line

#### Scenario: Resolver files split by domain
- **WHEN** a reviewer opens the Demo Bard directory
- **THEN** resolvers are organized into multiple files (e.g. by lane: `GcdResolvers.cs`, `OgcdResolvers.cs`, `AlwaysResolvers.cs`) rather than a single monolithic `BardResolvers.cs`

#### Scenario: File size within limit
- **WHEN** a reviewer checks any Demo `.cs` file (excluding config/schema files)
- **THEN** no file exceeds 500 lines
