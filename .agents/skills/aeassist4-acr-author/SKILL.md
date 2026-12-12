---
name: aeassist4-acr-author
description: Create, build, verify, and publish external AEAssist4 combat routine packages (ACRs) by referencing the open-source AEAssist4 repo via ProjectReference and publishing acr-repo.json v1 repositories.
---

# AEAssist4 External ACR Authoring

Use this skill when creating a new external ACR or updating an existing one against the open-source AEAssist4 repository.

## 1. Project Setup from `templates/ExternalAcr/StarterAcr/`

Copy `templates/ExternalAcr/StarterAcr/` into your own ACR repository and point `AEAssistRepoRoot` (or `AEASSIST4_REPO_ROOT`) at your local AEAssist4 checkout:

1. **Identity alignment (mandatory)**:
   - Folder name: `ACR/<Name>/`
   - `<AssemblyName>`: `<Name>` (produces `<Name>.dll`)
   - Assembly attribute: `[assembly: CombatRoutinePackage("<PackageId>")]`
   - `IRoutinePackage.PackageId`: `new("<PackageId>")` (must match the attribute if attribute is present)
   - `RotationInfo.RotationId`: stable lowercase ID (e.g. `new("my.brd")`) used by timelines & settings storage.
2. **Source `<ProjectReference>` boundary (`Private="false"` on host contracts)**:
   - `$(AEAssistRepoRoot)src\AEAssist4.CombatRoutine.Contracts\AEAssist4.CombatRoutine.Contracts.csproj` -> `<Private>false</Private>`
   - `$(AEAssistRepoRoot)src\AEAssist4.Jobs\AEAssist4.Jobs.csproj` -> `<Private>false</Private>` (built-in job facts; query via `JobCatalog`, do not re-declare action tables)
   - `$(AEAssistRepoRoot)acr\src\AEAssist4.ACR.Common\AEAssist4.ACR.Common.csproj` -> `<Private>true</Private>` (shipped inside `ACR/<Name>/`)
   - `$(AEAssistRepoRoot)src\AEAssist4.Analyzers\AEAssist4.Analyzers.csproj` -> `<Analyzer>` (`OutputItemType="Analyzer" ReferenceOutputAssembly="false"`)
   - **Never** copy `AEAssist4.CombatRoutine.Contracts.dll`, `AEAssist4.Jobs.dll`, `AEAssist4*.dll`, or `Dalamud.*.dll` into `ACR/<Name>/`. Duplicate or host assemblies cause type-identity mismatches and are blocked by the repository installer.
   - Optional references: `AEAssist4.ImGuiEx` (`Private="false"`) for `ICustomUiTab`, or `test\AEAssist4.HostTestKit` + `test\AEAssist4.Simulation` in your test project.
