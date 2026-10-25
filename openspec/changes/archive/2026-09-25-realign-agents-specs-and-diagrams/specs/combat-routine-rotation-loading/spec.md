## MODIFIED Requirements

### Requirement: 本地 ACR 使用固定 DLL 约定加载
宿主 SHALL 只将 ACR 根目录下名称有效的一级子目录作为候选，并只加载其 `{folderName}.dll`；目录名 SHALL 是单一文件名，不得为空、含路径分隔符、导航段或指向根目录外。宿主 SHALL 不要求 manifest、hash、依赖声明、签名或安全授权。候选 assembly 中 SHALL 恰好有一个可实例化的 `IRoutinePackage`；候选任一环节失败时，宿主 SHALL 撤掉该候选产生的全部东西（ALC、翻译表、命令/IPC handler、registry 单元、UI session），SHALL NOT 留下任何半成品；该目录在本次快照中不存在。宿主 SHALL NOT 保留该目录的旧加载。

#### Scenario: 候选目录试图越界
- **WHEN** 候选名称包含导航段或其入口 DLL 解析到 ACR 根目录外
- **THEN** 宿主拒绝该候选且不加载任何程序集

#### Scenario: 合法本地 DLL 没有 manifest
- **WHEN** 目录和 DLL 命名符合固定约定且 DLL 不包含 manifest
- **THEN** 宿主仍按 entry 和定义校验准备候选

### Requirement: Rotation freeze validates cross-references
`Rotation.Freeze()` SHALL reject the complete candidate when any declared reference does not resolve to an already-declared set: every `PlanBinding.Request.PlanKey` SHALL reference a declared plan; every `RotationHotkey.Binding.Name` SHALL reference a declared Plan binding, Command, or PriorityRequestTemplate. A failed cross-reference SHALL throw `InvalidOperationException`, mapped by the loader to `PackageResultReason.InvalidDefinition` with full directory rollback.

外部 timeline 的 action 目标引用 SHALL NOT 在 freeze 期校验——`NamedPlanRequestAction`、`NamedCommandInvocationAction`、`SettingMutationAction`、`TimelineVariableMutationAction` 与 `HotkeyInvocationAction` 的目标在 timeline 从磁盘加载时对照当前 rotation 声明的词表校验，任一未命中使该次加载被拒绝且不发布该 timeline。

#### Scenario: Hotkey references an undeclared binding
- **WHEN** a rotation declares a hotkey whose `Binding.Name` is `"start.opener.3g100"` but no Plan binding with that name exists
- **THEN** freeze throws and the candidate rolls back, instead of the hotkey silently never dispatching at runtime

#### Scenario: Timeline references an undeclared mutation
- **WHEN** 外部 timeline JSON 的 `SettingMutationAction` 用了未声明的 mutation key
- **THEN** rotation 本身 freeze 通过；该 timeline 在加载期被拒绝，而不是让 freeze 抛异常

### Requirement: Package ABI major version is diagnostics only
The Contracts assembly SHALL 声明一对 ABI 主/次版本号（`CombatRoutineContracts.AbiMajor` / `CombatRoutineContracts.AbiMinor`）。主版本 +1 的含义是「旧作者代码不改就编不过」（契约发生了源码级破坏），兼容性由共享源码、编译期和测试保证。版本号的具体数值 SHALL 只在 `docs/combat-routine-release-baseline.md` 写死，本规格 SHALL NOT 复述数字。包通过 assembly-level 的 `[CombatRoutinePackage]` attribute 声明自己的 ABI 版本。宿主 SHALL 只把候选声明的版本写进日志诊断（`CoreLogger.Warning`），SHALL NOT 以 ABI 主版本不符为由拒绝加载——ACR 是同仓库、同发布流程的受信任内部 DLL；SHALL NOT 尝试 partial loading 或 compatibility shim。

#### Scenario: A package declares an older ABI
- **WHEN** 包声明的 ABI 版本对宿主当前版本不受支持（主版本不同，或次版本高于宿主）
- **THEN** 宿主记一条 `CoreLogger.Warning` 并继续加载，不拒绝候选、不做 shim

#### Scenario: ABI version matches
- **WHEN** 包声明的 ABI 版本与宿主当前版本一致
- **THEN** no ABI diagnostic is produced and loading proceeds normally
