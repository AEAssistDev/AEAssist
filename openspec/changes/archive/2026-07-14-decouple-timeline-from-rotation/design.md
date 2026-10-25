## Context

当前 `BardTimeline.cs` 硬编码在 ACR 内部，内容是通用战斗逻辑（Soul Voice≥80 开爆发等），不是 Boss 战时间轴。真正的 Boss timeline 应为外部数据。timeline 也缺少 hotkey 触发能力和批量 action 封装。

Timeline spec 已有完善的 AST/condition/action 体系，核心问题是：
1. Timeline 数据嵌在 Rotation 代码声明中，无法按 encounter 外部加载
2. 无法触发已声明的 hotkey binding（只有 plan/command/mutation/variable）
3. Demo 中 timeline 和通用 resolver 逻辑混在一起

## Goals / Non-Goals

**Goals:**
- Timeline 可作为外部数据按 territory 加载
- Timeline 可触发 hotkey binding
- 一个 trigger 可携带多个 action（批量设置 QT + 触发 plan + hotkey）
- Demo 通用逻辑与 boss-specific timeline 清晰分离

**Non-Goals:**
- 不设计 timeline 可视化编辑器（后续独立 change）
- 不引入 timeline 的持久化存储（variable 持久化已有）
- 不在本 change 中实现全部 Boss 的 timeline 数据（只做框架 + 示例）
- 不引入新的 condition 类型（现有 condition AST 足够）

## Decisions

### Decision 1: 外部 Timeline JSON 格式与加载管线

```
Timelines/
├── default/                    ← 无 territory 匹配时的兜底
│   └── bard.json
├── 1122/                       ← territoryId = 1122 (示例)
│   └── bard.json
└── ...
```

JSON schema 映射到已有的 `TimelinePublicationV1` 纯值结构。宿主在进入 territory 时：
1. 查找 `Timelines/{territoryId}/{rotationId}.json`
2. 回退到 `Timelines/default/{rotationId}.json`
3. 反序列化为 `TimelinePublicationV1`
4. 校验所有 action 引用命中当前 Rotation 声明的词表（mutation key、plan binding、command、hotkey）
5. Publish 到 `TimelineRuntime`

**备选方案（拒绝）**：timeline 仍嵌在 ACR 代码中但分方法组织——ACR 不应了解具体 Boss 战数据，Boss timeline 是用户/社区维护的数据。

### Decision 2: 新增 `HotkeyInvocationActionV1`

```csharp
public sealed record HotkeyInvocationActionV1(string HotkeyKey) : TimelineTriggerActionV1;
```

freeze 期校验 `HotkeyKey` 命中 `RotationUi.Hotkeys` 已声明集合。执行时走与物理热键相同的 dispatch 路径（`BindingDispatcher`），但不检查 hotkey 的 conditions/enable 状态——timeline 触发视为强制执行。

### Decision 3: trigger Actions 列表已支持批量，提供代码 builder

`TimelineTriggerV1.Actions` 本身是 `IReadOnlyList<TimelineTriggerActionV1>`，已支持多个 action。代码侧提供 fluent builder：

```csharp
TimelineBuilder.Trigger(
    id: 10,
    condition: new TimelineEncounterConditionV1(...),
    actions: [
        Setting("burst.on"),
        Setting("songs.on"),
        Plan("start.opener.3g100"),
        Hotkey("hotkey.potion")
    ]
)
```

### Decision 4: Demo timeline 拆分原则

| 留在 Rotation 代码 | 移到外部 timeline |
|---|---|
| "Soul Voice≥80 → 开爆发"（通用循环逻辑，应移入 resolver setting 而非 timeline） | "倒计时 15s → 开爆发+药+opener"（boss 战时间点） |
| "无歌 → 恢复 sequence"（通用，已在 resolver） | "Boss 读条 XXX → 减伤 plan"（boss 专属） |

Demo 的 `BardTimeline.cs` 中通用 trigger（Soul Voice、无歌恢复等）应移除——这些逻辑属于 resolver 的 setting 联动，不应由 timeline 驱动。仅保留 boss-neutral 的倒计时/encounter 示例 trigger，或完全清空由外部 JSON 接管。

## Risks / Trade-offs

- **[风险] 外部 JSON 引用漂移** → 缓解：加载期校验所有引用命中词表，未命中则拒绝并回退 default
- **[风险] HotkeyInvocationActionV1 绕过 conditions** → 设计意图：timeline 是脚本化触发，conditions 是交互热键的 UX 约束；timeline 中需要 force 触发
- **[风险] 外部 JSON 格式演化** → 缓解：JSON 内含 schema version 字段，宿主按版本选择解析路径
