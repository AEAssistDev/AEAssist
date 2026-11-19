# AEAssist4.HostTestKit — 跨半公开的测试面

宿主编译产物之一，随宿主构建输出，宿主测试与 ACR 测试都通过它访问宿主的测试支撑。这里的类型一律 `public`：本工程存在的意义就是替代 `InternalsVisibleTo`，让 ACR 半边只拿 DLL 也能构造无头宿主。

## 目录

- 根 `Harness/` — `HeadlessCombatHarness`、`HarnessExecutionHost`、`HarnessRotation`、`CombatRoutineServiceFixture`：起 Core 容器、铺 rotation、推进帧、回答动作确认。
- 根 `Fixtures/` — `DispatchProxyStub`、`RecordingDispatcher`、`RecordingInput`、`RecordingPluginLog`、`SchedulerDoubles`、`SchedulerRotations`、`SchedulerScaffold`、`StubLocalization`、`TemporaryDirectory`、`IlReferenceScan`。

## 不变量

1. 不引用 ACR 工程；`SyntheticBardParse` 这类依赖 BardAI/Trainer 的夹具留在 ACR 测试工程，不在这里。
2. 成员公开是契约：改名或改签名等于改 ACR 侧的编译面，改完两侧都要重建。
3. `IlReferenceScan` 是纯反射工具（`CalledMethods` / `StringLiterals`），宿主 Ui 测试与 ACR Planning 测试共用。

## 验证

```powershell
dotnet build test/AEAssist4.HostTestKit/AEAssist4.HostTestKit.csproj -c Debug -p:Platform=x64
```
