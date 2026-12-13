using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.ImGuiEx.Automation;

namespace AEAssist4.Simulator.Automation.Suites;

// 套件 2：验证 CombatRoutine 主模块顶部三态胶囊控制栏、ACR 选择下拉框、三页签切换（概览/仓库/开发者）及调度政策控件。
internal sealed class CombatRoutineMainPanelSuite : IUiTestSuite
{
    private const string MainWin = "AEAssist4##MainWindow";

    public string Key => "combat";
    public string Title => "CombatRoutine Main Panel & State Bar";

    public void Run(UiTestSession session)
    {
        session.ArrangeWindow(MainWin, 40f, 20f, 920f, 860f);
        session.StepFrame(1);

        session.RecordStep("Select CombatRoutine module and switch to BardAI", () =>
        {
            session.Locate(MainWin, UiWidgetRole.Selectable, label: App.Loc("module.combat")).Click();

            session.Locate(MainWin, UiWidgetRole.Combo, label: App.Loc("combat.select_rotation")).Click();
            var options = session.Locate(role: UiWidgetRole.Selectable).InPopup();
            var available = session.Rotations.Snapshot.LoadedRotations
                .Where(r => r.SupportedJobs.Contains(JobId.Bard) && !r.Rotation.Faulted).ToArray();
            options.ExpectCount(available.Length);
            foreach (var rotation in available)
                options.WithIdEndsWith($"##{rotation.Key}").ExpectVisible();

            options.WithLabelContains("Bard").Click();

            var current = session.Rotations.Snapshot.CurrentRotation;
            Require(current is not null && string.Equals(current.FolderName, "BardAI", StringComparison.OrdinalIgnoreCase),
                $"Expected CurrentRotation BardAI, got '{current?.FolderName ?? "<null>"}'");
        });

        session.RecordStep("Cycle SegmentedStateBar Running -> Paused -> Stopped -> Running", () =>
        {
            var svc = session.CombatRoutine;

            session.Locate(MainWin, UiWidgetRole.StateSegment, idContains: "##state-pause").Click();
            Require(svc.IsEnabled && svc.IsPaused && !svc.IsStopped, "Expected Paused state");

            session.Locate(MainWin, UiWidgetRole.StateSegment, idContains: "##state-stop").Click();
            Require(!svc.IsEnabled && svc.IsStopped, "Expected Stopped state");

            session.Locate(MainWin, UiWidgetRole.StateSegment, idContains: "##state-run").Click();
            Require(svc.IsEnabled && !svc.IsPaused && !svc.IsStopped, "Expected Running state");
        });

        session.RecordStep("Interact with Overview policy controls and capture overview", () =>
        {
            session.Locate(MainWin, UiWidgetRole.Tab, idContains: "##combat-module-tabs-0").Click();

            var cr = session.Configuration.CombatRoutine;
            var tripleBefore = cr.AllowTripleWeave;
            session.Locate(MainWin, UiWidgetRole.Checkbox, label: App.Loc("combat.allow_triple_weave")).Click();
            Require(cr.AllowTripleWeave == !tripleBefore, "AllowTripleWeave did not flip");

            session.Locate(MainWin, UiWidgetRole.SliderFloat, label: App.Loc("combat.policy_weave_safety_ms")).SetSlider("120");
            session.CaptureWindow(MainWin, "07_combat_overview.png");
        });

        session.RecordStep("Inspect Repositories tab", () =>
        {
            session.Locate(MainWin, UiWidgetRole.Tab, idContains: "##combat-module-tabs-1").Click();
            session.Locate(MainWin, UiWidgetRole.Button, label: App.Loc("combat.repo_refresh_all")).ExpectVisible();
            session.CaptureWindow(MainWin, "08_combat_repositories.png");
        });

        session.RecordStep("Expand Developer tree nodes and capture developer tab", () =>
        {
            session.Locate(MainWin, UiWidgetRole.Tab, idContains: "##combat-module-tabs-2").Click();

            session.Locate(MainWin, UiWidgetRole.TreeNode, label: App.Loc("combat.dev_acr_info")).Click();
            session.Locate(MainWin, UiWidgetRole.TreeNode, label: App.Loc("combat.dev_runtime_state")).Click();
            session.Locate(MainWin, UiWidgetRole.Button, label: App.Loc("combat.enqueue_sprint")).ExpectVisible();

            session.CaptureWindow(MainWin, "09_combat_developer.png");

            // 切回概览页签以供后续套件使用
            session.Locate(MainWin, UiWidgetRole.Tab, idContains: "##combat-module-tabs-0").Click();
        });
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
