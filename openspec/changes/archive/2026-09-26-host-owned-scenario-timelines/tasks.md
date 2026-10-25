## 1. 加载器：找候选与加载分开

- [x] 1.1 `EncounterTimelineLoader.FindCandidates(configDirectory, territoryId, rotationId)`：扫 `Timelines/{territoryId}/`（缺则 `default/`），只读顶层 `schemaVersion` 与 `acrId`（不解析条件与动作——候选可能多份，没必要为"列出"付整份解析的钱），按显示名排序返回 `TimelineCandidate`。
- [x] 1.2 `Load(filePath, sessionKey, 五个声明名单)` 改成收已解析好的路径，不再自己拼目录。
- [x] 1.3 新增 `TimelineCandidate(FilePath, AcrId, Name)`。
- [x] 1.4 `TryReadIdentity` 读不出来的文件静默跳过（列候选时逐条告警会刷屏），真正加载时才给诊断。

## 2. JSON：v2 + 必填 acrId

- [x] 2.1 `TimelineJsonReader.SupportedSchemaVersion = 2`；`Parse` 硬要求该版本且顶层 `acrId` 非空。
- [x] 2.2 `schemaVersion` 缺省从 1 改成 0——缺了就该按"不支持"拒掉，而不是默默当 v1 处理。

## 3. 挑选与用户临时选择

- [x] 3.1 `CombatRoutineService` 持有 `_timelineCandidates` / `_timelineOverride` / `_appliedTimelineOverride` / `_activeTimelineName`；`_pluginConfigDirectory` 由 `IDalamudPluginInterface.GetPluginConfigDirectory()` 得来。
- [x] 3.2 `ResolveActiveTimeline` 拆成"找候选 → 挑一份 → 加载"；`PickTimelineCandidate` 实现"用户选过就用他选的，否则取排序最前的"。
- [x] 3.3 `needReload` 加上 `_appliedTimelineOverride != _timelineOverride`，用户换一份下一帧就重载。
- [x] 3.4 换 rotation 时清空候选、生效项与临时选择。
- [x] 3.5 `ICombatRoutineService` 加 `TimelineCandidates` / `ActiveTimelineName` / `SelectTimeline`（带默认实现，测试替身不用改）。
- [x] 3.6 `CombatRoutineModule.DrawTimelineSelector`：只有多份候选时才显示下拉；两个新 loc key（`combat.timeline_current` / `combat.timeline_select`）。

## 4. 顺带修掉的三处静默

- [x] 4.1 非 `Loaded` 的结局打 `CoreLogger.Warning`（结局 + 诊断 + 文件路径）。
- [x] 4.2 `TimelineRuntime.Publish` 的返回值不再丢弃，被拒时记一条警告。
- [x] 4.3 `action` 条件引用的 catalog 键纳入加载期校验，递归走完 `not`/`all`/`any` 整棵树。

## 5. ACR 侧

- [x] 5.1 删除 `src/AEAssist.ACR.Demo/Timelines/`（含 `default/demo.bard.json`）与 csproj 里的 `None Include`；csproj 留一段注释说明数据去哪儿了。
- [x] 5.2 `AEAssist.ACR.Demo/AGENTS.md` 的文件清单与约定 10 改写：ACR 不放也不读时间轴，只注册可被拉动的把手。

## 6. 测试

- [x] 6.1 `EncounterTimelineLoaderTests` 整体重写为 16 条：场景目录/回退、acrId 过滤、文件名无关、同场景多候选按名排序、无候选、加载与解析、非法 JSON、四类引用校验失败（含新增的 action 条件）、三种 action 全通过、缺 `acrId` 与旧 schema 被拒。
- [x] 6.2 删除 `DemoPackageTimelineFileMatchesItsRotationId`——它守的"文件名必须等于 rotation id"这条约定已经不存在了。

## 7. 已知未修（单列）

- [ ] 7.1 `Encounter`/`Phase` 作用域没有可用的身份：`CombatRoutineService` 传的 identities 里两者恒为 0，JSON 里声明的 `scope.identity` 是任意值，`InvalidateScopes` 每帧清状态 → 该作用域的 trigger 退化成"条件为真期间每帧触发"。修它要先定四种 scope 的身份语义（牵动 `InvalidateScopes`/`Commit`/`InvalidateVariableScopes` 与读取侧默认值），单独立项。
