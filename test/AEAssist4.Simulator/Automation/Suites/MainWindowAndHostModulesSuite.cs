using AEAssist4.Config;
using AEAssist4.Framework.Automation;
using AEAssist4.ImGuiEx.Automation;

namespace AEAssist4.Simulator.Automation.Suites;

// 套件 1：全面验证 AEAssist4 主窗口左导航与所有宿主模块（Home / Actions / TargetSelector / Automation / OnlineData）及独立设置窗口 ConfigWindow。
internal sealed class MainWindowAndHostModulesSuite : IUiTestSuite
{
    private const string MainWin = "AEAssist4##MainWindow";

    public string Key => "host";

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint SendMessageW(nint hwnd, uint message, nint wparam, nint lparam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint z, int x, int y, int width, int height, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ClientToScreen(nint hwnd, ref System.Drawing.Point point);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetWindowRgn(nint hwnd, nint region);

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern nint CreateRectRgn(int left, int top, int right, int bottom);

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint obj);

    private static void CheckTerminalCorners(nint hwnd, int width, int height)
    {
        var region = CreateRectRgn(0, 0, 0, 0);
        try
        {
            Require(GetWindowRgn(hwnd, region) != 0, "Missing native terminal region");
            using var clip = System.Drawing.Region.FromHrgn(region);
            foreach (var x in new[] { 0, width - 1 })
            foreach (var y in new[] { 0, height - 1 })
                Require(!clip.IsVisible(x, y), "Square corner left in native terminal");
            Require(clip.IsVisible(width - 10, height - 10), "Resize handle must remain clickable");
            Require(clip.IsVisible(width / 2, height / 2), "Window body must remain clickable");
        }
        finally { DeleteObject(region); }
    }

