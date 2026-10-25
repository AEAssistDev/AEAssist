# combat-routine-bard-parity Delta Specification

## ADDED Requirements

### Requirement: Production Bard preserves Wotou combat behavior
The Demo Bard rotation SHALL reproduce the observable Wotou Bard decision domains through Contracts-only state: single-target and area rotation, DoT application and refresh with Iron Jaws, song ordering and transitions, repertoire/proc use, Soul Voice spending, burst alignment, potion use, utility, opener execution, and post-interruption recovery. Its deterministic resolver order SHALL place safety and active plan work before forced requests, utility, burst/song decisions, DoT maintenance, proc/resource spenders, and fillers, with AoE actions selected only when hitbox-aware target counts meet configured thresholds.

#### Scenario: Both DoTs approach refresh
- **WHEN** a valid hostile target has both Bard DoTs inside the configured refresh window and Iron Jaws is usable
- **THEN** Bard selects Iron Jaws before filler or ordinary proc spending

#### Scenario: AoE threshold is met
- **WHEN** the configured number of valid hostile hitboxes intersects the declared AoE geometry
- **THEN** Bard selects the eligible AoE branch while preserving one frozen execution target

#### Scenario: Soul Voice reaches its threshold
- **WHEN** Apex Arrow is usable, Soul Voice meets the configured threshold, and no higher-priority safety, plan, song, DoT, or burst rule applies
- **THEN** Bard selects the Soul Voice spender and does not also submit a filler that update

### Requirement: Bard supports songs burst potion and utility through host facts
Bard SHALL base song timing, repertoire, Soul Voice and coda decisions on the available versioned gauge; status ownership/duration on source-aware status facts; cooldown and charge decisions on catalog action state; burst and potion timing on encounter, countdown, execution-window, plan, and submitted/confirmed history. Missing required facts SHALL suppress the dependent action and produce a diagnostic decision reason rather than treating missing values as ready or false. Utility and potion SHALL use `SlotAction` and the same scheduler submission path as all other actions.

#### Scenario: Gauge is unavailable
- **WHEN** a song transition rule requires Bard gauge facts but the gauge partition is unavailable
- **THEN** the song action is not selected and unrelated decisions with available facts may continue

#### Scenario: Potion was submitted but not confirmed
- **WHEN** submitted history contains the current potion request without compatible confirmation
- **THEN** Bard does not submit a duplicate potion while the host reservation or attempt remains active

### Requirement: Bard openers and recovery are host-managed sequences
Bard SHALL publish named opener definitions, including configurable custom opener action lists, as dynamic host-managed Plans with stable activation and step identities. Countdown-relative steps, deadlines, retries, skips, aborts, and recovery SHALL use Plan results and current frames; forced interruption SHALL return control to the Plan scheduler for explicit re-evaluation. Bard SHALL NOT retain an action queue, advance a step from request acceptance alone, or call an action API directly.

#### Scenario: Countdown reaches an opener offset
- **WHEN** the selected opener has an eligible countdown-relative step and its execution window opens
- **THEN** the Plan emits that step through the one scheduler gate and advances only after compatible confirmation

#### Scenario: Forced utility interrupts an opener
- **WHEN** host policy permits a forced utility request to interrupt the active opener
- **THEN** the opener retains its activation identity and re-evaluates its current step against a fresh frame before retrying, skipping, or aborting

### Requirement: Bard authoring controls are stable and complete
The rotation SHALL declare stable typed settings for mode/QT dependencies, song order and durations, target-count and resource thresholds, DoT policy, burst and potion policy, opener selection, bounded custom opener steps, hotkeys, and timeline controls. Mutations SHALL become visible at update boundaries through immutable settings snapshots. The package SHALL NOT expose arbitrary ImGui callbacks or copy Wotou globals, `Core.Me`, battle-data singletons, mutable slots/queues, service locators, Dalamud objects, reflection triggers, or direct cast methods.

#### Scenario: User disables a parent QT
- **WHEN** a parent Bard QT is disabled
- **THEN** its declared dependent controls are ineffective according to the published dependency rule on the next frame without mutating unrelated settings

#### Scenario: Song order is edited
- **WHEN** the user commits a valid unique ordered song list
- **THEN** the next settings snapshot contains the complete new order and current resolver state does not retain a mutable reference to the editor list

### Requirement: Bard parity has a deterministic acceptance matrix
Automated tests SHALL drive the production loader, frame publisher, scheduler, action execution, and Simulator fixtures for every supported Bard domain. The matrix SHALL include ST/AoE boundaries, owned/foreign and missing statuses, Iron Jaws timing, each song and transition, repertoire/procs, Soul Voice thresholds, burst/potion windows, utility, countdown opener timing, retries/skips/aborts, interruption recovery, QT/mode changes, hotkeys, timeline mutation, unavailable sources, target disappearance, request rejection, confirmation timeout, reload, and collectible unload.

#### Scenario: Production parity suite runs
- **WHEN** the complete Bard acceptance matrix executes against deterministic fixtures
- **THEN** each expected action, no-action reason, frozen target, attempt transition, and sequence transition is asserted through production boundaries rather than a package-only mock scheduler

#### Scenario: Package reload occurs during combat
- **WHEN** a Bard session with an active plan and pending priority request is replaced
- **THEN** old work is cancelled, no old callback or target executes, the new session starts from its own settings/frame state, and the old ALC is collectible

### Requirement: Production Bard implementation is concise elegant and readable
Production Bard code SHALL use cohesive domain-oriented files and table-driven ordered resolvers where appropriate to make combat priority explicit. It SHALL use the minimum practical number of types and layers, shared pure helpers for repeated combat predicates, and intent-revealing names. It SHALL NOT use a one-class-per-action mechanical port or speculative generic abstractions. Comments SHALL be sparse and explain only non-obvious combat policy, and the package entry SHALL compose the rotation through a straightforward fluent sequence.

#### Scenario: Reviewer traces a combat decision
- **WHEN** a reviewer traces why one eligible Bard action wins over another
- **THEN** the owning domain file exposes the ordered rule, its intent-revealing predicate, and any non-obvious policy without requiring traversal through one class per action or generic indirection

#### Scenario: Developer adds or changes a rule
- **WHEN** a developer adds or changes one Bard combat rule
- **THEN** the implementation requires localized edits to the owning ordered resolver table and, if a predicate repeats across domains, one shared pure helper plus focused tests
