using AEAssist4.Config;
using AEAssist4.Framework.Automation;
using AEAssist4.Home;
using AEAssist4.ImGuiEx.Automation;

namespace AEAssist4.Simulator.Automation.Suites;

// 套件 1：全面验证 AEAssist4 主窗口左导航与所有宿主模块（Home / Actions / TargetSelector / Automation / OnlineData）及独立设置窗口 ConfigWindow。
internal sealed class MainWindowAndHostModulesSuite : IUiTestSuite
{
    private const string MainWin = "AEAssist4##MainWindow";
    private const string ConfigWin = "###ConfigWindow";

    public string Key => "host";
    public string Title => "MainWindow & Host Modules + ConfigWindow";

    public void Run(UiTestSession session)
    {
        session.ArrangeWindow(MainWin, 40f, 40f, 920f, 620f);
        session.ConfigWindow.IsOpen = false;
        session.StepFrame(2);

        session.RecordStep("HomeModule auth validation and unlock", () =>
        {
            var home = session.Modules.Modules.OfType<HomeModule>().Single();
            Require(home.State == AuthState.Unverified, "HomeModule should start Unverified");

            // 空密钥提交 -> 提示错误徽章
            session.Locate(MainWin, UiWidgetRole.Button, label: App.Loc("home.verify")).Click();
            session.Locate(MainWin, UiWidgetRole.Badge, label: App.Loc("home.err_empty_key")).ExpectVisible();

            // 错误密钥提交 -> 提示密钥错误
            session.Locate(MainWin, UiWidgetRole.TextInput, idContains: "##AuthKeyInput").Fill("wrong", pressEnter: false);
            session.Locate(MainWin, UiWidgetRole.Button, label: App.Loc("home.verify")).Click();
            session.Locate(MainWin, UiWidgetRole.Badge, label: App.Loc("home.err_wrong_key")).ExpectVisible();

            // 正确密钥回车解锁 -> 验证通过状态 + 配置落盘
            session.Locate(MainWin, UiWidgetRole.TextInput, idContains: "##AuthKeyInput").Fill("123456", pressEnter: true);
            Require(home.State == AuthState.Verified, "HomeModule should unlock to Verified after entering 123456");
            session.Locate(MainWin, UiWidgetRole.Badge, label: App.Loc("home.verified")).ExpectVisible();
            session.Locate(MainWin, UiWidgetRole.Card, idContains: "home-combat-status").ExpectVisible();
            session.Locate(MainWin, UiWidgetRole.Card, idContains: "home-quick-actions").ExpectVisible();
            session.Locate(MainWin, UiWidgetRole.Card, idContains: "home-system-health").ExpectVisible();
            session.CaptureWindow(MainWin, "01_home_verified.png");

            // 验证主窗导航底栏设置快捷按钮可一键打开 ConfigWindow
            session.Locate(MainWin, UiWidgetRole.Button, label: App.Loc("main.open_settings")).Click();
            Require(session.RequireWindow(ConfigWin).Visible, "Footer settings button should open ConfigWindow");
            session.ConfigWindow.IsOpen = false;
            session.StepFrame(2);
        });

        session.RecordStep("ActionsModule checkboxes, sliders, and raise-scope combo", () =>
        {
            session.Locate(MainWin, UiWidgetRole.Selectable, label: App.Loc("module.actions")).Click();
            var cr = session.Configuration.CombatRoutine;

            var initialManual = cr.QueueManualActions;
            session.Locate(MainWin, UiWidgetRole.Checkbox, label: App.Loc("actions.queue_manual")).Click();
            Require(cr.QueueManualActions == !initialManual, "QueueManualActions did not flip after checkbox click");

            var initialStance = cr.AutoTankStance;
            session.Locate(MainWin, UiWidgetRole.Checkbox, label: App.Loc("actions.auto_tank_stance")).Click();
            Require(cr.AutoTankStance == !initialStance, "AutoTankStance did not flip after checkbox click");

            session.Locate(MainWin, UiWidgetRole.SliderInt, label: App.Loc("actions.second_wind_hp")).SetSlider("55");
            Require(cr.EffectiveSecondWindHpThresholdPercent == 55, $"Expected SecondWindHp=55, got {cr.EffectiveSecondWindHpThresholdPercent}");

            session.Locate(MainWin, UiWidgetRole.SliderInt, label: App.Loc("actions.lucid_dreaming_mp")).SetSlider("65");
            Require(cr.EffectiveLucidDreamingMpThresholdPercent == 65, $"Expected LucidDreamingMp=65, got {cr.EffectiveLucidDreamingMpThresholdPercent}");

            // 若自动复活未开，先打开以验证条件性复选框出现与可点击
            if (!cr.AutoRaise)
                session.Locate(MainWin, UiWidgetRole.Checkbox, label: App.Loc("actions.auto_raise")).Click();
            Require(cr.AutoRaise, "AutoRaise should be enabled");

            session.Locate(MainWin, UiWidgetRole.Combo, label: App.Loc("actions.raise_scope"))
                .SelectCombo(App.Loc("actions.raise_scope_all_players"));
            Require(cr.RaiseScope == RaiseTargetScope.AllPlayers, $"Expected RaiseScope=AllPlayers, got {cr.RaiseScope}");

            var initialHardcast = cr.AllowHardcastRaise;
            session.Locate(MainWin, UiWidgetRole.Checkbox, label: App.Loc("actions.hardcast_raise")).Click();
            Require(cr.AllowHardcastRaise == !initialHardcast, "AllowHardcastRaise did not flip after click");

            session.Locate(MainWin, UiWidgetRole.Checkbox, label: App.Loc("actions.auto_peloton")).Click();
            session.Locate(MainWin, UiWidgetRole.Checkbox, label: App.Loc("actions.auto_head_graze")).Click();
            session.Locate(MainWin, UiWidgetRole.Checkbox, label: App.Loc("actions.auto_interject")).Click();

            session.CaptureWindow(MainWin, "02_actions_module.png");
        });

        session.RecordStep("TargetSelectorModule checkboxes and priority combo", () =>
        {
            session.Locate(MainWin, UiWidgetRole.Selectable, label: App.Loc("module.target_selector")).Click();
            var ts = session.Configuration.TargetSelector;

            var initialEnabled = ts.Enabled;
            session.Locate(MainWin, UiWidgetRole.Checkbox, label: App.Loc("target_selector.enabled")).Click();
            Require(ts.Enabled == !initialEnabled, "TargetSelector.Enabled did not flip");

            var initialMarkers = ts.PrioritizeAttackMarkers;
            session.Locate(MainWin, UiWidgetRole.Checkbox, label: App.Loc("target_selector.prioritize_attack_markers")).Click();
            Require(ts.PrioritizeAttackMarkers == !initialMarkers, "PrioritizeAttackMarkers did not flip");

            var initialIgnore = ts.ExcludeIgnoreMarkedTargets;
            session.Locate(MainWin, UiWidgetRole.Checkbox, label: App.Loc("target_selector.exclude_ignore_markers")).Click();
            Require(ts.ExcludeIgnoreMarkedTargets == !initialIgnore, "ExcludeIgnoreMarkedTargets did not flip");

            var initialDummies = ts.ExcludeTrainingDummies;
            session.Locate(MainWin, UiWidgetRole.Checkbox, label: App.Loc("target_selector.exclude_training_dummies")).Click();
            Require(ts.ExcludeTrainingDummies == !initialDummies, "ExcludeTrainingDummies did not flip");

            var initialKeep = ts.KeepCurrentTarget;
            session.Locate(MainWin, UiWidgetRole.Checkbox, label: App.Loc("target_selector.keep_current_target")).Click();
            Require(ts.KeepCurrentTarget == !initialKeep, "KeepCurrentTarget did not flip");

            session.Locate(MainWin, UiWidgetRole.Combo, label: App.Loc("target_selector.priority"))
                .SelectCombo(App.Loc("target_selector.lowest_current_hp"));
            Require(ts.Priority == TargetSelectorPriority.LowestCurrentHp, $"Expected LowestCurrentHp, got {ts.Priority}");

            session.CaptureWindow(MainWin, "03_target_selector.png");
        });

        session.RecordStep("AutomationModule master toggle, tree expansion, and phantom action switch", () =>
        {
            session.Locate(MainWin, UiWidgetRole.Selectable, label: App.Loc("module.automation")).Click();
            var duty = session.Configuration.DutyActions;

            var initialAuto = duty.AutoUseOccultCrescentActions;
            session.Locate(MainWin, UiWidgetRole.Checkbox, label: App.Loc("automation.occult_crescent.enabled")).Click();
            Require(duty.AutoUseOccultCrescentActions == !initialAuto, "AutoUseOccultCrescentActions did not flip");
            // 若总开关被切换为关闭，重新打开以启用下方辅助职业列表进行子项交互测试
            if (!duty.AutoUseOccultCrescentActions)
            {
                session.Locate(MainWin, UiWidgetRole.Checkbox, label: App.Loc("automation.occult_crescent.enabled")).Click();
                Require(duty.AutoUseOccultCrescentActions, "AutoUseOccultCrescentActions did not re-enable");
            }

            // 展开第一个辅助职业树节点并切换首个辅助动作开关
            var firstJob = OccultCrescentCatalog.Jobs[0];
            session.Locate(MainWin, UiWidgetRole.TreeNode, label: App.Loc($"automation.phantom_job.{firstJob.RowId}")).Click();
            var firstAction = firstJob.Actions[0];
            var wasEnabled = duty.IsActionEnabled(firstAction.Id);
            session.Locate(MainWin, UiWidgetRole.Checkbox).At(1).Click();
            Require(duty.IsActionEnabled(firstAction.Id) == !wasEnabled, "Phantom action enabled flag did not toggle");

            session.CaptureWindow(MainWin, "04_automation_module.png");
        });

        session.RecordStep("OnlineDataModule tabs and source switcher", () =>
        {
            session.Locate(MainWin, UiWidgetRole.Selectable, label: App.Loc("module.online_data")).Click();

            session.Locate(MainWin, UiWidgetRole.Tab, idContains: "##online-data-tabs-1").Click();
            session.Locate(MainWin, UiWidgetRole.Tab, idContains: "##online-data-tabs-2").Click();
            session.Locate(MainWin, UiWidgetRole.Tab, idContains: "##online-data-tabs-3").Click();
            session.Locate(MainWin, UiWidgetRole.Tab, idContains: "##online-data-tabs-0").Click();

            session.Locate(MainWin, UiWidgetRole.Combo, idContains: "##OnlineActionSource")
                .SelectCombo(App.Loc("online_data.tank_death_sentence"));

            session.CaptureWindow(MainWin, "05_online_data.png");
        });

        session.RecordStep("ConfigWindow probe and debug RPC toggles", () =>
        {
            session.ConfigWindow.IsOpen = true;
            session.StepFrame(2);
            session.ArrangeWindow(ConfigWin, 120f, 80f, 520f, 460f);

            var probeBefore = session.Configuration.Probe.Enabled;
            session.Locate(ConfigWin, UiWidgetRole.Checkbox, label: App.Loc("config.probe_enabled")).Click();
            Require(session.Configuration.Probe.Enabled == !probeBefore, "Probe.Enabled did not flip");

            // 打开再关闭 DebugRpc 以验证端口绑定/停止状态文案变化而不残留端口
            session.Locate(ConfigWin, UiWidgetRole.Checkbox, label: App.Loc("config.debug_rpc_enabled")).Click();
            Require(session.Configuration.DebugRpc.Enabled, "DebugRpc should be enabled after click");

            session.CaptureWindow(ConfigWin, "06_config_window.png");

            session.Locate(ConfigWin, UiWidgetRole.Checkbox, label: App.Loc("config.debug_rpc_enabled")).Click();
            Require(!session.Configuration.DebugRpc.Enabled, "DebugRpc should be disabled after second click");

            session.ConfigWindow.IsOpen = false;
            session.StepFrame(2);
        });
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
