using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Windows;
using AEAssist4.ImGuiEx.Automation;
using Dalamud.Game.ClientState.Keys;

namespace AEAssist4.Simulator.Automation.Suites;

// 套件 3：端到端测试 BardAI 的快捷发射器与三大独立弹窗（Popup 1 图标热键栏 / Popup 2 无圆点胶囊开关栏 / Popup 3 ACR 总览与独立调试窗），
// 并产出单窗特写截图与全工作区组合截图。
internal sealed class BardThreePopupsSuite : IUiTestSuite
{
    private const string MainWin = "AEAssist4##MainWindow";
    private const string Popup1Win = "###acr-overlay-hotkeys";
    private const string Popup2Win = "###acr-overlay-controls";
    private const string Popup3Win = "###acr-hub-ai.bard";
    private const string DebugPopoutWin = "###acr-panel-ai.bard-bard.debug";

    public string Key => "bard";
    public string Title => "BardAI Three Popups & Standalone Debug Panel";

    public void Run(UiTestSession session)
    {
        EnsureBardSelected(session);

        session.RecordStep("Quick launcher strip toggles Popup 1, Popup 2, Popup 3, and Debug Panel", () =>
        {
            var ui = CurrentBardSession(session);
            // 确保三大弹窗初始均处于可控显隐基线
            ui.ApplyOverlayLayout(ui.OverlayLayout with { HubOpen = false });
            SetPaneVisible(ui, "hotkeys", false);
            SetPaneVisible(ui, "controls", false);
            session.StepFrame(2);

            session.Locate(MainWin, UiWidgetRole.PillToggle, idContains: "##launch-hotkeys").Click();
            Require(session.RequireWindow(Popup1Win).Visible, "Popup 1 HotkeyBar should open from quick launcher");

            session.Locate(MainWin, UiWidgetRole.PillToggle, idContains: "##launch-controls").Click();
            Require(session.RequireWindow(Popup2Win).Visible, "Popup 2 ToggleBar should open from quick launcher");

            session.Locate(MainWin, UiWidgetRole.PillToggle, idContains: "##launch-hub").Click();
            Require(ui.OverlayLayout.HubOpen && session.RequireWindow(Popup3Win).Visible, "Popup 3 AcrHub should open from quick launcher");

            // 再测调试面板快捷发射器，打开再关闭后进入专项校验
            session.Locate(MainWin, UiWidgetRole.PillToggle, idContains: "##launch-panel-bard.debug").Click();
            Require(session.RequireWindow(DebugPopoutWin).Visible, "Standalone BardDebugPanel should pop out from launcher");
            session.Locate(MainWin, UiWidgetRole.PillToggle, idContains: "##launch-panel-bard.debug").Click();
            session.StepFrame(2);
            Require(session.TryFindWindow(DebugPopoutWin) is not { Visible: true }, "Standalone BardDebugPanel should close when toggled off");
        });

        session.RecordStep("Popup 1 HotkeyBar: 8 skill/macro tiles, dispatch, and right-click lock context menu", () =>
        {
            var ui = CurrentBardSession(session);
            SetPaneVisible(ui, "hotkeys", true);
            // 关闭总览弹窗避免遮挡
            ui.ApplyOverlayLayout(ui.OverlayLayout with { HubOpen = false });
            session.StepFrame(2);
            session.ArrangeWindow(Popup1Win, 80f, 80f);

            var expectedHotkeys = new[]
            {
                "mit.party.troubadour",
                "util.anti_kb",
                "mit.party.natures_minne",
                "util.cleanse.wardens_paean",
                "bard.potion",
                "bard.emergency_ceasefire",
                "bard.cut_song",
                "bard.restore_defaults",
            };
            foreach (var hk in expectedHotkeys)
                session.Locate(Popup1Win, UiWidgetRole.HotkeyTile, idContains: hk).ExpectVisible();

            // 触发复合宏热键：紧急停火（会写控制项或停手）然后点恢复默认，确保事件链与渲染反馈正常
            session.Locate(Popup1Win, UiWidgetRole.HotkeyTile, idContains: "bard.emergency_ceasefire").Click();
            session.Locate(Popup1Win, UiWidgetRole.HotkeyTile, idContains: "mit.party.troubadour").Click();
            session.Locate(Popup1Win, UiWidgetRole.HotkeyTile, idContains: "bard.restore_defaults").Click();

            // 解锁状态抓拍 Popup 1 清晰特写
            session.CaptureWindow(Popup1Win, "10_bard_popup1_hotkeys.png");

            // 右键弹窗上下文菜单 -> 锁定位置 -> 再次解锁
            session.Locate(Popup1Win, UiWidgetRole.HotkeyTile).At(0).RightClick();
            var lockItem = session.Locate(role: UiWidgetRole.Selectable, label: App.Loc("combat.overlay_ctx_lock"), idContains: "").InPopup();
            lockItem.Click();
            Require(FindPane(ui.OverlayLayout, "hotkeys").Locked, "Hotkeys pane should be Locked after context menu Lock");

            // 解锁需先把 HideTitleWhenLocked 状态下也可右键菜单再次打开
            session.Locate(Popup1Win, UiWidgetRole.HotkeyTile).At(0).RightClick();
            session.Locate(role: UiWidgetRole.Selectable, label: App.Loc("combat.overlay_ctx_unlock")).InPopup().Click();
            Require(!FindPane(ui.OverlayLayout, "hotkeys").Locked, "Hotkeys pane should be Unlocked after context menu Unlock");
        });

        session.RecordStep("Popup 2 ToggleBar: no-dot PillToggles flip controls state cleanly", () =>
        {
            var ui = CurrentBardSession(session);
            SetPaneVisible(ui, "controls", true);
            session.StepFrame(2);
            session.ArrangeWindow(Popup2Win, 80f, 260f);

            var pills = new[]
            {
                (Key: "dot", Label: App.Loc("ai.bard.short.dot")),
                (Key: "auto_potion", Label: App.Loc("ai.bard.short.auto_potion")),
                (Key: "auto_mitigation", Label: App.Loc("ai.bard.short.auto_mitigation")),
                (Key: "hold_apex", Label: App.Loc("ai.bard.short.hold_apex")),
            };
            foreach (var (_, label) in pills)
                session.Locate(Popup2Win, UiWidgetRole.PillToggle, label: label).ExpectVisible();

            // 逐个点击四个胶囊，验证 Controls 快照双向翻转
            foreach (var (key, label) in pills)
            {
                var before = ReadBoolControl(ui, key);
                session.Locate(Popup2Win, UiWidgetRole.PillToggle, label: label).Click();
                var after = ReadBoolControl(ui, key);
                Require(after == !before, $"PillToggle '{key}' did not flip control value (before={before}, after={after})");
            }

            // 恢复为 dot=ON, auto_potion=ON, auto_mitigation=ON, hold_apex=OFF，同帧展示开启态与关闭态胶囊对比
            ui.SetControl("dot", SettingValue.FromBool(true));
            ui.SetControl("auto_potion", SettingValue.FromBool(true));
            ui.SetControl("auto_mitigation", SettingValue.FromBool(true));
            ui.SetControl("hold_apex", SettingValue.FromBool(false));
            session.StepFrame(2);

            session.CaptureWindow(Popup2Win, "11_bard_popup2_controls.png");
        });

        session.RecordStep("Popup 3 AcrHub: defaults to Rotation Settings, Changelog has count badge", () =>
        {
            var ui = CurrentBardSession(session);
            ui.ApplyOverlayLayout(ui.OverlayLayout with { HubOpen = true });
            session.StepFrame(2);
            session.ArrangeWindow(Popup3Win, 220f, 80f, 740f, 560f);

            // 默认页签应直接打开循环设置（Nav 1），无需先切出更新日志
            session.Locate(Popup3Win, UiWidgetRole.Combo, label: App.Loc("ai.bard.opener")).ExpectVisible();

            // Nav 0: 更新日志
            session.Locate(Popup3Win, UiWidgetRole.NavItem, idContains: "##nav-changelog").Click();
            session.Locate(Popup3Win, UiWidgetRole.Card, idContains: "hub-changelog-").ExpectVisible();
            session.CaptureWindow(Popup3Win, "12_bard_hub_changelog.png");

            // Nav 1: 循环设置 + Combo + 恢复默认两步确认
            session.Locate(Popup3Win, UiWidgetRole.NavItem, idContains: "##nav-settings").Click();
            session.Locate(Popup3Win, UiWidgetRole.Combo, label: App.Loc("ai.bard.opener"))
                .SelectCombo(App.Loc("ai.bard.opener.2g100"));
            var openerRead = ui.Snapshot.Controls.Read("opener", SettingValueKind.OptionKey);
            Require(openerRead.Kind == SettingReadStatus.Found && openerRead.Value.Text == "2g100",
                $"Expected opener=2g100, got '{openerRead.Value.Text}'");

            session.Locate(Popup3Win, UiWidgetRole.Button, label: App.Loc("combat.reset_defaults")).Click();
            session.Locate(Popup3Win, UiWidgetRole.Button, label: App.Loc("combat.reset_defaults_confirm")).Click();
            openerRead = ui.Snapshot.Controls.Read("opener", SettingValueKind.OptionKey);
            Require(openerRead.Kind == SettingReadStatus.Found && openerRead.Value.Text == "3g100",
                $"Expected reset defaults to restore opener=3g100, got '{openerRead.Value.Text}'");

            session.CaptureWindow(Popup3Win, "13_bard_hub_settings.png");
        });

        session.RecordStep("Popup 3 AcrHub: Customize Panels & inline HotkeyCapture recording", () =>
        {
            var ui = CurrentBardSession(session);
            session.Locate(Popup3Win, UiWidgetRole.NavItem, idContains: "##nav-panels").Click();

            session.Locate(Popup3Win, UiWidgetRole.Button, label: App.Loc("combat.overlay_hide_all")).Click();
            Require(ui.OverlayLayout.Panes.All(p => !p.Visible), "Hide All should hide all panes");
            session.Locate(Popup3Win, UiWidgetRole.Button, label: App.Loc("combat.overlay_show_all")).Click();
            Require(ui.OverlayLayout.Panes.All(p => p.Visible), "Show All should show all panes");

            // 录制第一条热键为 Ctrl+F8
            session.Locate(Popup3Win, UiWidgetRole.Button).WithIdEndsWith("##rec").At(0).Click();
            session.PressMockKey(VirtualKey.F8, ctrl: true);
            var firstHotkeyKey = FindPane(ui.OverlayLayout, "hotkeys").Order[0];
            var (_, capturedChord) = ui.ReadHotkey(firstHotkeyKey);
            Require(capturedChord.KeyCode == (int)VirtualKey.F8 && capturedChord.Control,
                $"Expected Ctrl+F8 recorded for '{firstHotkeyKey}', got key={capturedChord.KeyCode} ctrl={capturedChord.Control}");

            // 重设热键回默认避免残留
            ui.SetHotkey(firstHotkeyKey, true, new HotkeyChord((int)VirtualKey.KEY_1, Control: true, Alt: true));
            session.StepFrame(2);

            session.CaptureWindow(Popup3Win, "14_bard_hub_panels.png");
        });

        session.RecordStep("Popup 3 AcrHub: Customize Style, presets, sliders, and live mini preview", () =>
        {
            var ui = CurrentBardSession(session);
            session.Locate(Popup3Win, UiWidgetRole.NavItem, idContains: "##nav-style").Click();

            session.Locate(Popup3Win, UiWidgetRole.Button, idContains: "##preset-emerald").Click();
            Require(Math.Abs(ui.OverlayLayout.AccentColor[1] - 0.72) < 0.05, "Emerald accent preset did not apply");

            session.Locate(Popup3Win, UiWidgetRole.SliderFloat, label: App.Loc("combat.hub_icon_size")).SetSlider("44");
            Require(Math.Abs(ui.OverlayLayout.IconSize - 44f) < 0.5f, $"Expected IconSize=44, got {ui.OverlayLayout.IconSize}");

            session.Locate(Popup3Win, UiWidgetRole.SliderFloat, label: App.Loc("combat.hub_pill_height")).SetSlider("30");
            Require(Math.Abs(ui.OverlayLayout.PillHeight - 30f) < 0.5f, $"Expected PillHeight=30, got {ui.OverlayLayout.PillHeight}");

            // 点击实时预览胶囊
            session.Locate(Popup3Win, UiWidgetRole.PillToggle, idContains: "##hub-preview-pill").Click();

            session.CaptureWindow(Popup3Win, "15_bard_hub_style.png");

            // 恢复冰蓝默认强调色，使最终截图配色统一
            session.Locate(Popup3Win, UiWidgetRole.Button, idContains: "##preset-ice-blue").Click();
        });

        session.RecordStep("Popup 3 AcrHub: Standalone BardDebugPanel inline, popout, and dock-back", () =>
        {
            var ui = CurrentBardSession(session);
            session.AdvanceWorld(ticks: 10, stepMs: 100);

            // 确保调试面板先处于总览内嵌态，以便先测试内嵌展示与截图，再测试弹出为独立浮窗
            ui.ApplyOverlayLayout(OverlayLayoutEdit.UpdateStandalonePanel(
                ui.OverlayLayout,
                "bard.debug",
                p => p with { PoppedOut = false, Visible = true }));
            session.StepFrame(2);

            session.Locate(Popup3Win, UiWidgetRole.NavItem, idContains: "##nav-panel:bard.debug").Click();
            session.Locate(Popup3Win, UiWidgetRole.PillToggle, idContains: "bard-trace-capture").ExpectVisible();
            session.CaptureWindow(Popup3Win, "16_bard_debug_inline.png");

            // 弹出为独立浮动窗口
            session.Locate(Popup3Win, UiWidgetRole.Button, label: App.Loc("combat.hub_pop_out")).Click();
            Require(session.RequireWindow(DebugPopoutWin).Visible, "BardDebugPanel did not pop out");
            session.ArrangeWindow(DebugPopoutWin, 980f, 120f, 400f, 340f);
            session.CaptureWindow(DebugPopoutWin, "17_bard_debug_popped.png");

            // 右键弹出窗口收回总览 -> 再通过总览按钮弹出，形成完整闭环
            session.Locate(DebugPopoutWin, UiWidgetRole.PillToggle, idContains: "bard-trace-capture").RightClick();
            session.Locate(role: UiWidgetRole.Selectable, label: App.Loc("combat.hub_dock_back")).InPopup().Click();
            session.StepFrame(2);
            Require(session.TryFindWindow(DebugPopoutWin) is not { Visible: true }, "Dock back should close floating BardDebugPanel");

            session.Locate(Popup3Win, UiWidgetRole.Button, label: App.Loc("combat.hub_pop_out")).Click();
            Require(session.RequireWindow(DebugPopoutWin).Visible, "BardDebugPanel should pop back out cleanly");
        });

        session.RecordStep("Full workspace composite screenshot (MainWindow + Bard 3 Popups + Popped Debug)", () =>
        {
            session.ConfigWindow.IsOpen = false;
            var ui = CurrentBardSession(session);
            SetPaneVisible(ui, "hotkeys", true);
            SetPaneVisible(ui, "controls", true);
            ui.ApplyOverlayLayout(ui.OverlayLayout with { HubOpen = true });
            session.StepFrame(2);

            session.ArrangeWindow(MainWin, 20f, 20f, 680f, 500f);
            session.ArrangeWindow(Popup1Win, 20f, 535f);
            session.ArrangeWindow(Popup2Win, 20f, 755f);
            session.ArrangeWindow(Popup3Win, 720f, 20f, 700f, 480f);
            session.ArrangeWindow(DebugPopoutWin, 720f, 520f, 460f, 360f);

            session.CaptureFullViewport("18_full_workspace_composite.png");
        });
    }

