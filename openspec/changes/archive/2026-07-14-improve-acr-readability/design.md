## Context

当前存在两类问题：（1）通用 helper（`Ready()`、`HasSelfStatus()`、`RecentlyActive()`、`HasAttackableCurrentTarget()` 等）困在 Demo 的私有代码中，每个 ACR 都要重写；（2）框架与 Demo 代码存在严重的可读性问题——`AuthoringHelpers.cs` 命名过于抽象，`TimelineRuntime.cs` 第 75-108 行全是单行巨型方法，`RotationUiService.cs` 第 269-273 行是巨型布尔验证表达式，`BardResolvers.cs` 大量超长三元链。

## Goals / Non-Goals

**Goals:**
- `AuthoringHelpers.cs` 按模块拆分为简短描述性文件与类型
- 通用 helper 上移到 Contracts，所有 ACR 共享
- 消除所有单行巨型方法与超长三元链

**Non-Goals:**
- 不改变任何运行时逻辑或 API 行为（纯重构 + 命名变更 + 新增 helper）
- 不重新设计 resolver/plan/timeline 架构（由 Change 1/2 负责）
- 不引入新的抽象层或架构模式

## Decisions

### Decision 1: 文件拆分与类型命名

删除 `Authoring/AuthoringHelpers.cs`，按模块拆分为：

| 新文件 | 类型 | 职责 | 来源 |
|---|---|---|---|
| `FrameQuery.cs` | `FrameQuery` (static) | 帧数据查询：`Action()`、`Status()` + **新增** `ActionReady()`、`HasStatus()`、`OwnedStatusRemaining()`、`RecentlyUsedAction()`、`HasAttackableTarget()`、`CountNearTarget()`、`TryCurrentEntity()` | 原 `FrameFind` + Demo `BardResolvers`/`BardTargeting` 私有 helper |
| `IntentBuild.cs` | `IntentBuild` (static) | ResolverResult 构造：`Gcd(key)`、`Ogcd(key, window, target)`、`Potion(key, window)` | Demo `BardResolvers` 私有 helper |
| `WeaveExt.cs` | `ExecutionWindowExtensions` | weave 偏好扩展 `PreferWeave()` | 原 `AuthoringHelpers` |
| `SettingsExt.cs` | `SettingsSnapshotExtensions` | 设置读取扩展 `Read<T>()` | 原 `AuthoringHelpers` |
| `VirtualKeys.cs` | `VirtualKeys` (static) | VK 常量（`VK_A`..`VK_Z`、`VK_0`..`VK_9`） | 原 `HotkeyKeys` |

**命名原则**：类型名=模块名=文件名，简短、自描述。不使用 `AuthoringHelpers` 这种泛化命名。

**BREAKING**（Contracts 公开 API）：`FrameFind` → `FrameQuery`，`HotkeyKeys` → `VirtualKeys`。旧名可通过 `[Obsolete]` alias 兼容一个版本。

### Decision 2: 新增通用 helper 规格

从 Demo 上移到 `FrameQuery` 的 helper（所有签名使用 `in CombatFrame`）：

```csharp
// 动作就绪：可用 + 解锁 + 可用 + 有 resolved id
public static bool ActionReady(in CombatFrame frame, ActionCatalogKey key)
// 即将就绪：解锁 + 冷却剩余 ≤ ms
public static bool ActionReadySoon(in CombatFrame frame, ActionCatalogKey key, long withinMs)
// 玩家自身有状态
public static bool HasStatus(in CombatFrame frame, uint statusId)
// 目标身上由玩家施加的状态剩余时间
public static long? OwnedStatusRemaining(in CombatFrame frame, ulong targetObjectId, params uint[] statusIds)
// 近期是否提交/确认过某动作
public static bool RecentlyUsedAction(in CombatFrame frame, ActionCatalogKey key, long windowMs)
// 当前目标可攻击
public static bool HasAttackableTarget(in CombatFrame frame)
// 当前目标周围敌对数量
public static int CountNearTarget(in CombatFrame frame, float radiusYalms)
// 获取当前目标实体
public static bool TryCurrentEntity(in CombatFrame frame, out EntitySnapshot entity)
```

`IntentBuild`（所有返回 `ResolverResult.Execute(...)`）：

```csharp
public static ResolverResult Gcd(ActionCatalogKey key)
public static ResolverResult Ogcd(ActionCatalogKey key, WindowPreference window, ActionTarget? target = null)
public static ResolverResult Potion(ActionCatalogKey key, WindowPreference window)
```

### Decision 3: 可读性重构规则

| 问题 | 规则 |
|---|---|
| 单行方法超过 120 字符 | 展开为正常多行 |
| 三元嵌套超过一层 | 改为 early-return + if-block |
| 单行 if 条件超过 3 个谓词 | 提取命名局部变量或命名 helper |
| 巨型布尔验证表达式 | 拆分为命名校验方法，每个返回 bool |
| switch 表达式塞在一行 | 每个 case 独占一行 |

### Decision 4: Resolver/Command 移除手动 key

当前 API：
```csharp
rotation.Resolver("gcd.burst", ResolverLane.Gcd, GcdBurst);
rotation.Command("reset-state", (_, ctx) => { ... });
```

string key 的唯一作用是诊断标识（日志/InvocationIdentity/duplicate 检测）。作者传的方法名本身已提供足够的调试信息——`GcdBurst` 比 `"gcd.burst"` 更直接。

**新 API**：
```csharp
rotation.Resolver(ResolverLane.Gcd, GcdBurst);
rotation.Command((_, ctx) => { ... });
```

**诊断名自动派生规则**：
1. 若 handler 的 `Method.Name` 是合法编译器生成名（非 `<>c__DisplayClass` / `<Register>b__` 之类），使用 `Method.Name`（如 `"GcdBurst"`）
2. 否则回退为 `"{lane}#{ordinal}"`（如 `"Gcd#3"`）

`ResolverRegistration.Key` 和 `InvocationIdentity.Key` 保留在 ABI 中，值由宿主自动填充。duplicate 检测改为按 `(lane, handler)` 去重。

**备选方案（拒绝）**：用 `[CallerMemberName]` 自动捕获——但 resolver 注册通常在一个 `Register()` 方法内批量调用，caller member name 全是 `"Register"`，无诊断价值。

### Decision 5: 文件组织与 500 行限制

Resolver 不再全挤在一个 `BardResolvers.cs` 中。按域拆分：
```
Bard/
├── GcdResolvers.cs     ← GCD lane 全部 resolver + GcdResolvers.Register(rotation)
├── OgcdResolvers.cs    ← oGCD lane 全部 resolver + OgcdResolvers.Register(rotation)
├── AlwaysResolvers.cs  ← Always lane（safety、plan-guard）
├── BardResolverSetup.cs ← 聚合调用，替代旧 BardResolvers.Register
```

每个 `.cs` 文件（配置/Schema 类文件除外）SHALL NOT 超过 **500 行**。此约定写入 Demo AGENTS.md 和 Contracts AGENTS.md。

## Risks / Trade-offs

- **[风险] 公开 API 重命名破坏已有 ACR** → 缓解：`FrameFind` 可加 `[Obsolete("Use FrameQuery")]` static alias 临时兼容
- **[风险] Resolver key 移除影响已有诊断管线** → 缓解：`ResolverRegistration.Key` 保留，自动填充；日志/InvocationIdentity 不变
- **[风险] 重构引入 bug** → 缓解：纯格式化重构不改逻辑；新增 helper 有单元测试覆盖；运行全部已有测试验证