3. **Compile-time rules (`AEAS0001`–`AEAS0011`)**:
   - All 11 rules are compile errors (`AEAS0001` forbids Chinese characters in C# string literals—put UI text in `loc/zh-CN.json` and `loc/en.json` as `<EmbeddedResource Include="loc\zh-CN.json" WithCulture="false" LogicalName="$(AssemblyName).loc.zh-CN.json" />` and `<EmbeddedResource Include="loc\en.json" WithCulture="false" LogicalName="$(AssemblyName).loc.en.json" />`).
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
- Declare multi-step sequences (e.g. countdown openers) with `.Plans([...])`; plans are triggered internally by `ResolverResult.RequestPlan` or `NamedCommandResult.Request(PlanRequest)`—never bound directly by external name.

### Standard Author UI (3 Binding Tiers)
Declare `RotationUi` with `Controls` (public panel), `Settings` (private), `Hotkeys`, `Mutations`, `PriorityRequests`, `Panes`, and `Presets`:
- **`PriorityRequest`**: declarative action template with fixed target policy.
- **`Mutation`**: declarative setting write (`NamedSettingMutation`), applied for the next frame snapshot.
- **`Command`**: imperative callback (`NamedCommandCallback`) reading `frame` and returning `NamedCommandResult.Execute(intent)`, `Completed`, `Rejected`, `Request(PlanRequest)`, or `SuppressBurstFor(long durationMs)`. Attach `CommandSpec` (`CommandParameterSpec` list, category, summary, usage example) via `Rotation.Command(name, handler, spec)` so timeline scripts can invoke parameterized commands (`context.InvokeCommand(name, arg, val)`) with runtime validation and compile-time documentation.
- **`RotationFactDeclaration` / `NamedSettingMutation`**: optionally attach `Summary` (`init`) for compile-time timeline API docs.
- **`UiControl.ShortLabelKey` / `RotationUi.Changelog` / `Rotation.StandalonePanels`**: declare compact overlay short labels (`ShortLabelKey`), version changelog entries (`RotationChangelogEntry`), and pop-out tool panels (`IAcrStandalonePanel`).
- Read settings inside callbacks with typed readers (`context.ReadBool`, `ReadInt`, `ReadFloat`, `ReadString`, `ReadOption`, `ReadStringList`, `ReadSteps`), and read parameterized timeline arguments via `context.TryGetArgument(name, out var value)`. Reading an undeclared key or mismatched kind throws `SettingAccessException`, causing `SettingFault` and disabling the rotation until reload.

### Standardized `mit.*` / `util.*` Commands
Register standardized named commands so `export-capabilities` and `aeassist4-job-timeline` can drive mitigation and utility actions automatically:
- Party mitigation: `mit.party` or `mit.party.<skill>` (e.g. `mit.party.troubadour`, `mit.party.tactician`, `mit.party.reprisal`, `mit.party.temperance`)
- Self/ally mitigation: `mit.self.<skill>`, `mit.ally.<skill>`
- Utility: `util.anti_kb` (Arm's Length / Surecast), `util.sprint`, `util.cleanse.<skill>`
- Use `ActionReadyQuery.IsOffCooldownForCommand(frame, entry)` inside command handlers so commands can queue within the host priority window during animation lock.

## 3. Build, Verify & Publish Loop

1. **Build & stage into `ACR/<Name>/`** (automatically emits `timeline-api.md` & `timeline-api.json` next to `<Name>.dll` when `Timeline.Validator` is built in `AEAssistRepoRoot`, or via `export-api`):
   ```powershell
   dotnet build <Name>.csproj -c Release -p:Platform=x64 -p:AEAssistAcrRoot=.\out\ACR
   ```
2. **Run offline self-check, API doc export & capability export**:
   ```powershell
   dotnet <AEAssistRepoRoot>\Output\Tools\Timeline.Validator\AEAssist4.Timeline.Validator.dll export-api --acr-dir .\out\ACR --acr <Name>
   dotnet <AEAssistRepoRoot>\Output\Tools\Timeline.Validator\AEAssist4.Timeline.Validator.dll verify-acr --acr-dir .\out\ACR --acr <Name> --export-capabilities .\out\caps --json .\out\verify-report.json
   ```
   Verify `timeline-api.md` & `timeline-api.json` exist in `.\out\ACR\<Name>\`, exit code `0`, `casts > 0` (when target dummy is in range), `warnings` reviewed (`mit.*`/`util.*` declared), and zero `SettingFault` / unhandled callback exceptions.
3. **Publish for runtime download (`acr-repo.json` v1)**:
   - Run `powershell -NoProfile -ExecutionPolicy Bypass -File tools/package-acr-repo.ps1 -AcrDir .\out\ACR -OutDir .\out\AcrRepo -Version 1.0.0` (or package `<Name>-v1.0.0.zip` + `acr-repo.json` following `docs/contracts/external-acr-repo-v1.md`).
   - Upload the zip assets to your GitHub/Gitee Release and commit `acr-repo.json` to your repository root.
   - Users paste your repository URL into AEAssist4 **Combat Routine → External ACRs** to download, update, and hot-reload in-game.
4. **Local in-game reload & diagnostics**:
   - Copy `.\out\ACR\<Name>\` into AEAssist4's `ACR\` directory (sibling of `AEAssist4.Loader.dll` or `Output\Release\ACR\`) and click **Reload All ACR** in **Combat Routine → Developer**.

See [references/acr-contracts-cheatsheet.md](references/acr-contracts-cheatsheet.md) for `ICombatFrame` fields, `FrameQuery` helpers, `ExecutionWindow`, and `AEAS0001`–`AEAS0011` details.