    private static void EnsureBardSelected(UiTestSession session)
    {
        for (var i = 0; i < session.Modules.Modules.Count; i++)
        {
            if (session.Modules.Modules[i] is CombatRoutine.CombatRoutineModule)
            {
                session.Modules.SelectModule(i);
                break;
            }
        }

        foreach (var rot in session.Rotations.Snapshot.LoadedRotations)
        {
            if (string.Equals(rot.FolderName, "BardAI", StringComparison.OrdinalIgnoreCase))
            {
                session.Rotations.SelectRotationByKey(rot.Key);
                break;
            }
        }

        session.World.SetPlayerLevel(100);
        session.CombatRoutine.IsStopped = false;
        session.CombatRoutine.IsPaused = false;
        session.CombatRoutine.IsEnabled = true;
        session.StepFrame(3);
    }

    private static CombatRoutine.Ui.IRotationUiSession CurrentBardSession(UiTestSession session)
        => session.Rotations.Snapshot.CurrentRotation?.Ui
           ?? throw new InvalidOperationException("No active BardAI rotation session.");

    private static OverlayPaneLayout FindPane(OverlayLayout layout, string paneKey)
        => layout.Panes.First(p => string.Equals(p.PaneKey, paneKey, StringComparison.Ordinal));

    private static void SetPaneVisible(CombatRoutine.Ui.IRotationUiSession ui, string paneKey, bool visible)
        => ui.ApplyOverlayLayout(OverlayLayoutEdit.Update(ui.OverlayLayout, paneKey, p => p with { Visible = visible }));

    private static bool ReadBoolControl(CombatRoutine.Ui.IRotationUiSession ui, string key)
    {
        var read = ui.Snapshot.Controls.Read(key, SettingValueKind.Bool);
        if (read.Kind != SettingReadStatus.Found)
            throw new InvalidOperationException($"Control '{key}' not found in snapshot ({read.Kind}).");
        return read.Value.Bool;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
