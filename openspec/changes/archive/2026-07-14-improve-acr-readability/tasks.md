## 1. Contracts: 拆分 AuthoringHelpers + 新增通用 helper

- [x] 1.1 新建 `Authoring/FrameQuery.cs`：`FrameQuery` static 类，迁移 `FrameFind.Action/Status`；新增 `ActionReady`、`ActionReadySoon`、`HasStatus`、`OwnedStatusRemaining`、`RecentlyUsedAction`、`HasAttackableTarget`、`CountNearTarget`、`TryCurrentEntity`
- [x] 1.2 新建 `Authoring/IntentBuild.cs`：`IntentBuild` static 类，提供 `Gcd(key)`、`Ogcd(key, window, target)`、`Potion(key, window)`
- [x] 1.3 新建 `Authoring/WeaveExt.cs`：迁移 `ExecutionWindowExtensions.PreferWeave`
- [x] 1.4 新建 `Authoring/SettingsExt.cs`：迁移 `SettingsSnapshotExtensions.Read<T>`
- [x] 1.5 新建 `Authoring/VirtualKeys.cs`：迁移 `HotkeyKeys` → 重命名为 `VirtualKeys`
- [x] 1.6 删除 `Authoring/AuthoringHelpers.cs`
- [x] 1.7 全局替换 `FrameFind` → `FrameQuery`（Contracts/Demo/Tests/Core）
- [x] 1.8 全局替换 `HotkeyKeys` → `VirtualKeys`（Contracts/Demo/Tests/Core）

## 2. Contracts: Resolver/Command 移除手动 key

- [x] 2.1 `Rotation.Resolver()` 签名变更：移除 `string key` 参数，改为 `Resolver(ResolverLane lane, ResolverCallback handler, ResolverExceptionPolicy policy = Continue)`
- [x] 2.2 `Rotation.Command()` 签名变更：移除 `string name` 参数，改为 `Command(NamedCommandCallback handler)`
- [x] 2.3 宿主侧 `Rotation.Freeze()` 新增诊断名自动派生：从 `handler.Method?.Name` 取，编译器生成名回退 `"{lane}#{ordinal}"`
- [x] 2.4 duplicate 检测从 key 去重改为 `(lane, handler)` 去重
- [x] 2.5 `ResolverRegistration.Key` / `InvocationIdentity.Key` 保留，值改为自动填充
- [x] 2.6 `AbiMinor` +1

## 3. Demo: 使用共享 helper + 可读性重构 + 文件拆分

- [x] 3.1 删除 `BardResolvers.cs`，按 lane 拆分为 `GcdResolvers.cs`（GCD lane resolvers）、`OgcdResolvers.cs`（oGCD lane resolvers）、`AlwaysResolvers.cs`（safety、plan-guard）、`BardResolverSetup.cs`（聚合 Register 调用）
- [x] 3.2 删除私有 `Ready/ReadySoon/HasSelfStatus/OwnedStatus/RecentlyActive/IsAoe`，替换为 `FrameQuery.*` 调用
- [x] 3.3 删除私有 `Gcd/Ogcd/Potion` intent builder，替换为 `IntentBuild.*`
- [x] 3.4 展开所有超长三元链为 early-return + if-block（逐方法处理每个 resolver）
- [x] 3.5 超长条件行（>3 谓词）提取命名局部变量或命名 helper
- [x] 3.6 `BardTargeting.cs`：删除全部内容（已上移到 `FrameQuery`）
- [x] 3.7 `BardRotationEntry.Create()`：更新 `rotation.Resolver(...)` 调用（移除 key 参数）
- [x] 3.8 验证每个 `.cs` 文件（除 config/schema）不超过 500 行
- [x] 3.9 更新 Demo `AGENTS.md`：helper 引用、文件拆分约定、500 行限制

## 4. Core: 框架代码可读性重构（纯格式化）

- [x] 4.1 `TimelineRuntime.cs` 第 75-108 行：`ReadFact`、`ActionFact`、`GaugeFact`、`StatusFact`、`EncounterFact`、`TargetFact`、`GeometryFact` 全部展开为正常多行格式
- [x] 4.2 `RotationUiService.cs` 第 269-273 行：巨型 `ValidateDefinition` 布尔表达式拆分为命名校验方法
- [x] 4.3 全局扫描 Contracts/Core 中其他超过 120 字符的单行方法，展开
- [x] 4.4 更新 `Rotation/RotationManager.cs` / `PackageRotationProxy.cs` 中 resolver/command 诊断名自动派生逻辑

## 5. 测试与验证

- [x] 5.1 新增 `FrameQueryTests`：覆盖 `ActionReady`、`HasStatus`、`OwnedStatusRemaining`、`RecentlyUsedAction`、`HasAttackableTarget`、`CountNearTarget`
- [x] 5.2 新增 `IntentBuildTests`：覆盖 `Gcd`、`Ogcd`、`Potion` 返回值字段
- [x] 5.3 新增 resolver 诊断名自动派生测试（named method → `Method.Name`，lambda → ordinal fallback）
- [x] 5.4 更新已有测试中所有 `FrameFind` → `FrameQuery`、`HotkeyKeys` → `VirtualKeys`、旧 Resolver/Command 签名的引用
- [x] 5.5 `dotnet build src/AEAssist4.CombatRoutine.Contracts && dotnet build src/AEAssist4 && dotnet build src/AEAssist.ACR.Demo`
- [x] 5.6 `dotnet test test/AEAssist4.CombatRoutine.Tests`