    private static void NativePages(UiTestSession session)
    {
        var main = session.MainWindow;
        long now = 1000;
        var board = App.Resolve<AEAssist4.Framework.Windows.HostWindowSwitchboard>();
        void Frame()
        {
            if (main.SelectRenderer(session.Configuration.UseRhineLab, board))
                main.NativeFrame(0, now += 250);
        }
        void Click(int x, int y)
        {
            // 直接发送按下消息会绕过系统命中测试，先验证该窗口能收到客户区点击。
            var screen = new System.Drawing.Point(x, y);
            Require(ClientToScreen(main.Surface.WindowHandle, ref screen), "Could not map native click");
            var hit = SendMessageW(main.Surface.WindowHandle, 0x84, 0, (screen.X & 0xffff) | (screen.Y << 16));
            Require(hit == 1, $"Expected HTCLIENT at {x},{y}, got {hit}");
            var point = x | (y << 16);
            SendMessageW(main.Surface.WindowHandle, 0x201, 1, point);
            Frame();
            SendMessageW(main.Surface.WindowHandle, 0x202, 0, point);
            Frame();
            Frame();
            Frame();
        }
        try
        {
            Require(!session.Configuration.UseRhineLab, "Classic is the default for existing configurations");
            session.Locate(MainWin, UiWidgetRole.Button, idContains: "##main-footer-settings").Click();
            session.StepFrame(20);
            session.CaptureWindow(MainWin, "01_style_classic.png");
            session.Locate(MainWin, UiWidgetRole.Combo, label: App.Loc("config.ui_style")).SelectCombo(App.Loc("config.ui_rhine"));
            Require(session.Configuration.UseRhineLab, "Classic style selector did not choose Rhine Lab");
            Frame();
            Require(board.NativeTerminal && main.SettingsShowing, "Switching styles should keep settings open");
            CheckTerminalCorners(main.Surface.WindowHandle, 996, 686);
            for (var i = 0; i < 8; i++)
            {
                Click(80, i == 7 ? 646 : 159 + i * 43);
                using var bitmap = System.Drawing.Image.FromHbitmap(main.Surface.BackBuffer);
                bitmap.Save(session.TerminalCapturePath(i), System.Drawing.Imaging.ImageFormat.Png);
                if (i == 2)
                {
                    var config = session.Configuration.CombatRoutine;
                    var before = config.QueueManualActions;
                    Click(240, 126);
                    Require(before != config.QueueManualActions, "Native checkbox must toggle once");
                    Click(240, 126);
                    Require(before == config.QueueManualActions, "Native checkbox must toggle back");
                }
            }
            Require(main.SettingsShowing, "Native terminal should open settings");
            SendMessageW(main.Surface.WindowHandle, 0x201, 1, 902 | (130 << 16));
            SendMessageW(main.Surface.WindowHandle, 0x202, 0, 902 | (130 << 16));
            SendMessageW(main.Surface.WindowHandle, 0x20A, -120 << 16, 0);
            Frame();
            Require(main.Surface.ScrollOffset > 0, "Native settings must scroll down");
            SendMessageW(main.Surface.WindowHandle, 0x20A, 120 << 16, 0);
            Frame();
            Require(main.Surface.ScrollOffset == 0, "Native settings must scroll up");
            Click(80, 159);
            Require(!main.SettingsShowing, "Native terminal should return home");

            Click(710,546);
            Require(board.ArchiveOpen,"Native archive did not open");
            for(int f=0;f<29;f++)
            {
                Frame();
                if(f!=10 && f!=28) continue;
                using var rack=System.Drawing.Image.FromHbitmap(main.Surface.BackBuffer);
                rack.Save(session.TerminalCapturePath(f==10?8:9),System.Drawing.Imaging.ImageFormat.Png);
            }
            Click(493,341);
            for(int f=0;f<27;f++)Frame();
            using var front=System.Drawing.Image.FromHbitmap(main.Surface.BackBuffer);
            front.Save(session.TerminalCapturePath(10),System.Drawing.Imaging.ImageFormat.Png);
            Click(493,341);
            for(int f=0;f<18;f++)Frame();
            Click(960,90);
            Require(!board.ArchiveOpen,"Native archive did not close");
            Require(SetWindowPos(main.Surface.WindowHandle, 0, 0, 0, 660, 480, 0x16), "Could not resize native window");
            Frame();
            using var compact=System.Drawing.Image.FromHbitmap(main.Surface.BackBuffer);
            Require(compact.Width == 660 && compact.Height == 480, "Native back buffer did not resize");
            CheckTerminalCorners(main.Surface.WindowHandle, compact.Width, compact.Height);
            compact.Save(session.TerminalCapturePath(11), System.Drawing.Imaging.ImageFormat.Png);
            Require(main.Surface.ScrollOffset==0,"Changing pages must reset scroll");
            SendMessageW(main.Surface.WindowHandle, 0x20A, -120 << 16, 0);
            Frame();
            Require(main.Surface.ScrollOffset>0,"Compact terminal should scroll to all controls");
            Click(80, 440);
            Require(main.SettingsShowing, "Settings must remain accessible at compact width");
            Click(255, 140);
            Click(255, 176);
            Require(!session.Configuration.UseRhineLab && !board.NativeTerminal, "Rhine Lab selector did not return to Classic");
            Require(main.SettingsShowing, "Returning to Classic should keep settings open");
            session.StepFrame(18);
            session.Locate(MainWin, UiWidgetRole.Combo, label: App.Loc("config.ui_style")).ExpectVisible();
            session.Locate(MainWin, UiWidgetRole.Button, idContains: "##main-footer-settings").Click();
            session.StepFrame(18);
        }
        finally
        {
            var windows=App.Resolve<AEAssist4.Framework.Windows.HostWindowSwitchboard>();
            windows.ArchiveOpen=windows.NativeTerminal=false;
            main.DisposeTerminal();
        }
    }
    public string Title => "MainWindow & Host Modules + ConfigWindow";

