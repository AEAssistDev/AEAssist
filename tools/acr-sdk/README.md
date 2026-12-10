# AEAssist4 External ACR SDK (`AcrSdk`)

Build, verify, and deploy external AEAssist4 Combat Routine Packages (`ACR/<Name>/<Name>.dll`) without needing the AEAssist4 source tree.

## Directory Layout

- `StarterAcr/`: Minimal compiling & runnable Bard ACR template (`StarterAcr.csproj`, `StarterPackage.cs`, `loc/*.json`).
- `lib/`: Host contract & analyzer binaries:
  - `AEAssist4.CombatRoutine.Contracts.dll` + `.xml` (compile against with `Private="false"`)
  - `AEAssist4.JobPack.Contracts.dll` (compile against with `Private="false"`)
  - `AEAssist4.ACR.Common.dll` (ship alongside your ACR with `Private="true"`)
  - `AEAssist4.Analyzers.dll` (compile-time analyzer `AEAS0001`–`AEAS0011`)
- `verify-acr.bat`: Offline ACR self-check CLI wrapper (`AEAssist4.Timeline.Validator verify-acr`).
- `aeassist4-acr-author/`: Agent skill (`SKILL.md` + `references/acr-contracts-cheatsheet.md`) for Claude Code, Codex, Antigravity, or Cursor.

## Prerequisites

- **.NET 10 SDK** (`dotnet --version` >= `10.0`) on Windows x64.
- Optional: **TimelineSkills** bundle (`Output/<Config>/TimelineSkills/` or installed via `install-skills.bat`) so `verify-acr.bat` locates `AEAssist4.Timeline.Validator.dll` automatically.

## Quickstart

1. Copy `StarterAcr/` to `<MyAcr>/` inside `AcrSdk/` (or update `<HintPath>` to `AcrSdk\lib\`), and align folder name, `<AssemblyName>`, `[CombatRoutinePackage("...")]`, and `PackageId`.
2. Build & stage into `ACR/<Name>/`:
   ```powershell
   dotnet build <MyAcr>\<MyAcr>.csproj -c Release -p:Platform=x64 -p:AEAssistAcrRoot=.\out\ACR
   ```
3. Run offline self-check & capability export:
   ```bat
   verify-acr.bat --acr-dir .\out\ACR --export-capabilities .\out\caps
   ```
4. Copy `.\out\ACR\<MyAcr>\` into AEAssist4's `ACR\` directory and click **Reload All ACR** in the in-game Developer panel.

## Using with AI Coding Tools

Copy `aeassist4-acr-author\` into your agent skills folder (`~/.claude/skills/`, `~/.agents/skills/`, `~/.gemini/antigravity/skills/`, or `~/.cursor/skills/`) or run `install-skills.bat` from `TimelineSkills\`.
