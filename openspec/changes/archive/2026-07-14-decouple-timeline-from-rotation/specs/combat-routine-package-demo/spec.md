## ADDED Requirements

### Requirement: Demo Timeline 与通用循环逻辑分离
Demo SHALL NOT 在 `BardTimeline.cs` 中声明通用循环行为（如"Soul Voice≥80 → 开爆发"、"无歌 → 恢复 sequence"），因为这些属于 resolver/lifecycle 层的通用决策逻辑。Demo 的 rotation-embedded timeline（`BardTimeline.Create()`）SHALL 只保留 boss-neutral 的 encounter 级 trigger（如倒计时触发 opener、encounter 状态联动）或为空。通用循环联动逻辑 SHALL 移入 resolver 的 setting 读取路径或 lifecycle callback。

#### Scenario: Soul Voice 联动不再由 timeline 驱动
- **WHEN** reviewer 检查 BardTimeline 源码
- **THEN** 不存在 `TimelineBardGaugeConditionV1(SoulVoice, ...)` → `SettingMutationActionV1(burst.on)` 这类通用循环 trigger；burst 开关由 resolver 根据 settings 直接读取

### Requirement: Demo 提供外部 Timeline 示例
Demo SHALL 在 `Timelines/default/bard.json` 提供至少一个外部 timeline 示例文件，展示 boss-neutral 的倒计时 opener 触发与 encounter 进入时的 QT 批量设置。示例 SHALL 通过宿主加载管线的词表交叉校验。

#### Scenario: 外部 timeline 示例可加载
- **WHEN** 宿主加载 `Timelines/default/bard.json`
- **THEN** 所有 trigger action 引用命中 Demo Rotation 声明的 mutation/plan/command/hotkey，加载成功并 publish 到 TimelineRuntime
