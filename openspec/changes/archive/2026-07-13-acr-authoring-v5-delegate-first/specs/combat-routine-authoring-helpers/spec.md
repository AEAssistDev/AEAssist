# combat-routine-authoring-helpers Delta Specification

## ADDED Requirements

### Requirement: Frame lookups use host-provided helpers
Contracts SHALL provide `FrameFind.Action(in CombatFrame, ActionCatalogKey)` returning the matching `ActionStateSnapshot?` and `FrameFind.Status(in CombatFrame, ulong targetObjectId, uint statusId)` returning the matching `StatusSnapshot?`, so ACR authors do not hand-write per-frame O(n) scans. Helpers SHALL read only the current frame partition, honour partition `Availability` (return `null` when `Unavailable`), and SHALL NOT retain the frame, span, or any borrowed reference after returning. Authors MAY still scan partitions directly, but the Demo reference rotation SHALL use these helpers for every keyed action and status lookup.

#### Scenario: Action state lookup on unavailable partition
- **WHEN** a resolver calls `FrameFind.Action` while the `ActionStates` partition is `Unavailable`
- **THEN** the helper returns `null` and the resolver treats the action as not-ready rather than scanning an empty span

#### Scenario: Author removes hand-written scan
- **WHEN** the Demo resolver previously called a private `Ready(frame, "iron-jaws")` helper
- **THEN** after migration it calls `FrameFind.Action(frame, BardActions.IronJawsKey)` once and the private scan helper is removed

### Requirement: Weave preference selection uses host helper
Contracts SHALL provide `ExecutionWindowExtensions.PreferWeave(in CombatFrame)` returning the `WindowPreference` derived purely from `frame.ExecutionWindow` (`FirstWeave` when `ConfirmedWeaveCount == 0 && FirstWeaveEligible`, `SecondWeave` when `== 1 && SecondWeaveEligible`, `PolicyThirdWeave` when eligible, else `AnySafe`). The helper SHALL be deterministic and stateless, and SHALL NOT consult host settings beyond the frame. The Demo reference rotation SHALL use it in place of any private `Window()` helper.

#### Scenario: First weave slot open
- **WHEN** `ConfirmedWeaveCount` is 0 and `FirstWeaveEligible` is true
- **THEN** `PreferWeave` returns `FirstWeave` without the author re-deriving the switch

### Requirement: Typed setting reads use a generic host helper
Contracts SHALL provide `SettingsSnapshot.Read<T>(this SettingsSnapshot?, SessionId, string key, SettingValueKind, T fallback)` returning the typed value or `fallback`, collapsing the Bool/Option/Int/List/Custom readers into one generic call. The helper SHALL interpret `null` snapshot, `UnknownKey`, `WrongKind`, and `StaleSnapshot` uniformly as "use fallback", and SHALL NOT throw on a stale session. The Demo reference rotation SHALL use it in place of five near-duplicate reader methods.

#### Scenario: Snapshot not yet published
- **WHEN** a resolver reads a toggle before the UI has published a snapshot
- **THEN** `Read` returns the supplied fallback without the author null-checking the snapshot

### Requirement: Hotkey chords use named virtual-key constants
Contracts SHALL provide named virtual-key (VK) constants for every key accepted by `ImGuiCombatHotkeyInput` (e.g. `VK_J`, `VK_P`, `VK_M`) so ACR authors do not pass raw integer key codes. The constants SHALL be `const int` fields whose values are the underlying VK codes, and `RotationHotkey.DefaultChord` construction in the Demo reference rotation SHALL reference them by name.

#### Scenario: Author declares a default hotkey chord
- **WHEN** the Demo declares a hotkey previously written as `new HotkeyChord(74, ...)`
- **THEN** after migration it references `HotkeyKeys.VK_J` and no raw integer key code appears in the rotation source
