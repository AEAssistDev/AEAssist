## MODIFIED Requirements

### Requirement: Author guide covers the four core diagram groups
`docs/acr-guide.html` SHALL include exactly four Mermaid diagram groups: (1) per-frame timing and callback pipeline showing `IFramework.Update → CombatRoutineFrameCoordinator → CombatScheduler` decision order (observe → correlate → expire → window → plan → priority → resolver → submit → deliver); (2) the full Plan 状态机——`PlanState` 的 `Idle`/`Active`/`Completed`/`Aborted`/`Cancelled`，加一次激活内的逐 step 迁移 `PlanTransitionKind`（`Waited` → `ExecuteSelected` → `AttemptBound` → `Confirmed`/`Retry`/`Skipped`/`Interrupted`）; (3) Settings/Hotkey/Timeline data flow (`RotationUi` declaration → `AtomicJsonStore` persistence → `PublishFrame` → callback 里的 typed reader（`ReadBool`/`ReadOption`/...）cycle, plus hotkey priority evaluation and timeline trigger→mutation flow); (4) target-freeze and execution-event loop (`ActionIntent → ActionTargetResolver.Resolve → IMemApiAction.TryUseAction → CombatEvent → Correlate → ExecutionEvent`). Each diagram SHALL be accompanied by a short Simplified-Chinese prose explanation.

#### Scenario: Reader follows the execution loop
- **WHEN** a reader opens the target-freeze and execution-event section
- **THEN** a Mermaid sequence diagram shows the full intent→freeze→request→event→correlate→deliver loop before the prose explanation

### Requirement: Author guide examples use the v5 delegate-first API
Every code example in `docs/acr-guide.html` SHALL use the v5 `Rotation.Create()` delegate-first builder API with per-declaration handlers (`.Resolver(lane, name, handler)` 按声明顺序注册、同一 lane 内声明顺序即优先级、没有 numeric priority；`.Command(handler)`；per-plan `PlanStepCallback`)。The guide SHALL NOT contain any resolver/command string-switch example. A "from zero to a runnable ACR" walkthrough SHALL cover package entry, action catalog, resolver, settings, plan, hotkey, timeline, and lifecycle in chapter order.

#### Scenario: Author copies a resolver example
- **WHEN** an author copies the resolver example from the guide
- **THEN** the pasted code registers each rule as `.Resolver(ResolverLane.Gcd, "iron-jaws", IronJawsRefreshDue)` with no numeric priority argument, and contains no `context.Invocation.Key` string switch
