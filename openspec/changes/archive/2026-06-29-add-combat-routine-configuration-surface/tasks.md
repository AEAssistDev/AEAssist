## 1. Configuration Model

- [x] 1.1 Add CombatRoutine host-level settings to `Configuration` for enabled state, auto target, selected rotation key, and last reload folder.
- [x] 1.2 Add small helper methods or service-side code to apply saved CombatRoutine settings during initialization.
- [x] 1.3 Save CombatRoutine settings only when UI/service values actually change.
- [x] 1.4 Update localization text for persisted settings and diagnostics.

## 2. Rotation Context And ACR Settings

- [x] 2.1 Add a lightweight `RotationContext` carrying `ICombatRoutineService` and the rotation setting folder.
- [x] 2.2 Update `IRotationEntry` and `RotationManager` to configure entries through `RotationContext`.
- [x] 2.3 Compute stable per-rotation setting folders under a host-owned settings root and create folders on demand.
- [x] 2.4 Update Demo ACR to consume the new rotation context.
- [x] 2.5 Add optional rotation settings UI contract and render it for the selected rotation when present.

## 3. Runtime Restore Behavior

- [x] 3.1 Persist selected rotation key when the user selects a rotation.
- [x] 3.2 Restore selected rotation after reload all when the saved key is present.
- [x] 3.3 Record a visible diagnostic when the saved rotation key cannot be restored.
- [x] 3.4 Persist and restore the reload folder input field.

## 4. Hotkey Configuration

- [x] 4.1 Add minimal persisted hotkey mapping model for action id, action kind, display name, forced mode, source name, enabled flag, and target.
- [x] 4.2 Add or reuse an injected key-state abstraction so CombatRoutine does not directly call Dalamud runtime objects.
- [x] 4.3 Implement per-frame hotkey evaluation that calls `EnqueueHotkeyAction` for newly pressed enabled mappings.
- [x] 4.4 Add a minimal ImGui UI to inspect and edit hotkey mappings required for verification.

## 5. Documentation And Verification

- [x] 5.1 Update `src/AEAssist4/CombatRoutine/AGENTS.md` with configuration, ACR settings, and hotkey boundaries.
- [x] 5.2 Build `src/AEAssist4/AEAssist4.csproj` successfully.
- [x] 5.3 Build `src/AEAssist.ACR.Demo/AEAssist.ACR.Demo.csproj` successfully.
- [x] 5.4 Run or document simulator verification for persisted runtime settings, ACR reload restore, Demo ACR setting folder, and hotkey enqueue diagnostics.

Manual simulator verification path: run `dotnet run --project test/AEAssist4.Simulator`, open CombatRoutine, click reload all ACR, select `Demo Bard`, confirm the ACR setting folder is displayed, toggle enabled/auto target, edit reload folder, add a hotkey mapping, restart simulator, and confirm persisted values restore.
