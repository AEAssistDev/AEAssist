## MODIFIED Requirements

### Requirement: Bard supports songs burst potion and utility through host facts
Bard SHALL base song timing, repertoire, Soul Voice and coda decisions on the available versioned gauge; status ownership/duration on source-aware status facts; cooldown and charge decisions on catalog action state; burst and potion timing on encounter, countdown, execution-window, plan, and submitted/confirmed history. Missing required facts SHALL suppress the dependent action and produce a diagnostic decision reason rather than treating missing values as ready or false. Utility and potion SHALL be declared in the action catalog under an `ActionCatalogKey`, dispatched on their `ActionLane`, and resolved through `ActionTarget` on the same scheduler submission path as all other actions.

#### Scenario: Gauge is unavailable
- **WHEN** a song transition rule requires Bard gauge facts but the gauge partition is unavailable
- **THEN** the song action is not selected and unrelated decisions with available facts may continue

#### Scenario: Potion was submitted but not confirmed
- **WHEN** submitted history contains the current potion request without compatible confirmation
- **THEN** Bard does not submit a duplicate potion while the host reservation or attempt remains active

### Requirement: Bard authoring controls are stable and complete
The rotation SHALL declare stable typed settings for mode/QT dependencies, song order and durations, target-count and resource thresholds, DoT policy, burst and potion policy, opener selection, bounded custom opener steps, and hotkeys. Mutations SHALL become visible at update boundaries through immutable settings snapshots. The package SHALL NOT expose arbitrary ImGui callbacks or copy Wotou globals, `Core.Me`, battle-data singletons, mutable slots/queues, service locators, Dalamud objects, reflection triggers, or direct cast methods.

#### Scenario: User disables a parent QT
- **WHEN** a parent Bard QT is disabled
- **THEN** its declared dependent controls are ineffective according to the published dependency rule on the next frame without mutating unrelated settings

#### Scenario: Song order is edited
- **WHEN** the user commits a valid unique ordered song list
- **THEN** the next settings snapshot contains the complete new order and current resolver state does not retain a mutable reference to the editor list
