## REMOVED Requirements

### Requirement: Utility capabilities are fixed and allowlisted
**原因**：这条 requirement 描述的 Potion / Item 代发路径从未真正工作过，且已被更好的机制取代。

- `RequestPotion` / `RequestItem` 把物品 id 从宿主配置的 allowlist 字典里查出来后，合成 `host.utility.{id}` 当作 ActionKey。而提交期的 `Freeze` 是按 ActionKey 在 `frame.ActionStates` 里查 `ResolvedId` 的——这个合成键永远不在任何 catalog 里，因此**必然返回 `ActionUnavailable`**。
- 全仓没有任何地方往 `Configuration.CombatRoutine.PotionAllowlist` / `ItemAllowlist` 里写，`RequestPotion` / `RequestItem` 在生产代码里也零调用者。
- 药水现在由作者在 catalog 里声明一个 `CanonicalId == 0` 的 `Potion` 条目、宿主按玩家职业与用户偏好解析物品 id 来实现（见 `combat-routine-action-catalog`）。这条路径走的是普通 catalog 条目与普通调度，不需要第二套 utility 通道。

**迁移**：药水改成 catalog 条目 + `IntentBuild.Potion`；物品走普通 `ActionKind.Item` catalog 条目。`ICombatRoutineService.RequestSprint` 保留（宿主 UI 在用），`UtilityKind` 只留 `Sprint`。

### Requirement: Controlled utilities use normal attempts
**原因**：同上——它约束的是已被删除的 Potion / Item utility 通道。Sprint 仍受既有调度约束，无需单独条文。

**迁移**：Sprint 的提交继续走 `CombatScheduler` 的普通路径与同一套 live validation。

## MODIFIED Requirements

### Requirement: Countdown action is a Plan step
倒计时动作 SHALL 由显式 Plan 的 Wait/Execute step 表达。Utility API SHALL NOT 预插入或排队 offset action。**作者侧的爆发药同样 SHALL 表达为一个普通 Plan step（引用自己的 catalog key），而不是走宿主代发的 utility 通道**。

#### Scenario: 倒计时达到阈值
- **WHEN** Wait 条件首次满足
- **THEN** Plan 推进到对应 utility Execute step

#### Scenario: 起手序列里插一瓶药
- **WHEN** 起手 plan 在某个 GCD 之后排一步吃药
- **THEN** 该 step 引用作者自己的 potion catalog key，实际物品由宿主按用户配置解析，plan 不携带物品 id
