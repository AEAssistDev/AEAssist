## Why

当前 ACR 代码和框架代码存在严重的可读性问题：超长三元表达式链、单行巨型方法（TimelineRuntime 第 75-108 行、RotationUiService 第 269-273 行）、通用 helper 困在 ACR 私有代码中（每个 ACR 都要重写 `Ready()`/`HasStatus()`/`RecentlyActive()` 等）。同时 `AuthoringHelpers` 命名过于抽象，应按模块拆分为简短描述性类型。

## What Changes

### 通用 Helper 重构与上移
- 将 `Authoring/AuthoringHelpers.cs` 按模块拆分为简短描述性文件：
  - `FrameQuery.cs`（`FrameQuery` 类）— 帧数据查询：`Action()`、`Status()` + **新增** `ActionReady()`、`HasStatus()`、`OwnedStatusRemaining()`、`RecentlyUsedAction()`、`HasAttackableTarget()`、`CountNearTarget()`、`TryCurrentEntity()`
  - `IntentBuild.cs`（`IntentBuild` 静态类）— intent 构造：`Gcd(key)`、`Ogcd(key, window, target)`、`Potion(key, window)`
  - `WeaveExt.cs` — weave 窗口扩展（`PreferWeave`）
  - `SettingsExt.cs` — 设置读取扩展（`Read<T>`）
  - `VirtualKeys.cs`（`VirtualKeys` 类）— 虚键码常量（原 `HotkeyKeys`）
- 将 Demo 中 100% 通用的 helper 移入 Contracts 的上述文件
- **BREAKING**（Contracts 公开 API）：`FrameFind` → `FrameQuery`，`HotkeyKeys` → `VirtualKeys`

### Resolver API 精简（移除手动 key）
- **BREAKING**: `Rotation.Resolver(string key, ...)` → `Rotation.Resolver(ResolverLane lane, ResolverCallback handler, ...)`，移除手动 string key 参数
- 宿主在注册时自动从 `handler.Method?.Name` 派生诊断名（如 `"GcdBurst"`）；lambda 回退为 `"{lane}#{ordinal}"`（如 `"Gcd#3"`）
- `ResolverRegistration.Key` 与 `InvocationIdentity.Key` 保留在 ABI 中（自动填充），仅用于诊断/日志，不影响 API
- `Rotation.Command(string name, ...)` 同理移除手动 name 参数

### 可读性重构
- `TimelineRuntime.cs` 第 75-108 行全部展开为正常多行格式
- `RotationUiService.cs` 第 269-273 行巨型验证表达式拆分为命名校验方法
- `BardResolvers.cs` 超长三元链改为 early-return + if-block；超长条件行提取命名谓词
- 所有框架单行巨型方法统一为可读的多行格式

### 文件组织约定
- Demo 的 resolver 按域拆分为多个文件（不再全挤在 `BardResolvers.cs`），如按 lane（`GcdResolvers.cs` / `OgcdResolvers.cs`）或按功能（`BurstResolvers.cs` / `DotResolvers.cs` / `SongResolvers.cs`）
- 配置/Schema 类文件之外，单个 `.cs` 文件 SHALL NOT 超过 500 行

## Capabilities

### New Capabilities

（无新增 capability）

### Modified Capabilities
- `combat-routine-authoring-helpers`: 重构命名（`FrameFind`→`FrameQuery`、`HotkeyKeys`→`VirtualKeys`）；新增通用 helper（`ActionReady`、`HasStatus`、`RecentlyUsedAction`、`HasAttackableTarget`、`CountNearTarget`、`IntentBuild`）
- `combat-routine-fluent-rotation`: Resolver/Command 注册移除手动 string key，改为自动派生诊断名
- `combat-routine-package-demo`: Demo 使用共享 helper 替代私有重复实现；resolver 代码可读性重构；resolver 按域拆分多文件；单文件 ≤500 行约定

## Impact

- **Contracts** (`src/AEAssist4.CombatRoutine.Contracts/Authoring/`): 删除 `AuthoringHelpers.cs`，新建 `FrameQuery.cs` / `IntentBuild.cs` / `WeaveExt.cs` / `SettingsExt.cs` / `VirtualKeys.cs`；`Rotation.Resolver()` / `Rotation.Command()` 签名变更（移除 key/name 参数）
- **Core CombatRoutine Module** (`src/AEAssist4/Modules/CombatRoutine/`): `TimelineRuntime.cs`、`RotationUiService.cs` 可读性重构（纯格式化，不改逻辑）；resolver/command 诊断名自动派生逻辑
- **Demo ACR** (`src/AEAssist.ACR.Demo/Bard/`): `BardResolvers.cs` 拆分为多文件；引用共享 helper + 消除超长三元链；`BardTargeting.cs` 移入共享 helper
- **Tests**: 更新所有引用旧类名（`FrameFind`→`FrameQuery`、`HotkeyKeys`→`VirtualKeys`）与旧 Resolver/Command 签名的测试
- **ABI 版本**: 次版本 +1（公开 helper 类名变更 + Resolver API 签名变更）
