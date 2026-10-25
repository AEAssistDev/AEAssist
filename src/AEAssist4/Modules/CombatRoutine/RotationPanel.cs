using System.Numerics;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.Windows;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin;
using AEAssist4.Framework.Services;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// Rotation 管理面板，分成用户面和开发者面两个入口。
/// 用户面：选择器、ACR 设置、调度策略、自定义 tab。
/// 开发者面：ACR 信息、重载、运行状态、诊断面板。
/// </summary>
internal sealed class RotationPanel
{
    private readonly ICombatRoutineService _combatRoutine;
    private readonly RotationManager _rotationManager;
    private readonly IBindingDispatcher _bindingDispatcher;
    private readonly Configuration _configuration;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly HotkeyCapture _hotkeyCapture;
    private readonly CustomUiTabContext _customUiTabContext = new();
    private string _reloadFolderName;
    // 恢复默认按钮的两步确认状态：第一次点只提出问题，第二次才写。
    private bool _resetDefaultsPending;
    // 热键页上一帧有没有被画过。录制状态靠它判活：见 `TickHotkeyRecording`。
    private bool _hotkeyPageSeen;

    public RotationPanel(ICombatRoutineService combatRoutine, RotationManager rotationManager,
        IBindingDispatcher bindingDispatcher, Configuration configuration,
        IDalamudPluginInterface pluginInterface, HotkeyCapture hotkeyCapture)
    {
        _combatRoutine = combatRoutine;
        _rotationManager = rotationManager;
        _bindingDispatcher = bindingDispatcher;
        _configuration = configuration;
        _pluginInterface = pluginInterface;
        _hotkeyCapture = hotkeyCapture;
        _reloadFolderName = configuration.CombatRoutine.LastReloadFolder;
    }

    // ════════════════════════════════════════════════════════════
    //  用户面：日常操作
    // ════════════════════════════════════════════════════════════

    /// <summary>绘制用户面：选择器、三个固定页签（设置 / 浮层 / 热键）与每个自定义 tab。</summary>
    public void DrawUser(CombatRoutineSnapshot combatSnapshot)
    {
        var snapshot = _rotationManager.Snapshot;

        DrawRotationSelector(snapshot);
        DrawTimelineSelector();

        // 选择器可能刚换了 rotation，重新取一份。
        var active = _rotationManager.Snapshot;
        var current = active.CurrentRotation;

        if (current == null)
        {
            UiText.Label(App.Loc("combat.no_rotation_selected")); // 未选择 ACR，请在下方选择或前往开发者页签加载
            return;
        }

        var ui = current.Ui;

        // 这一行画在页签条 **之上**：设置落盘失败是整块用户面的事实，跟"现在停在哪一页"无关。
        // 以前它在页签内部，另外两页上就看不见。
        if (AcrComponentRenderer.UnsavedSettingsNotice(ui) is { } unsaved)
            UiText.Label(App.Loc("combat.settings_unsaved", unsaved)); // 设置未能保存（{0}），重启后会回退；详见日志

        var customTabs = current.Rotation.CustomUiTabs;

        // 页签装配只有 `UserPageKeys` 一份声明，绘制按**位置**分派：第 i 个位置画的就是它第 i 项那一页。
        // 位置 0/1/2 是固定三页（`FixedPageKeys` 的顺序），之后的位置依次对应 `customTabs`。
        // 以前"有 custom tab"与"没有 custom tab"是两套重复正文，补一支漏一支都是静默的界面缺失。
        //
        // 页签条用 `SegmentedTabs`（S19）：它是"一次画完、返回选中索引"的形状，与这里按位置分派正文天然对齐，
        // 而且没有 Begin/End 要配对——以前那套 `try/finally` 补 `EndTabItem` 的东西整个消失。
        var pageKeys = UserPageKeys(customTabs);
        var labels = new string[pageKeys.Count];
        for (var index = 0; index < labels.Length; index++)
            labels[index] = App.Loc(pageKeys[index]); // 页标题（固定三页 + ACR 自定义 tab 的标题）

        var pageIndex = SegmentedTabs.Draw("##rotation-user-tabs", labels);

        if (pageIndex == 0)
        {
            DrawSettingsPage(ui);
            return;
        }

        if (pageIndex == 1)
        {
            DrawOverlayPage(ui);
            return;
        }

        if (pageIndex == 2)
        {
            DrawHotkeyPage(ui);
            return;
        }

        var tab = customTabs[pageIndex - FixedPageKeys.Length];
        try { tab.Draw(_customUiTabContext); }
        catch (Exception ex) { CoreLogger.Error($"Custom UI tab '{tab.TabNameKey}' threw: {ex}"); }
    }
    // 用户面的固定三页，顺序即页签顺序。`UserPageKeys` 把它摆在 custom tab 前面，`DrawUser`
    // 按同一个位置分派正文——所以"哪三页、什么顺序"只有这一份声明，不是装配与绘制各写一遍。
    private static readonly string[] FixedPageKeys =
    [
        "combat.tab_settings",
        "combat.tab_overlay",
        "combat.tab_hotkeys",
    ];