    public void Run(UiTestSession session)
    {
        session.ArrangeWindow(MainWin, 40f, 40f, 920f, 620f);
        session.StepFrame(2);

        session.RecordStep("Upgrade shows only new releases once; manual history includes older versions", () =>
        {
            session.StepFrame(18);
            session.Locate(MainWin, UiWidgetRole.Text, label: App.Loc("main.release_notes_since", "1.0.1", "1.0.3")).ExpectVisible(); // 升级范围
            session.Locate(MainWin, UiWidgetRole.Card, idContains: "release-notes-1.0.3").ExpectVisible();
            session.Locate(MainWin, UiWidgetRole.Card, idContains: "release-notes-1.0.2").ExpectCount(1);
            session.Locate(MainWin, UiWidgetRole.Card, idContains: "release-notes-1.0.1").ExpectCount(0);
            Require(session.Configuration.LastSeenReleaseVersion == "1.0.3", "Displayed notes must be acknowledged");
            session.Locate(MainWin, UiWidgetRole.Text, label: App.Loc("main.release_notes_feature")).ExpectVisible(); // 新增功能
            session.Locate(MainWin, UiWidgetRole.Text, label: App.Loc("main.release_notes_job")).At(0).ExpectVisible(); // 职业调整
            session.Locate(MainWin, UiWidgetRole.Text, label: App.Loc("main.release_notes_fix")).At(0).ExpectVisible(); // 问题修复
            session.CaptureWindow(MainWin, "00_release_notes.png");

            session.MainWindow.IsOpen = false;
            session.MainWindow.OnClose(); // MockWindowHost 不派发窗口生命周期事件。
            session.StepFrame(2);
            session.MainWindow.IsOpen = true;
            session.StepFrame(3);
            session.Locate(MainWin, UiWidgetRole.Card, idContains: "home-combat-status").ExpectVisible();
            session.Locate(MainWin, UiWidgetRole.Selectable, label: App.Loc("main.release_notes")).Click(); // 更新日志
            session.StepFrame(3);
            session.Locate(MainWin, UiWidgetRole.Card, idContains: "release-notes-1.0.1").ExpectCount(1);
            session.Locate(MainWin, UiWidgetRole.Selectable, label: App.Loc("module.home")).Click(); // 首页
            session.StepFrame(18);
        });

        session.RecordStep("Home dashboard is visible after closing release notes", () =>
        {
            session.Locate(MainWin, UiWidgetRole.Card, idContains: "home-combat-status").ExpectVisible();
            session.Locate(MainWin, UiWidgetRole.Card, idContains: "home-quick-actions").ExpectVisible();
            session.Locate(MainWin, UiWidgetRole.Card, idContains: "home-system-health").ExpectVisible();
            var attack = session.Locate(MainWin, UiWidgetRole.PillToggle, idContains: "##proactive-attack");
            var before = session.CombatRoutine.IsProactiveAttackEnabled;
            attack.ExpectChecked(before);
            attack.Click();
            attack.ExpectChecked(!before);
            attack.Click();
            attack.ExpectChecked(before);
            session.Input.MoveMouse(new System.Numerics.Vector2(1400f, 880f));
            session.StepFrame(16);
            session.CaptureWindow(MainWin, "01_home_dashboard.png");
            NativePages(session);

            // 主窗导航底栏的按钮把右侧切到宿主设置页，再点一次回到模块页
            session.Locate(MainWin, UiWidgetRole.Button, idContains: "##main-footer-settings").Click();
            session.StepFrame(2);
            Require(session.MainWindow.SettingsShowing, "Footer settings button should show the host settings page");
            session.Locate(MainWin, UiWidgetRole.Button, idContains: "##main-footer-settings").Click();
            Require(!session.MainWindow.SettingsShowing, "Footer settings button should return to the module page");
            session.StepFrame(2);
        });

        session.RecordStep("Experimental archive opens, lifts, turns and returns a file", () =>
        {
            var toggle = session.Locate(MainWin, UiWidgetRole.Button, idContains: "##home-archive");
            toggle.Click();
            session.StepFrame(5);
            var title = App.Loc("home.archive_title"); // 职业档案实验窗
            var stage = session.Locate(title, UiWidgetRole.Button, idContains: "##archive-stage");
            stage.ExpectChecked(false);
            session.StepFrame(8);
            session.CaptureWindow(title, "01_archive_boot.png");
            session.StepFrame(29);
            session.CaptureWindow(title, "01_archive_sweep.png");
            session.StepFrame(38);
            stage.Hover();
            session.StepFrame(36);
            session.CaptureWindow(title, "01_archive_rack.png");
            stage.Click();
            session.StepFrame(32);
            session.CaptureWindow(title, "01_archive_extract.png");
            session.StepFrame(48);
            stage.ExpectChecked(true);
            session.CaptureWindow(title, "01_archive_front.png");
            stage.Click();
            session.StepFrame(56);
            stage.ExpectChecked(false);
            session.MainWindow.IsOpen = false;
            session.StepFrame(3);
            stage.ExpectVisible();
            session.MainWindow.IsOpen = true;
            session.StepFrame(3);
            session.ArrangeWindow(title, 540f, 40f, 800f, 520f);
            session.StepFrame(3);
            session.Input.MoveMouse(new System.Numerics.Vector2(1311, 97));
            session.StepFrame(2);
            session.Input.MouseButton(Dalamud.Bindings.ImGui.ImGuiMouseButton.Left, true);
            session.StepFrame(2);
            session.Input.MouseButton(Dalamud.Bindings.ImGui.ImGuiMouseButton.Left, false);
            session.StepFrame(3);
            stage.ExpectCount(0);
            toggle.Click();
            session.StepFrame(4);
            stage.ExpectChecked(false);
            session.ArrangeWindow(title, 1020f, 40f, 600f, 420f);
            session.StepFrame(3);
            toggle.Click();
            session.StepFrame(3);
            stage.ExpectCount(0);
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
            if (!session.MainWindow.SettingsShowing)
                session.MainWindow.ToggleSettings();
            // 设置页分成了五张卡片，比默认窗口高：把主窗口拉高到一屏放得下，最后一张卡片里的开关才在可见范围内。
            session.ArrangeWindow(MainWin, 40f, 10f, 920f, 870f);
            session.StepFrame(12);

            session.Locate(MainWin, UiWidgetRole.SliderInt, label: App.Loc("config.dock_icon_size")).SetSlider("64"); // 悬浮图标大小
            Require(session.Configuration.DockIconSize == 64, "Dock icon size did not change");
            session.Locate(MainWin, UiWidgetRole.Button, label: App.Loc("config.dock_icon_reset")).Click(); // 重置大小
            Require(session.Configuration.DockIconSize == 48, "Dock icon size did not reset to 48");
            session.CaptureWindow(MainWin, "06a_dock_icon_size.png");

            // 最后两张卡片在一屏之外：把鼠标放到内容区上滚轮滚到底（走的就是 UiScroll 的平滑滚动）。
            var mainWin = session.RequireWindow(MainWin);
            session.Input.MoveMouse(mainWin.Pos + new System.Numerics.Vector2(mainWin.Size.X * 0.6f, mainWin.Size.Y * 0.5f));
            session.StepFrame(2);
            for (var notch = 0; notch < 8; notch++)
            {
                session.Input.MouseWheel(-3f);
                session.StepFrame(18);
            }

            var probeBefore = session.Configuration.Probe.Enabled;
            session.Locate(MainWin, UiWidgetRole.Checkbox, label: App.Loc("config.probe_enabled")).Click();
            Require(session.Configuration.Probe.Enabled == !probeBefore, "Probe.Enabled did not flip");

            // 打开再关闭 DebugRpc 以验证端口绑定/停止状态文案变化而不残留端口
            session.Locate(MainWin, UiWidgetRole.Checkbox, label: App.Loc("config.debug_rpc_enabled")).Click();
            Require(session.Configuration.DebugRpc.Enabled, "DebugRpc should be enabled after click");

            session.CaptureWindow(MainWin, "06_config_window.png");

            session.Locate(MainWin, UiWidgetRole.Checkbox, label: App.Loc("config.debug_rpc_enabled")).Click();
            Require(!session.Configuration.DebugRpc.Enabled, "DebugRpc should be disabled after second click");

            session.MainWindow.ToggleSettings();
            session.ArrangeWindow(MainWin, 40f, 40f, 920f, 620f);
            session.StepFrame(2);
        });
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
