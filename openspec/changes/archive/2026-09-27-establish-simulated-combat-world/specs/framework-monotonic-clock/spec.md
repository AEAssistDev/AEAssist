## MODIFIED Requirements

### Requirement: 帧时间轴内一律用帧携带的时间戳

调度链（scheduler / plan / attempt / priority / 作者回调）的全部时间戳 SHALL 取自当前帧的 `CombatFrameHeader.SampledAtMs`；帧外入口（暂停、停止、卸载、命名命令）SHALL 用 `LastFrame.Header.SampledAtMs`。该链 SHALL NOT 注入 `IClock`、也 SHALL NOT 自行取时钟——两次取时钟的微小偏移会让同一帧产生两个时间戳，而与真实时钟混用会让计划步骤预算的差值跨时基。

每个环境 SHALL 恰好有一个帧时间戳生产点：线上是 `MemApiCombatFrameSnapshotSource`，模拟下是模拟战斗世界（见 `combat-simulation-world`）。两者 SHALL 都从注入的 `IClock` 取基准，使整条链路的时间轴是"该环境启动起"——模拟环境里那个 `IClock` 是虚拟时钟。帧时间戳 SHALL 只在环境整体重载时归零；ACR 热重载 SHALL NOT 影响它（`IClock` 是该环境的单例，不在包的 ALC 里）。

#### Scenario: 暂停与恢复不引入第二个时钟

- **WHEN** 一次 plan 步骤执行期间发生暂停再恢复
- **THEN** 该步预算基准仍落在帧时间轴上，投影出的步骤用尽时刻与当前帧时间同量级；若有人把另一个时钟灌进基准，投影值会落到另一个数量级上，这条 SHALL 被测试拦住

#### Scenario: 同一帧内的两个时间戳一致

- **WHEN** 宿主在同一帧内多次需要"现在"
- **THEN** 它们都取自该帧的 `SampledAtMs`，不出现同一帧两个不同的时间值

#### Scenario: 模拟环境下的时间戳也来自同一个时钟

- **WHEN** 模拟器在虚拟时钟上推进一帧
- **THEN** 该帧的 `Header.SampledAtMs` 与模拟世界读到的 `IClock.ElapsedMs` 是同一个值，且在两次推进之间保持不变