    // 用户面的页签装配：固定三页 + 每个 custom tab 一项（按声明顺序）。
    // 抽成纯函数是为了它能在无头进程里被断言——ImGui 的 `BeginTabItem` 没有 context 时是进程级访问违例。
    internal static IReadOnlyList<string> UserPageKeys(IReadOnlyList<ICustomUiTab> customTabs)
    {
        var keys = new List<string>(FixedPageKeys.Length + customTabs.Count);
        keys.AddRange(FixedPageKeys);
        foreach (var tab in customTabs)
            keys.Add(tab.TabNameKey);
        return keys;
    }

    // 设置页：ACR 的公开控件 → 分隔线 → 私有设置 → 恢复默认 → 宿主策略。
    // 这一组整组都是"调参"，所以它们值得独占一页——以前它们与浮层开关、热键列表挤在同一条
    // 滚动条里，用户要在一列开关中间找自己要改的那一项。
    private void DrawSettingsPage(IRotationUiSession ui)
    {
        AcrComponentRenderer.DrawComponents(ui, ui.Definition.Controls, false, _bindingDispatcher);
        UiLayout.Divider();
        AcrComponentRenderer.DrawComponents(ui, ui.Definition.Settings, true, _bindingDispatcher);
        DrawResetDefaults(ui);
        DrawSchedulingPolicy();
    }

    // ════════════════════════════════════════════════════════════
    //  开发者面：调试与诊断
    // ════════════════════════════════════════════════════════════

    /// <summary>绘制开发者面：ACR 信息、重载、运行状态、诊断面板。</summary>
    public void DrawDeveloper(CombatRoutineSnapshot combatSnapshot)
    {
        var snapshot = _rotationManager.Snapshot;

        // ── ACR 信息与重载 ──
        using (var infoNode = ImRaii.TreeNode(App.Loc("combat.dev_acr_info"))) // ACR 信息
        {
            if (infoNode)
            {
                UiText.Label(App.Loc("combat.acr_root", snapshot.AcrRootDirectory)); // ACR 目录：{0}
                UiText.Label(App.Loc("combat.acr_loaded", snapshot.LoadedFolderCount, snapshot.LoadedRotationCount)); // 已加载文件夹：{0}，入口：{1}
                UiText.Label(App.Loc("combat.current_rotation", snapshot.CurrentRotation?.DisplayName ?? App.Loc("combat.none"))); // 当前 ACR：{0}
                if (snapshot.CurrentRotation != null)
                {
                    var current = snapshot.CurrentRotation;
                    UiText.Label(App.Loc("combat.current_rotation_detail", current.FolderName, current.Kind, current.MinLevel, current.MaxLevel)); // 当前 ACR 详情
                }

                if (snapshot.LoadedRotations.Count > 0)
                {
                    UiLayout.Spacer();
                    UiText.Label(App.Loc("combat.acr_entries")); // 已加载 ACR：
                    foreach (var rotation in snapshot.LoadedRotations)
                        UiText.Bullet($"{rotation.FolderName}: {rotation.DisplayName} [{rotation.Kind}] Lv.{rotation.MinLevel}-{rotation.MaxLevel}");
                }

                UiLayout.Spacer();

                // 重载按钮
                var reloadRequested = false;
                if (ScaledButton.Draw(App.Loc("combat.reload_all_acr"))) // 重载全部 ACR
                {
                    _rotationManager.ReloadAll();
                    reloadRequested = true;
                }

                UiLayout.SameLine(() =>
                {
                    if (ScaledButton.Draw(App.Loc("combat.reload_acr"))) // 重载指定 ACR
                    {
                        _rotationManager.Reload(_reloadFolderName);
                        reloadRequested = true;
                    }
                });

                UiLayout.SameLine(DrawReloadFolderInput);

                if (reloadRequested)
                    return;
            }
        }

        // ── 运行状态 ──
        using (var stateNode = ImRaii.TreeNode(App.Loc("combat.dev_runtime_state"))) // 运行状态
        {
            if (stateNode)
            {
                UiText.Label(App.Loc("combat.state", $"epoch {combatSnapshot.Epoch}")); // 状态：{0}
                UiText.Label(App.Loc("combat.runtime_flags", combatSnapshot.IsEnabled, combatSnapshot.IsPaused, combatSnapshot.IsStopped)); // 运行标记
                UiText.Label(App.Loc("combat.plan_state", combatSnapshot.PlanState)); // 当前计划：{0}
                UiText.Label(App.Loc("combat.current_action", combatSnapshot.Attempts.LastOrDefault().ActualId)); // 当前动作：{0}
                UiText.Label(App.Loc("combat.current_action_detail", combatSnapshot.Window.CanSubmitGcd, combatSnapshot.Window.CanSubmitOgcd)); // 当前动作详情
                UiText.Label(App.Loc("combat.queue_counts", combatSnapshot.Attempts.Count, combatSnapshot.Window.RemainingWeaveCapacity, combatSnapshot.Window.SubmittedReservations)); // 队列计数

                UiLayout.Spacer();
                if (ScaledButton.Draw(App.Loc("combat.enqueue_sprint"))) // 测试插入冲刺
                    _combatRoutine.RequestSprint();
            }
        }

        // ── 诊断面板 ──
        DrawDiagnostics(snapshot.CurrentRotation?.Ui, combatSnapshot);
    }

