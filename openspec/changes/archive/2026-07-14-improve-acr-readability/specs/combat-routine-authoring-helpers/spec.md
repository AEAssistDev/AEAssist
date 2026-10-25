## MODIFIED Requirements

### Requirement: Frame lookups use host-provided helpers
Contracts SHALL provide `FrameQuery.Action(in CombatFrame, ActionCatalogKey)` returning the matching `ActionStateSnapshot?` and `FrameQuery.Status(in CombatFrame, ulong targetObjectId, uint statusId)` returning the matching `StatusSnapshot?`, so ACR authors do not hand-write per-frame O(n) scans. Helpers SHALL read only the current frame partition, honour partition `Availability` (return `null` when `Unavailable`), and SHALL NOT retain the frame, span, or any borrowed reference after returning. Contracts SHALL additionally provide these combat-query helpers on `FrameQuery`: `ActionReady(in CombatFrame, ActionCatalogKey)` returning `bool` (action is available, unlocked, usable and has resolved id); `ActionReadySoon(in CombatFrame, ActionCatalogKey, long withinMs)` returning `bool` (action is unlocked and cooldown remaining is within the given window); `HasStatus(in CombatFrame, uint statusId)` returning `bool` (player self has the status owned by self); `OwnedStatusRemaining(in CombatFrame, ulong targetObjectId, params uint[] statusIds)` returning `long?` (remaining ms of the first matching player-owned status, or null); `RecentlyUsedAction(in CombatFrame, ActionCatalogKey, long windowMs)` returning `bool` (action was submitted or confirmed within the window); `HasAttackableTarget(in CombatFrame)` returning `bool`; `CountNearTarget(in CombatFrame, float radiusYalms)` returning `int`; `TryCurrentEntity(in CombatFrame, out EntitySnapshot)` returning `bool`. Authors MAY still scan partitions directly, but the Demo reference rotation SHALL use these helpers for every keyed action, status, target and history lookup. The type formerly known as `FrameFind` is renamed to `FrameQuery`; the old name SHALL NOT appear in new code.

#### Scenario: Action state lookup on unavailable partition
- **WHEN** a resolver calls `FrameQuery.Action` while the `ActionStates` partition is `Unavailable`
- **THEN** the helper returns `null` and the resolver treats the action as not-ready rather than scanning an empty span

#### Scenario: Author removes hand-written scan
- **WHEN** the Demo resolver previously called a private `Ready(frame, "iron-jaws")` helper
- **THEN** after migration it calls `FrameQuery.ActionReady(frame, BardActions.IronJawsKey)` and the private scan helper is removed

#### Scenario: Author checks player status
- **WHEN** a resolver needs to check if the player has Hawk's Eye buff
- **THEN** it calls `FrameQuery.HasStatus(frame, BardActions.HawksEyeStatus)` instead of hand-writing a span scan

### Requirement: Weave preference selection uses host helper
Contracts SHALL provide `ExecutionWindowExtensions.PreferWeave(in CombatFrame)` returning the `WindowPreference` derived purely from `frame.ExecutionWindow` (`FirstWeave` when `ConfirmedWeaveCount == 0 && FirstWeaveEligible`, `SecondWeave` when `== 1 && SecondWeaveEligible`, `PolicyThirdWeave` when eligible, else `AnySafe`). The helper SHALL be deterministic and stateless, and SHALL NOT consult host settings beyond the frame. The Demo reference rotation SHALL use it in place of any private `Window()` helper. This helper SHALL reside in a file named `WeaveExt.cs`.

#### Scenario: First weave slot open
- **WHEN** `ConfirmedWeaveCount` is 0 and `FirstWeaveEligible` is true
- **THEN** `PreferWeave` returns `FirstWeave` without the author re-deriving the switch

### Requirement: Typed setting reads use a generic host helper
Contracts SHALL provide `SettingsSnapshot.Read<T>(this SettingsSnapshot?, SessionId, string key, SettingValueKind, T fallback)` returning the typed value or `fallback`, collapsing the Bool/Option/Int/List/Custom readers into one generic call. The helper SHALL interpret `null` snapshot, `UnknownKey`, `WrongKind`, and `StaleSnapshot` uniformly as "use fallback", and SHALL NOT throw on a stale session. The Demo reference rotation SHALL use it in place of five near-duplicate reader methods. This helper SHALL reside in a file named `SettingsExt.cs`.

#### Scenario: Snapshot not yet published
- **WHEN** a resolver reads a toggle before the UI has published a snapshot
- **THEN** `Read` returns the supplied fallback without the author null-checking the snapshot

### Requirement: Intent construction uses host helper
Contracts SHALL provide `IntentBuild` as a static class with `Gcd(ActionCatalogKey key)` returning `ResolverResult.Execute(...)` with `ActionKind.Gcd`/`ActionLane.Gcd`/`CurrentTarget`/`AnySafe`, `Ogcd(ActionCatalogKey key, WindowPreference window, ActionTarget? target = null)` returning `ResolverResult.Execute(...)` with `ActionKind.Ogcd`/`ActionLane.Ogcd`, and `Potion(ActionCatalogKey key, WindowPreference window)` returning `ResolverResult.Execute(...)` with `ActionKind.Potion`/`Self`. The Demo reference rotation SHALL use `IntentBuild` instead of private `Gcd()`/`Ogcd()`/`Potion()` helpers. This helper SHALL reside in a file named `IntentBuild.cs`.

#### Scenario: Author constructs a GCD intent
- **WHEN** a resolver decides to execute Heavy Shot
- **THEN** it calls `IntentBuild.Gcd(BardActions.HeavyShotKey)` instead of manually constructing `new ActionIntent(...)` or a private wrapper

### Requirement: Hotkey chords use named virtual-key constants
Contracts SHALL provide named virtual-key (VK) constants in a static class named `VirtualKeys` (e.g. `VK_J`, `VK_P`, `VK_M`) so ACR authors do not pass raw integer key codes. The constants SHALL be `const int` fields whose values are the underlying VK codes, and `RotationHotkey.DefaultChord` construction in the Demo reference rotation SHALL reference them by name. The type formerly known as `HotkeyKeys` is renamed to `VirtualKeys`; the old name SHALL NOT appear in new code. This class SHALL reside in a file named `VirtualKeys.cs`.

#### Scenario: Author declares a default hotkey chord
- **WHEN** the Demo declares a hotkey previously written as `new HotkeyChord(74, ...)`
- **THEN** after migration it references `VirtualKeys.VK_J` and no raw integer key code appears in the rotation source

### Requirement: Helper files use module-based naming
Contracts authoring helper files SHALL be named after their module classification, not a generic `AuthoringHelpers`. The file `AuthoringHelpers.cs` SHALL be deleted and replaced by: `FrameQuery.cs` (frame data queries), `IntentBuild.cs` (resolver/plan result builders), `WeaveExt.cs` (weave window extension), `SettingsExt.cs` (settings reading extension), and `VirtualKeys.cs` (VK constants). Each file SHALL contain exactly one primary type matching the file name.

#### Scenario: Author searches for frame query helper
- **WHEN** an author looks for the action-state lookup function
- **THEN** they find `FrameQuery.Action()` in `FrameQuery.cs`, not a generic `AuthoringHelpers.cs` catch-all file
