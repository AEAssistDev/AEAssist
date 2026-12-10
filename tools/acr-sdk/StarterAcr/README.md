# StarterAcr

Minimal external Bard (`JobId.Bard`) ACR template built against `AcrSdk`.

## 3-Step Quickstart

1. **Build** (analyzers `AEAS0001`–`AEAS0011` run automatically; also deploys if `-p:AEAssistAcrRoot=...` is passed):

   ```powershell
   dotnet build StarterAcr.csproj -c Release -p:Platform=x64 -p:AEAssistAcrRoot=.\out\ACR
   ```

2. **Verify offline** with `verify-acr` (exports capability manifest & runs 30s headless smoke check):

   ```bat
   ..\verify-acr.bat --acr-dir .\out\ACR --acr StarterAcr --export-capabilities .\out\caps
   ```

3. **Deploy & Reload in-game**:

   Copy `.\out\ACR\StarterAcr\` (containing `StarterAcr.dll`, `AEAssist4.ACR.Common.dll`, and optional `StarterAcr.pdb`) into your AEAssist4 `ACR\` directory (e.g. `%AppData%\XIVLauncherCN\installedPlugins\AEAssist4\<version>\..\ACR\StarterAcr\` or dev `Output\Release\ACR\StarterAcr\`), then click **Reload All ACR** / **Reload ACR** in the in-game Developer panel.

> **Renaming:** Update `<AssemblyName>` in `StarterAcr.csproj`, `[assembly: CombatRoutinePackage("...")]` / `PackageId` in `StarterPackage.cs`, and the deployed folder name together so `ACR/<Name>/<Name>.dll` matches.