    // ════════════════════════════════════════════════════════════
    //  共用组件
    // ════════════════════════════════════════════════════════════

    private void DrawRotationSelector(RotationManagerSnapshot snapshot)
    {
        var preview = snapshot.CurrentRotation?.DisplayName ?? App.Loc("combat.none"); // 无
        UiLayout.Width(260f, () =>
        {
            using var combo = ImRaii.Combo(App.Loc("combat.select_rotation"), preview); // 选择当前 ACR
            if (!combo)
                return;

            foreach (var rotation in snapshot.LoadedRotations)
            {
                var selected = string.Equals(rotation.Key, snapshot.CurrentRotationKey, StringComparison.OrdinalIgnoreCase);
                if (UiSelect.Selectable($"{rotation.DisplayName}##{rotation.Key}", selected))
                    _rotationManager.SelectRotationByKey(rotation.Key);
            }
        });
    }

    private void DrawTimelineSelector()
    {
        var candidates = _combatRoutine.TimelineCandidates;
        if (candidates.Count == 0)
            return;

        UiText.Label(App.Loc("combat.timeline_current", _combatRoutine.ActiveTimelineName ?? App.Loc("combat.none"))); // 当前时间轴：{0}
        if (candidates.Count <= 1)
            return;

        var preview = _combatRoutine.ActiveTimelineName ?? candidates[0];
        UiLayout.Width(260f, () =>
        {
            using var combo = ImRaii.Combo(App.Loc("combat.timeline_select"), preview); // 选择时间轴
            if (!combo)
                return;

            foreach (var candidate in candidates)
            {
                var selected = string.Equals(candidate, _combatRoutine.ActiveTimelineName, StringComparison.Ordinal);
                if (UiSelect.Selectable($"{candidate}##timeline-{candidate}", selected))
                    _combatRoutine.SelectTimeline(candidate);
            }
        });
    }

