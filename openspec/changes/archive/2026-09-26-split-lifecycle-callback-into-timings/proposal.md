## Why

ACR 的生命周期回调在契约上是"一个 delegate + 一个四值枚举"：

```csharp
public enum LifecycleEventKind : byte { Enter, Reset, Exit, Update }
public readonly record struct LifecycleEvent(LifecycleEventKind Kind, long Epoch);
public delegate void LifecycleCallback(LifecycleEvent lifecycleEvent, ICombatFrame? frame, ILifecycleContext context);
Rotation.Lifecycle(LifecycleCallback)   // 单个槽位，四个时机共用一个 handler
```

这个形状没有换到任何东西，三条证据：

1. **`LifecycleEvent.Epoch` 是死字段。** 非 Update 的三个时机硬编码 0（`PackageRotationProxy` 传 `new LifecycleEvent(eventKind, 0)`），Update 传的就是 `context.ExecutionEpoch`——同一个变量。作者从事件里能读到的信息只有 `Kind`。
2. **`ICombatFrame?` 可空是枚举逼出来的。** 三个非 Update 时机传 `null` 帧，于是每个作者都要写 `frame is { } current` 这类防御（Demo 的 `BardLifecycle.OnLifecycle` 就是）。
3. **宿主内部面本来就是分开的方法。** `IRotationCallbackHost` 上是 `OnEnter()` / `OnExit()` / `OnUpdate(frame, epoch)`，没有枚举。链路成了"方法 → 编码成枚举 → 过 ABI → 解码回方法"，枚举只活在中间那一层，两边都不用它。

同一个改动里收掉 `Reset`：它全仓只有一个调用点（`CombatScheduler.Stop`），且永远紧跟 `OnExit`；`Restart` 只调 `Enter`；Demo 对两者的处理写的是同一句 `state.Reset()`。作者今天观察不到"只有 Reset 没有 Exit"。

### 为什么不用"接口 + 默认实现"

把回调改成作者实现一个带默认方法的接口，看似能省掉"以后新增时机要改多处"的成本，但在这套宿主里做不到：`PackageInvocationRegistry.Register(owner, kind, Delegate callback)` 存的是 `Delegate`，`Invoke` 收 `Func<Delegate, T>`。作者实现的接口实例不是 `Delegate`，要放进去就得把 registry 的存储类型改成 `object`——而它是 lease / drain / 异常隔离的边界（类头列了四个与真实崩溃场景一一对应的非安全职责）。另外 `combat-routine-fluent-rotation` 已经写死"加未来可选能力 SHALL NOT 要求 ACR 状态类实现新接口成员"。

三个独立 delegate 槽位天然适配现有 registry：注册表一行不用改，未来加时机就是加一个 builder 方法 + 一个 cell。

## What Changes

### 契约：三个按时机的链式方法（ABI 11 → 12）

删除 `LifecycleEventKind`、`LifecycleEvent`、`LifecycleCallback`，换成两个签名诚实的 delegate：

- `LifecycleNoticeCallback(ILifecycleContext)` —— Enter / Exit 共用。这两个时机没有帧，通知期的 `ExecutionEpoch` 固定为 0。
- `LifecycleUpdateCallback(ICombatFrame, ILifecycleContext)` —— Update 专用，帧必非空。

`Rotation.Lifecycle(callback)` 换成三个各自 `SetOnce` 的链式方法 `OnEnter` / `OnExit` / `OnUpdate`。三者互相独立：只挂 `OnUpdate`、不挂其余两个是合法的。

### 宿主：一个 lifecycle cell 拆成三个

`PackageCallbackMap.Lifecycle` 拆成 `Enter` / `Exit` / `Update` 三个 cell，各自用对应的 `PackageCallbackKind` 注册（该枚举里删掉已半死的 `Lifecycle` 与 `Reset`，新增 `Update`）。`PackageRotationProxy` 的 `InvokeLifecycle(eventKind)` 换成参数化的 `InvokeNotice(id, kind, key)`。

**诊断身份逐字不变**：Enter/Exit 继续用 `InvocationKind.Lifecycle` + key `"Enter"` / `"Exit"`，Update 继续用 `InvocationKind.Update` + key `"update"`。这几个 key 现在必须是硬编码字面量（原来由 `eventKind.ToString()` 派生），所以新增测试钉住它们。

### 收掉 Reset

`IRotationCallbackHost.OnReset()` 删除，`CombatScheduler.Stop` 不再投递它。`Stop` 的投递序列变成 `revoke → Cancelled → Exit`，Exit 仍是最后一个。

### 关闭窗口的放行收窄

`PackageInvocationRegistry.TryAcquire` 的 `AllowExit` 例外从 `kind == PackageCallbackKind.Lifecycle` 收窄成 `kind == PackageCallbackKind.Exit`。今天三个时机共用一个 cell 与一个 kind，所以关闭窗口里放行的是"整类 lifecycle"——一次杂散的 `OnUpdate` 也会被放行。拆 cell 之后只有 Exit 这一类能过。类头的"四个非安全职责"第 4 条本来就写着"Exit-only 例外"，这次是让代码对上自己的注释。

### 行为变化清单

| # | 变化 | 有没有网 |
|---|---|---|
| 1 | `Reset` 不再投递（Stop/disable 时少一次回调） | `CombatSchedulerTests` 的顺序钉子改成 `Enter, Submitted, Cancelled, Exit, Enter` |
| 2 | 关闭窗口只放行 Exit，Enter/Update 被拒 | `PackageSessionTests` 的 cleanup 测试扩展成三类一起断言 |
| 3 | 注册表诊断串后缀从 `Lifecycle` 变成 `Enter`/`Exit`/`Update` | 无（只有字符串） |
| 4 | `SetOnce` 异常文案从 `Lifecycle is already configured.` 变成 `OnExit is ...` | 无（只有字符串） |
| 5 | Enter/Exit/Update 的 `InvocationIdentity` **不变**；`"Reset"` 身份消失 | 新增 `LifecycleCallbackTests` 钉住 |
| 6 | 每个 rotation 的 registry cell 数 1 → 最多 3 | 只在 0 处有断言 |
| 7 | 接线 bug 兜底变强：把 Update 的 id 喂给 Exit 路径会被 `cell.Kind != kind` 拒 | 无 |
| 8 | 作者可以逐时机选择挂载（以前一个 handler 收全部四类） | 这就是 ABI 破坏本身 |

### 顺带修掉的既有规格/实现不一致

`combat-routine-rotation-loading` 的 fault 矩阵写着 `BattleUpdate fault SHALL 跳过本帧并禁用该 callback 至 reload`，但实现不是这样：`PackageRotationProxy.OnUpdate` 只在 `SettingAccessException` 时把该 rotation 标成 Faulted，普通回调异常只记诊断、每帧继续尝试（该文件的注释明写"不因异常停用"），`CombatSchedulerTests` 也断言抛两次之后仍然调了两次。按仓规"文档与代码不一致时以代码为准"，在同一次 delta 里把规格改成与实现一致，顺带把陈旧的名字 `BattleUpdate` 统一成 `Update`。
