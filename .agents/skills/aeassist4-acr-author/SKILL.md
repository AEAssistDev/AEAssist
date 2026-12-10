---
name: aeassist4-acr-author
description: Create, build, and verify external AEAssist4 combat routine packages (ACRs) using AcrSdk, StarterAcr, standard mit.*/util.* commands, and verify-acr offline self-checks.
---

# AEAssist4 External ACR Authoring

Use this skill when creating a new external ACR or updating an existing one with `AcrSdk` (outside the AEAssist4 source tree).

## 1. Project Setup from `StarterAcr/`

Copy `AcrSdk/StarterAcr/` to `<YourAcr>/` alongside `AcrSdk/lib/` (or keep `<HintPath>` pointing to `AcrSdk/lib/`):

1. **Identity alignment (mandatory)**:
   - Folder name: `ACR/<Name>/`
   - `<AssemblyName>`: `<Name>` (produces `<Name>.dll`)
   - Assembly attribute: `[assembly: CombatRoutinePackage("<PackageId>")]`
   - `IRoutinePackage.PackageId`: `new("<PackageId>")` (must match the attribute if attribute is present)
   - `RotationInfo.RotationId`: stable lowercase ID (e.g. `new("my.brd")`) used by timelines & settings storage.
2. **Reference boundary (`Private=false` on host contracts)**:
   - `AEAssist4.CombatRoutine.Contracts.dll` -> `<Private>false</Private>`
   - `AEAssist4.JobPack.Contracts.dll` -> `<Private>false</Private>`
   - `AEAssist4.ACR.Common.dll` -> `<Private>true</Private>` (shipped inside `ACR/<Name>/`)
   - `AEAssist4.Analyzers.dll` -> `<Analyzer Include="..\lib\AEAssist4.Analyzers.dll" />`
   - **Never** copy `AEAssist4.CombatRoutine.Contracts.dll`, `AEAssist4.JobPack.Contracts.dll`, or `Dalamud.*.dll` into `ACR/<Name>/`. Duplicate contract assemblies in a package folder cause type-identity mismatches.
   - **Zero Core/Dalamud source dependency** unless explicitly implementing `ICustomUiTab` (which may reference `Dalamud.Bindings.ImGui` with `Private=false` and `ImRaii` / `AEAssist4.ImGuiEx`).
