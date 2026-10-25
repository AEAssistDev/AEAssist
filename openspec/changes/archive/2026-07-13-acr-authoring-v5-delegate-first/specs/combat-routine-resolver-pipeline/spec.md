# combat-routine-resolver-pipeline Delta Specification

## MODIFIED Requirements

### Requirement: RotationSession owns ordered resolver lanes
Active RotationSession SHALL transactionally 注册有序 Always、GCD、oGCD lane，lane 顺序固定为 `[Always, Gcd, Ogcd]`。同一 lane 内的 resolver SHALL 严格按声明顺序调用，且声明顺序是其唯一排序键（SHALL NOT 存在显式 numeric priority 字段，也 SHALL NOT 需要 tie-break）；重复 key SHALL 原子拒绝 candidate publication。每个 resolver 声明 SHALL 在注册时绑定非空 `ResolverCallback`；宿主 SHALL 按 key 查表直接调用该 handler，作者侧 SHALL NOT 再按 `context.Invocation.Key` 写字符串 switch 分派。`context.Invocation.Key` 在 handler 调用内恒等于其注册 key。

#### Scenario: Candidate 包含重复 resolver key
- **WHEN** registration commit 发现重复 key
- **THEN** commit 失败且 previous directory 保持 active

#### Scenario: Author removes the dispatch switch
- **WHEN** a v4 rotation used one `Resolve()` method with a `switch (context.Invocation.Key)` over twelve keys
- **THEN** the v5 migration registers twelve separate `.Resolver(key, lane, handler)` declarations in the intended call order (no numeric priority) and the `Resolve()` switch is deleted

## ADDED Requirements

### Requirement: Resolver handlers are bound at registration
A resolver declaration SHALL be rejected at freeze when its bound `ResolverCallback` is null. The host SHALL dispatch by looking up the handler for `context.Invocation.Key`; it SHALL NOT fall back to a shared switch callback. A handler that returns `NoDecision` forever because its key was silently unbound SHALL be impossible under v5.

#### Scenario: Handler present for every declared key
- **WHEN** the host freezes a rotation whose resolver declarations each carry a non-null handler
- **THEN** every declared key is dispatchable and no key can produce a silent permanent `NoDecision`
