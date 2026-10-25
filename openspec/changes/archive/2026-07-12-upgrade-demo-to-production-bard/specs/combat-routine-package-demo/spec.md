# combat-routine-package-demo Delta Specification

## MODIFIED Requirements

### Requirement: Demo 是可读的作者示例
Demo SHALL 只发布一个 production-capable Standard Bard rotation with stable package identity `AEAssist.ACR.Demo` and rotation identity `demo.bard`. It SHALL use named constants and sparse concise Simplified Chinese comments only for non-obvious combat policy. The rotation SHALL expose its complete action catalog, ordered resolver lanes, Bard settings/QT, Plans/openers, named flows, priority-request hotkeys, timeline controls, lifecycle, and execution events through a straightforward fluent Contracts entry. It SHALL retain only package-owned configuration and copied scalar/session identities. The separate internal DLL and Contracts-only project dependency SHALL keep production Bard code maintainable and testable; they SHALL NOT be described or implemented as a sandbox, adversarial validation boundary, or runtime forbidden-reference scan.

#### Scenario: Standard author value changes a decision
- **WHEN** a test changes a Bard QT, song order, threshold, mode, or opener and advances to the next frame
- **THEN** the resolver or Plan observes the immutable replacement settings and produces the corresponding deterministic outcome

#### Scenario: Plan receives action results
- **WHEN** a Demo opener submits an action and receives matching submitted and confirmed events
- **THEN** Demo observes the same activation, step, and attempt identities and advances only after confirmation

#### Scenario: Required frame fact is unavailable
- **WHEN** a Bard rule needs gauge, status, target, action-state, or encounter data whose partition is unavailable
- **THEN** Demo emits no dependent action and records a closed no-decision reason instead of assuming a default

### Requirement: Demo 成品可以直接验证
Demo SHALL use `AEAssist4.CombatRoutine.Contracts` as its project dependency; its entry and private dependencies SHALL output exactly to `Output/ACR/AEAssist.ACR.Demo/`, with entry file `AEAssist.ACR.Demo.dll`, and SHALL NOT be copied into another ACR directory. This assembly boundary SHALL support independent build, loading, testing, and collectible reload rather than security isolation. E2E tests SHALL load that directory through the production loader and drive the production frame sampler, catalog publication, resolver/Plan invocation, scheduler, target freezer, execution gate, event correlation, diagnostics, and unload owner. Simulator fixtures SHALL deterministically provide Bard gauge, statuses, action replacement/cooldowns/charges, entities/hitboxes, party, countdown/encounter, and event history.

#### Scenario: Demo 端到端加载运行
- **WHEN** tests load Demo from build output and execute the Bard acceptance matrix through production Update
- **THEN** Demo receives only Contracts values, all actions use one submission path, frozen targets are preserved, and close leaves the old ALC collectible

#### Scenario: Candidate reload fails
- **WHEN** an invalid replacement Demo candidate is prepared while the current Bard session is active
- **THEN** catalog, sampler, callbacks, settings, Plan, timeline, and scheduler ownership all remain on the complete old publication

### Requirement: Demo demonstrates fluent composition
Demo SHALL use one ordinary package-owned Bard state object and return a Contracts `Rotation` composed from required ordered resolvers plus optional action catalog, typed UI, dynamic Plans and bindings, commands, hotkeys, timeline, lifecycle, and execution-event capabilities. The state object SHALL NOT implement a host capability interface, expose a global singleton, own an action queue, or retain `CombatFrame` collections after callback return.

#### Scenario: Demo source is extensible
- **WHEN** an author inspects the Demo rotation entry
- **THEN** each optional capability is visible as one fluent chain operation and absent capabilities require no methods

### Requirement: Demo production code is concise elegant and readable
Demo SHALL organize production Bard behavior into cohesive domain-oriented files. Ordered combat decisions SHALL use table-driven resolvers where that makes priority explicit. The implementation SHALL minimize types and layers, share pure helpers for repeated combat predicates, use intent-revealing names, avoid a one-class-per-action mechanical port, and introduce no speculative generic abstraction. Comments SHALL be sparse and explain only non-obvious combat policy, while the rotation entry SHALL remain a straightforward fluent composition.

#### Scenario: Reviewer traces a Bard decision
- **WHEN** a reviewer traces why a song, DoT refresh, spender, utility, or filler wins
- **THEN** the relevant domain file, ordered resolver declaration, named predicate, and policy comment reveal the decision without traversing mechanical action classes or unrelated abstraction layers

#### Scenario: Author changes a Bard rule
- **WHEN** an author adds or changes one priority rule or repeated combat predicate
- **THEN** the edit is localized to the owning domain resolver table and, when shared, one pure helper plus focused tests