3. **Compile-time rules (`AEAS0001`–`AEAS0011`)**:
   - All 11 rules are compile errors (`AEAS0001` forbids Chinese characters in C# string literals—put UI text in `loc/zh-CN.json` and `loc/en.json` as `<EmbeddedResource LogicalName="$(AssemblyName).loc.zh-CN.json" />` and `<EmbeddedResource LogicalName="$(AssemblyName).loc.en.json" />`).
   - Production code is single-threaded (`AEAS0010`/`AEAS0011`): no `Task.Run`, `Thread`, `lock`, or `ConcurrentDictionary`.
   - Never read wall clocks (`AEAS0008`): use `frame.Header.SampledAtMs` inside callbacks.
4. **Frame borrow lifetime rule**:
   - `ICombatFrame`, `ReadOnlyMemory<T>` spans (`Entities`, `Party`, `Statuses`, `ActionStates`, `BlockedTargets`), `IResolverContext`, and host delegates are **valid only until the callback returns**.
   - Store only scalar values (`ulong`, `uint`, `long`, `bool`, enums) across frames.

## 2. Designing Actions, Resolvers, Plans, UI & Commands

### ActionCatalog (`ActionCatalogKey` vs raw `uint`)
- Declare every skill/item/potion in `ActionCatalog` using a stable `ActionCatalogKey` (e.g. `"burst-shot"`).
- Set `RequiresReplacementResolution: true` when an action upgrades by level/trait (e.g. Heavy Shot `97` -> Burst Shot `16495`) or morphs (e.g. Gauss Round -> Double Check), and set `StartsBurst`, `IsOffensiveAoe`, `AoeReplacementId` accurately so host Burst/AoE toggles work automatically.
- Use `ActionKind.Potion` with `CanonicalId: 0` when letting the host resolve the player's configured potion item.

### Resolvers & Plans
- Register lanes in order via `.Resolver(ResolverLane.Gcd, "name", handler)` / `.Resolver(ResolverLane.Ogcd, "name", handler)`.
- Return `IntentBuild.Gcd(...)`, `IntentBuild.Ogcd(...)`, `IntentBuild.Potion(...)`, `ResolverResult.NoDecision`, or `ResolverResult.RequestPlan(...)`.
- Read actions via `ActionReadyQuery.IsReady(frame, entry)` / `FrameQuery.Action(frame, key)` and targets via `TargetQuery.TryAttackTarget(frame, out var target, out _, maxRange)`.
- Declare multi-step sequences (e.g. countdown openers) with `.Plans([...])`; plans are triggered internally by `ResolverResult.RequestPlan` or `NamedCommandResult.RequestPlan`—never bound directly by external name.

### Standard Author UI (3 Binding Tiers)
Declare `RotationUi` with `Controls` (public panel), `Settings` (private), `Hotkeys`, `Mutations`, `PriorityRequests`, `Panes`, and `Presets`:
- **`PriorityRequest`**: declarative action template with fixed target policy.
- **`Mutation`**: declarative setting write (`NamedSettingMutation`), applied for the next frame snapshot.
- **`Command`**: imperative callback (`NamedCommandCallback`) reading `frame` and returning `NamedCommandResult.Execute(intent)`, `Completed`, `Rejected`, or `RequestPlan`.
- Read settings inside callbacks with typed readers (`context.ReadBool`, `ReadInt`, `ReadFloat`, `ReadString`, `ReadOption`, `ReadStringList`, `ReadSteps`). Reading an undeclared key or mismatched kind throws `SettingAccessException`, causing `SettingFault` and disabling the rotation until reload.

### Standardized `mit.*` / `util.*` Commands
Register standardized named commands so `export-capabilities` and `aeassist4-job-timeline` can drive mitigation and utility actions automatically:
- Party mitigation: `mit.party` or `mit.party.<skill>` (e.g. `mit.party.troubadour`, `mit.party.tactician`, `mit.party.reprisal`, `mit.party.temperance`)
- Self/ally mitigation: `mit.self.<skill>`, `mit.ally.<skill>`
- Utility: `util.anti_kb` (Arm's Length / Surecast), `util.sprint`, `util.cleanse.<skill>`
- Use `ActionReadyQuery.IsOffCooldownForCommand(frame, entry)` inside command handlers so commands can queue within the host priority window during animation lock.

## 3. Build, Verify & Reload Loop

1. **Build & stage into `ACR/<Name>/`**:
   ```powershell
   dotnet build <Name>.csproj -c Release -p:Platform=x64 -p:AEAssistAcrRoot=.\out\ACR
   ```
2. **Run offline self-check & capability export**:
   ```bat
   AcrSdk\verify-acr.bat --acr-dir .\out\ACR --acr <Name> --export-capabilities .\out\caps --json .\out\verify-report.json
   ```
   Verify exit code `0`, `casts > 0` (when target dummy is in range), `warnings` reviewed (`mit.*`/`util.*` declared), and zero `SettingFault` / unhandled callback exceptions.
3. **Deploy to AEAssist4**:
   - Copy `.\out\ACR\<Name>\` (`<Name>.dll`, `AEAssist4.ACR.Common.dll`, optional `<Name>.pdb`) to AEAssist4's `ACR\<Name>\` directory:
     - Release/Dalamud install: `<DalamudPluginRoot>\ACR\<Name>\<Name>.dll` (sibling of the `AEAssist4\` plugin folder; user settings persist separately under `%AppData%\XIVLauncherCN\pluginConfigs\AEAssist4\CombatRoutine\Settings\<PackageId>\<RotationId>\`).
     - Repo dev build: `Output\Release\ACR\<Name>\<Name>.dll`.
4. **In-game Reload & Diagnostics**:
   - Open the AEAssist4 **Combat → Developer** tab, click **Reload All ACR** (or enter `<Name>` and click **Reload ACR**).
   - If the ACR does not appear, check the **Failed ACRs** list (`<Folder> [<Reason>]: <Message>`) right below the loaded list and enable **Authoring Diagnostics** / **Verbose Log** to inspect `PackageResultReason` (`IncompatibleContractVersion`, `InvalidEntry`, `InvalidDefinition`, `PrepareFailed`, `SettingFault`).

See [references/acr-contracts-cheatsheet.md](references/acr-contracts-cheatsheet.md) for `ICombatFrame` fields, `FrameQuery` helpers, `ExecutionWindow`, and `AEAS0001`–`AEAS0011` details.