    // 两步确认：第一次点只提出问题，第二次才写。恢复默认是不可撤销的批量写，
    // 而这一排按钮与"允许第三插"在同一屏，误点的代价不小。
    private void DrawResetDefaults(IRotationUiSession ui)
    {
        if (ScaledButton.Draw(_resetDefaultsPending
                ? App.Loc("combat.reset_defaults_confirm")   // 再点一次确认恢复默认
                : App.Loc("combat.reset_defaults")))          // 恢复本页默认值
        {
            if (!_resetDefaultsPending)
            {
                _resetDefaultsPending = true;
                return;
            }

            _resetDefaultsPending = false;
            if (DefaultsReset.Apply(ui) == 0)
                CoreLogger.Warning("ACR defaults reset wrote nothing.");
        }

        // 点了别的地方就把问题收回，免得下一次误点真的写下去。
        if (_resetDefaultsPending && !ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            _resetDefaultsPending = false;
    }

    // 热键页：能改的那批热键逐行列出，附带录制与冲突提示。
    //
    // 只画"贴不到控件上"的那批：判据是 `HotkeyBindingIndex.ControlsByHotkey`——查得到的
    // （`Mutation` 档）已经贴在它控制的开关那一行上了，这里再列一遍就是重复。
    //
    // **录制状态的生命周期 = "这一页还在被画"**，而它不在这里清：录到的键是在**下一帧**的
    // `CombatRoutineHotkeys.Process` 里才被采集到的，在本次绘制结束时清掉会让录制活不过一帧
    // （点完按钮这一帧就作废，永远录不上）。清它的是 `TickHotkeyRecording`：模块每帧都调它，
    // 与窗口开没开无关；这一页上一帧没有被画过（切页签 / 切模块 / 关窗口）就作废。不这么做的话，
    // 用户切页签之后整局都收不到热键，而界面上没有任何提示——热键静默失效是这套东西最贵的故障。
    private void DrawHotkeyPage(IRotationUiSession ui)
    {
        _hotkeyPageSeen = true;

        var definition = ui.Definition;
        var inline = HotkeyBindingIndex.ControlsByHotkey(definition);
        // 冲突每帧算一遍：只在这一页开着时跑，热键条数是个位数。
        var conflicts = HotkeyConflicts.Find(definition.Hotkeys, ui);

        UiLayout.Divider();
        UiText.Label(App.Loc("combat.rotation_hotkeys")); // 热键
        foreach (var hotkey in definition.Hotkeys)
        {
            if (inline.ContainsKey(hotkey.Key))
                continue;

            var (enabled, chord) = ui.ReadHotkey(hotkey.Key);
            var recording = _hotkeyCapture.RecordingFor is { } recordingFor
                && string.Equals(recordingFor, hotkey.Key, StringComparison.Ordinal);

            // `##{hotkey.Key}` 不是装饰：ImGui 按标签文本做 ID，两个热键声明了同一条标签时会撞 ID，
            // 于是点一个两个一起变。`##` 之后只算 ID、不显示，所以用户眼里还是只有标题。
            // `enabled` 由回调更新：下面"录制中"那条分支写回键位时还要带上它（`SetHotkey` 一次写启用 + 键位两份）。
            ConfigCheckbox.Draw($"{App.Loc(hotkey.LabelKey)}##{hotkey.Key}", enabled, value => // 热键标题（由 ACR 声明）
            {
                enabled = value;
                ui.SetHotkey(hotkey.Key, value, chord);
            });
            UiLayout.SameLine(() =>
            {
                if (recording)
                {
                    var recordingLabel = App.Loc("combat.hotkey_recording"); // 按下要绑定的键…（再点一次、Esc 或右键取消）
                    // 录制中：按钮只显示状态；点它、右键、Esc 都是放弃（Esc 先判，否则它会把自己绑成主键）。
                    if (ScaledButton.Draw($"{recordingLabel}##{hotkey.Key}")
                        || ImGui.IsMouseClicked(ImGuiMouseButton.Right)
                        || ImGui.IsKeyPressed(ImGuiKey.Escape))
                    {
                        _hotkeyCapture.Cancel();
                    }
                    else if (_hotkeyCapture.TakeCapturedChord() is { } capturedChord)
                    {
                        // 键位（主键 + 边沿那一帧的修饰键）由 `HotkeyCapture` 一起交过来，面板不自己读键盘状态。
                        // 写回走会话：校验与落盘排队都在那条路上，绕过它就是"界面上改了、磁盘上还是旧的"。
                        ui.SetHotkey(hotkey.Key, enabled, capturedChord);
                        _hotkeyCapture.Cancel();
                    }
                }
                else if (ScaledButton.Small($"{HotkeyFormatter.Format(chord)}##{hotkey.Key}"))
                {
                    // 点一下进录制。同一时刻只录一条：`Begin` 会把上一条换掉，待录制的目标只有 `HotkeyCapture` 存。
                    _hotkeyCapture.Begin(hotkey.Key);
                }
            });

            if (conflicts.Contains(hotkey.Key))
            {
                // 冲突只提示、不拦人：硬拒绝会让"先把 A 改成 B、再把 B 改成 C"变得不可能。
                UiLayout.SameLine(() => StatusBadge.Warning(App.Loc("combat.hotkey_conflict"))); // 与其他热键同键位
            }
        }

        // `Mutation` 档不在这张列表里（它贴在设置页那一行上了），但它同时是浮层开关窗格里的一个开关。
        // 一行说明比"这里为什么少一条"的疑问便宜——列表条数和声明条数对不上时，用户会以为界面坏了。
        if (inline.Count > 0)
            UiText.Disabled(App.Loc("combat.hotkey_mutation_elsewhere")); // 绑定设置的热键贴在设置行上，也在浮层开关窗格里
    }

    // 每帧由模块的 `Update` 调一次（与窗口开没开、当前停在哪个页签都无关）：热键页上一帧没有被画过，
    // 就作废录制状态。判据用"上一帧有没有报到"而不是"这一帧有没有报到"，因为绘制发生在 Update 之后。
    internal void TickHotkeyRecording()
    {
        if (_hotkeyPageSeen)
        {
            _hotkeyPageSeen = false;
            return;
        }

        // 离开热键页就清掉。理由见 `DrawHotkeyPage` 的头注释：录制态留着 = 整局收不到热键，而界面上没有提示。
        _hotkeyCapture.Cancel();
    }

    // 浮层页：全局一节（主色 / 不透明度 / 鼠标穿透 / 全部显示·全部隐藏）+ 每个窗格一节。
    //
    // 所有编辑都走 `OverlayLayoutEdit` 那三个纯函数：页面不就地改 record、也不自己算新旧值，
    // 于是"点了按钮到底改了什么"有网可钉（`OverlayLayoutEditTests`），页面这一半只负责摆控件。
    // 每次编辑都从会话**重新读一份**布局再改：同一帧里前一个控件写进去的值不该被后一个控件的
    // 旧快照盖掉（两个控件在同一帧都变化只可能来自脚本，但"盖掉"是静默的）。
    private void DrawOverlayPage(IRotationUiSession ui)
    {
        UiLayout.Divider();
        UiText.Label(App.Loc("combat.overlay_global_section")); // 全局

        var accent = ui.OverlayLayout.AccentColor;
        var color = new Vector3((float)accent[0], (float)accent[1], (float)accent[2]);
        UiLayout.Width(220f, () =>
        {
            if (UiInput.Color(App.Loc("combat.overlay_accent"), ref color)) // 主色
                ApplyOverlay(ui, current => current with { AccentColor = [color.X, color.Y, color.Z] });
        });

        // 全局不透明度读第一格：正常用下来它们一致，逐格调过才会不同（那种情况下逐格那一节的滑杆
        // 才是权威，这里是"一次改全部"）。
        var panes = ui.OverlayLayout.Panes;
        var alpha = panes.Count > 0 ? (float)panes[0].Alpha : (float)OverlayLayoutLimits.DefaultPaneAlpha;
        UiLayout.Width(220f, () =>
        {
            if (UiInput.SliderFloat(App.Loc("combat.overlay_alpha"), ref alpha, (float)OverlayLayoutLimits.MinAlpha, (float)OverlayLayoutLimits.MaxAlpha)) // 背景不透明度
                ApplyOverlay(ui, current => OverlayLayoutEdit.SetAllAlpha(current, alpha));
        });

        ConfigCheckbox.Draw(App.Loc("combat.overlay_clickthrough"), ui.OverlayLayout.Clickthrough, clickthrough => // 鼠标穿透
            ApplyOverlay(ui, current => current with { Clickthrough = clickthrough }));
        // 这行说明不是客套：穿透开着时浮层真的不吃鼠标（`NoInputs`），而用户的第一反应是"按钮坏了"。
        UiText.Wrapped(App.Loc("combat.overlay_clickthrough_hint")); // 穿透开着时浮层上的按钮点不动，窗格也拖不动

        if (ScaledButton.Draw(App.Loc("combat.overlay_show_all"))) // 全部显示
            ApplyOverlay(ui, current => OverlayLayoutEdit.SetAllVisible(current, true));
        UiLayout.SameLine(() =>
        {
            if (ScaledButton.Draw(App.Loc("combat.overlay_hide_all"))) // 全部隐藏
                ApplyOverlay(ui, current => OverlayLayoutEdit.SetAllVisible(current, false));
        });

        UiLayout.Divider();
        foreach (var pane in ui.OverlayLayout.Panes)
            DrawOverlayPaneSection(ui, pane);
    }

    // 一个窗格一节。标题是**固定字符串**（作者的标题键 / 没有标题时那个通用词）——ImGui 按标题
    // 文本做 ID，标题里塞动态数据会让折叠状态每帧丢失；`##` 之后那段只算 ID、不显示，所以两个
    // 空标题的窗格不会互相折叠。动态数值全部在展开后的正文里。
    private void DrawOverlayPaneSection(IRotationUiSession ui, OverlayPaneLayout pane)
    {
        var titleKey = PaneTitleKey(ui, pane.PaneKey);
        var title = string.IsNullOrEmpty(titleKey)
            ? App.Loc("combat.overlay_pane_section")   // 窗格
            : App.Loc(titleKey);                       // 窗格标题（由 ACR 声明）
        using var node = ImRaii.TreeNode($"{title}##overlay-pane-{pane.PaneKey}");
        if (!node)
            return;

        ConfigCheckbox.Draw(App.Loc("combat.overlay_visible"), pane.Visible, visible => // 显示
            ApplyOverlay(ui, current => OverlayLayoutEdit.Update(current, pane.PaneKey, target => target with { Visible = visible })));
        UiLayout.SameLine(() => ConfigCheckbox.Draw(App.Loc("combat.overlay_locked"), pane.Locked, locked => // 锁定
            ApplyOverlay(ui, current => OverlayLayoutEdit.Update(current, pane.PaneKey, target => target with { Locked = locked }))));

        var perRow = pane.PerRow;
        UiLayout.Width(220f, () =>
        {
            if (UiInput.SliderInt(App.Loc("combat.overlay_per_row"), ref perRow, OverlayLayoutLimits.MinPerRow, OverlayLayoutLimits.MaxPerRow)) // 每行个数
                ApplyOverlay(ui, current => OverlayLayoutEdit.Update(current, pane.PaneKey, target => target with { PerRow = perRow }));
        });
        // 窗格尺寸与按钮尺寸**没有**手动项：窗格用 `AlwaysAutoResize` 跟随内容，按钮按自己的文本/
        // 图标定尺寸（见 `RotationOverlayRenderer`）。留一个"按钮多宽"的滑杆，等于把"内容变多之后
        // 装不下"变成用户的活，而且它跟自适应布局必然对不上。

        var paneAlpha = (float)pane.Alpha;
        UiLayout.Width(220f, () =>
        {
            if (UiInput.SliderFloat(App.Loc("combat.overlay_alpha"), ref paneAlpha, (float)OverlayLayoutLimits.MinAlpha, (float)OverlayLayoutLimits.MaxAlpha)) // 背景不透明度（这一格）
                ApplyOverlay(ui, current => OverlayLayoutEdit.Update(current, pane.PaneKey, target => target with { Alpha = paneAlpha }));
        });

        var x = pane.X;
        UiLayout.Width(120f, () =>
        {
            if (UiInput.DragFloat(App.Loc("combat.overlay_position_x"), ref x, 1f)) // 位置 X
                ApplyOverlay(ui, current => OverlayLayoutEdit.Update(current, pane.PaneKey, target => target with { X = x }));
        });
        var y = pane.Y;
        UiLayout.SameLine(() =>
        {
            UiLayout.Width(120f, () =>
            {
                if (UiInput.DragFloat(App.Loc("combat.overlay_position_y"), ref y, 1f)) // 位置 Y
                    ApplyOverlay(ui, current => OverlayLayoutEdit.Update(current, pane.PaneKey, target => target with { Y = y }));
            });
        });
        UiLayout.SameLine(() =>
        {
            if (ScaledButton.Draw(App.Loc("combat.overlay_recentre"))) // 重置位置
            {
                // "重置位置" = 把它摆回**默认位置**（空列表落在主面板右侧，已有窗格时落在它们下面），
                // 也就是它第一次出现的地方。位置规则只有 `OverlayGrid.NextPanePosition` 一份。
                var position = OverlayGrid.NextPanePosition(OtherPanes(ui.OverlayLayout, pane.PaneKey), ImGui.GetWindowPos(), ImGui.GetWindowSize());
                ApplyOverlay(ui, current => OverlayLayoutEdit.Recentre(current, pane.PaneKey, position));
            }
        });

        DrawOverlayItems(ui, pane);
    }

    // 项列表：每项一个勾选框（显隐）+ 上移/下移。
    //
    // 顺序与显隐都是**用户改过的东西**：reconcile 只在新键出现时往末尾追加，删掉的静默退出
    // （判据在 `OverlayLayoutReconcile`）。
    private void DrawOverlayItems(IRotationUiSession ui, OverlayPaneLayout pane)
    {
        UiText.Label(App.Loc("combat.overlay_items")); // 项
        for (var index = 0; index < pane.Order.Count; index++)
        {
            var key = pane.Order[index];
            var shown = !Contains(pane.Hidden, key);
            ConfigCheckbox.Draw($"{OverlayItemLabel(ui, key)}##overlay-item-{pane.PaneKey}-{key}", shown, visible =>
                ApplyOverlay(ui, current => OverlayLayoutEdit.Update(current, pane.PaneKey, target => target with
                {
                    Hidden = visible ? WithoutHidden(target.Hidden, key) : WithHidden(target.Hidden, key),
                })));
            // 与有序列表控件共用同一对文案键：同一件"上移/下移"在两处写两个词是没有理由的。
            UiLayout.SameLine(() =>
            {
                if (ScaledButton.Small($"{App.Loc("combat.list_move_up")}##overlay-up-{pane.PaneKey}-{key}")) // 上移
                    MoveOverlayItem(ui, pane, index, index - 1);
            });
            UiLayout.SameLine(() =>
            {
                if (ScaledButton.Small($"{App.Loc("combat.list_move_down")}##overlay-down-{pane.PaneKey}-{key}")) // 下移
                    MoveOverlayItem(ui, pane, index, index + 1);
            });
        }
    }

    // 相邻交换的判据在 `OrderedListEdit.Move` 里（越界返回 null = 调用方原样不动）：
    // 第一项的上移目标是 -1，而"移除"是另一个方法——两者不能共用一个哨兵。
    private void MoveOverlayItem(IRotationUiSession ui, OverlayPaneLayout pane, int from, int to)
    {
        if (OrderedListEdit.Move(pane.Order, from, to) is not { } moved)
            return;
        ApplyOverlay(ui, current => OverlayLayoutEdit.Update(current, pane.PaneKey, target => target with { Order = moved }));
    }

    // 每次编辑的唯一入口：从会话读当前布局、应用纯函数、写回（会话负责排队落盘）。
    private static void ApplyOverlay(IRotationUiSession ui, Func<OverlayLayout, OverlayLayout> change)
        => ui.ApplyOverlayLayout(change(ui.OverlayLayout));

    private static string? PaneTitleKey(IRotationUiSession ui, string paneKey)
    {
        foreach (var pane in ui.Panes)
            if (string.Equals(pane.Key, paneKey, StringComparison.Ordinal))
                return pane.TitleKey;
        return null;
    }

    // 项的标签：控件与热键都按声明的标签键本地化，查不到就退回原始键（不猜、也不藏）。
    private static string OverlayItemLabel(IRotationUiSession ui, string itemKey)
    {
        foreach (var control in ui.Definition.Controls)
            if (string.Equals(control.Key, itemKey, StringComparison.Ordinal))
                return App.Loc(control.LabelKey); // 浮层项的标签（由 ACR 声明）
        foreach (var hotkey in ui.Definition.Hotkeys)
            if (string.Equals(hotkey.Key, itemKey, StringComparison.Ordinal))
                return App.Loc(hotkey.LabelKey); // 浮层项的标签（由 ACR 声明）
        return itemKey;
    }

    // 除某一格之外的所有窗格：`NextPanePosition` 需要"已经摆好的那些"。
    private static IReadOnlyList<OverlayPaneLayout> OtherPanes(OverlayLayout layout, string paneKey)
    {
        var others = new List<OverlayPaneLayout>(layout.Panes.Count);
        foreach (var pane in layout.Panes)
            if (!string.Equals(pane.PaneKey, paneKey, StringComparison.Ordinal))
                others.Add(pane);
        return others;
    }

    private static bool Contains(IReadOnlyList<string> keys, string key)
    {
        for (var index = 0; index < keys.Count; index++)
            if (string.Equals(keys[index], key, StringComparison.Ordinal))
                return true;
        return false;
    }

    private static IReadOnlyList<string> WithHidden(IReadOnlyList<string> hidden, string key)
        => Contains(hidden, key) ? hidden : [.. hidden, key];

    private static IReadOnlyList<string> WithoutHidden(IReadOnlyList<string> hidden, string key)
    {
        var kept = new List<string>(hidden.Count);
        foreach (var entry in hidden)
            if (!string.Equals(entry, key, StringComparison.Ordinal))
                kept.Add(entry);
        return kept;
    }

    private void DrawSchedulingPolicy()
    {
        ConfigCheckbox.Draw(App.Loc("combat.allow_triple_weave"), _configuration.CombatRoutine.AllowTripleWeave, allowTriple => // 允许第三插
        {
            _configuration.CombatRoutine.AllowTripleWeave = allowTriple;
            SaveConfiguration();
        });

        // 悬停给细读的人，常驻一行给不悬停的人：老用户不会去悬停，新用户想读到为什么。
        UiTooltip.ForLast(App.Loc("combat.allow_triple_weave_hint")); // 开启后一次 GCD 里允许安排三个能力技…
        UiText.Wrapped(App.Loc("combat.allow_triple_weave_hint")); // 同上一句，常驻显示
    }

    private void DrawDiagnostics(IRotationUiSession? ui, CombatRoutineSnapshot snapshot)
    {
        var expanded = _configuration.CombatRoutine.AuthoringDiagnosticsExpanded;
        ConfigCheckbox.Draw(App.Loc("combat.authoring_diagnostics_enabled"), expanded, value => // 显示开发诊断
        {
            expanded = value;
            _configuration.CombatRoutine.AuthoringDiagnosticsExpanded = value;
            SaveConfiguration();
        });

        UiLayout.SameLine(() => ConfigCheckbox.Draw(App.Loc("combat.verbose_log"), _configuration.CombatRoutine.VerboseLog, value => // 详细日志（含 Debug 级）
        {
            _configuration.CombatRoutine.VerboseLog = value;
            SaveConfiguration();
            if (value)
                CoreLogger.SetMinimumLevel(LogLevel.Debug);
            else
                CoreLogger.ResetMinimumLevel();
            CoreLogger.Info($"ACR verbose log: {(value ? "on" : "off")}");
        }));

        if (!expanded)
            return;

        // TreeNode 标题必须用固定字符串——ImGui 按标题文本做 ID，标题里塞动态数据会导致
        // 每帧 ID 变化，折叠/展开状态无法保持。动态数据全部放在展开后的内容里。

        // ── 身份 ──
        if (ui is not null)
        {
            using var identityNode = ImRaii.TreeNode(App.Loc("combat.diag_identity_section")); // 身份
            if (identityNode)
            {
                UiText.Label($"Rotation: {ui.Owner.Rotation}");
                UiText.Label($"Session: {ui.SessionKey}");
                UiText.Label($"Publication rev: {ui.Snapshot.Controls.PublicationVersion}");
            }
        }

        // ── 帧发布 ──
        var publish = snapshot.PublishDiagnostics;
        using (var frameNode = ImRaii.TreeNode(App.Loc("combat.diag_frames_section"))) // 帧发布
        {
            if (frameNode)
            {
                UiText.Label($"Published: {publish.PublishedFrames}");
                UiText.Label($"Skipped: {publish.SkippedFrames}");
                if (publish.SkippedFrames > 0)
                {
                    // **这一处没有换成 ImRaii**：Dalamud 这一版的 `ImRaii.IndentDisposable` 只有实例方法
                    // `Indent(...)` / `Unindent(...)`，没有静态工厂，`using` 形状写不出来。两块之间没有早退，
                    // 配对是安全的；`AEAS0009` 也不管 `Indent`/`Unindent`——它们不是 Begin/End，不压栈。
                    ImGui.Indent();
                    UiText.Label($"No player: {publish.SkippedNoPlayer}");
                    UiText.Label($"Source fault: {publish.SkippedSourceFault}");
                    UiText.Label($"Capacity overflow: {publish.SkippedCapacityOverflow}");
                    UiText.Label($"Sampler fault: {publish.SkippedActionSamplerFault}");
                    UiText.Label($"Generation skew: {publish.SkippedGenerationSkew}");
                    ImGui.Unindent();
                }

                // 量谱那两路**不是跳帧**（帧照发），所以画在跳过计数外面：丢分区是"这一帧量谱缺失"，
                // 离谱读数是"这个值越界了但照原样带出去了"。
                UiText.Label($"Gauge dropped: {publish.DroppedInvalidGauge} ({publish.GaugeDrop})");
                UiText.Label($"Gauge anomalies: {publish.GaugeAnomalies} ({publish.GaugeAnomaly}={publish.GaugeAnomalyValue})");
            }
        }

        // ── 执行窗口 ──
        var window = snapshot.Window;
        using (var windowNode = ImRaii.TreeNode(App.Loc("combat.diag_window_section"))) // 执行窗口
        {
            if (windowNode)
            {
                UiText.Label($"GCD: {window.CanSubmitGcd}  oGCD: {window.CanSubmitOgcd}  Closed: {window.ClosedForCycle}");
                UiText.Label($"Weaves: {window.ConfirmedWeaveCount}+{window.SubmittedWeaveReservations}/{window.AllowedWeaves}  Remaining: {window.RemainingWeaveCapacity}");
                UiText.Label($"Cycle: {window.GcdCycle}  Remain: {window.GcdRemainingMs}ms  Dur: {window.GcdDurationMs}ms  Lock: {window.AnimationLockRemainingMs}ms");
                UiText.Label($"Second half: {window.SecondHalfOpen}");
            }
        }

        // ── 计划 ──
        using (var planNode = ImRaii.TreeNode(App.Loc("combat.diag_plan_section"))) // 计划
        {
            if (planNode)
            {
                if (snapshot.Plan is { } plan)
                {
                    UiText.Label($"Key: {plan.PlanKey}  State: {plan.State}");
                    UiText.Label($"Step: {plan.StepKey}#{plan.StepIndex}  Retry: {plan.RetryCount}");
                    UiText.Label($"Abort: {plan.AbortReason}  Cancel: {plan.CancellationReason}");

                    if (plan.History.Count > 0)
                    {
                        UiLayout.Spacer();
                        UiText.Label(App.Loc("combat.diag_plan_history", plan.History.Count)); // 计划迁移（共 {0} 条）
                        foreach (var transition in plan.History)
                            UiText.Bullet($"#{transition.Sequence} t={transition.OccurredAtMs} {transition.Kind} step={transition.StepKey} retry={transition.RetryCount} abort={transition.AbortReason} cancel={transition.CancellationReason}");
                    }
                }
                else
                {
                    UiText.Label($"State: {snapshot.PlanState}  (no active plan)");
                }
            }
        }

        // ── 执行历史 ──
        using (var attemptsNode = ImRaii.TreeNode(App.Loc("combat.diag_attempts_section"))) // 执行历史
        {
            if (attemptsNode)
            {
                UiText.Label($"Count: {snapshot.Attempts.Count}");
                foreach (var attempt in snapshot.Attempts)
                    UiText.Bullet($"{attempt.Id.Epoch}:{attempt.Id.Sequence} {attempt.ActionKey.Value} id={attempt.ActualId} {attempt.State} cycle={attempt.GcdCycle} src={attempt.Source}");
            }
        }

        // ── 调度诊断 ──
        using (var diagNode = ImRaii.TreeNode(App.Loc("combat.diag_scheduler_section"))) // 调度诊断
        {
            if (diagNode)
            {
                UiText.Label($"Count: {snapshot.Diagnostics.Count}");
                foreach (var entry in snapshot.Diagnostics)
                    UiText.Bullet(entry);
            }
        }
    }

    // "重载指定 ACR"那一行末尾的目录输入框：宽度 180 逻辑像素，改完立刻记住（下次启动还是这个目录）。
    private void DrawReloadFolderInput()
    {
        UiLayout.Width(180f, () =>
        {
            if (UiInput.Text("##CombatRoutineReloadAcrFolder", ref _reloadFolderName, 128))
                SaveLastReloadFolder();
        });
    }

    private void SaveLastReloadFolder()
    {
        if (string.Equals(_configuration.CombatRoutine.LastReloadFolder, _reloadFolderName, StringComparison.Ordinal))
            return;

        _configuration.CombatRoutine.LastReloadFolder = _reloadFolderName;
        SaveConfiguration();
    }

    private void SaveConfiguration() => _configuration.Save(_pluginInterface);
}
