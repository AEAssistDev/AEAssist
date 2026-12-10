using System.Diagnostics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Repository;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
using AEAssist4.Framework.Windows;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// Rotation 管理面板，分成用户面和开发者面两个入口。
/// 用户面：选择器、ACR 设置、浮层配置（<c>RotationPanel.Overlay.cs</c>）、热键页、调度策略、自定义 tab。
/// 开发者面：ACR 信息、重载、运行状态、诊断面板（<c>RotationPanel.Developer.cs</c>）。
/// </summary>
internal sealed partial class RotationPanel
{
    private readonly ICombatRoutineService _combatRoutine;
    private readonly RotationManager _rotationManager;
    private readonly IBindingDispatcher _bindingDispatcher;
    private readonly Configuration _configuration;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly HotkeyCapture _hotkeyCapture;
    // 热键格子的皮肤：与战斗浮层共用同一个实现，两处画出来才是同一颗东西。
    private readonly HotkeyIconSkin _hotkeySkin;
    // 图标服务：只给热键页取图用（解析顺序在 `HotkeyIconResolver`）。
    private readonly IMemApiIcon _icons;
    private readonly AcrRepositoryService? _repositoryService;
    private readonly CustomUiTabContext _customUiTabContext = new();
    private string _reloadFolderName;
    // 恢复默认按钮的两步确认状态：第一次点只提出问题，第二次才写。
    private bool _resetDefaultsPending;
    // 热键页上一帧有没有被画过。录制状态靠它判活：见 `TickHotkeyRecording`。
    private bool _hotkeyPageSeen;
    // 外部时间轴编辑器启动失败提示。
    private string? _studioLaunchError;

    public RotationPanel(ICombatRoutineService combatRoutine, RotationManager rotationManager,
        IBindingDispatcher bindingDispatcher, Configuration configuration,
        IDalamudPluginInterface pluginInterface, HotkeyCapture hotkeyCapture, IMemApiIcon icons,
        AcrRepositoryService? repositoryService = null)
    {
        _combatRoutine = combatRoutine;
        _rotationManager = rotationManager;
        _bindingDispatcher = bindingDispatcher;
        _configuration = configuration;
        _pluginInterface = pluginInterface;
        _hotkeyCapture = hotkeyCapture;
        _icons = icons;
        _repositoryService = repositoryService;
        _hotkeySkin = new HotkeyIconSkin(icons);
        _reloadFolderName = configuration.CombatRoutine.LastReloadFolder;
    }

    // ════════════════════════════════════════════════════════════
    //  用户面：日常操作
    // ════════════════════════════════════════════════════════════

    /// <summary>绘制用户面：选择器、三个固定页签（设置 / 浮层 / 热键）与每个自定义 tab。</summary>
    public void DrawUser()
    {
        var snapshot = _rotationManager.Snapshot;

        DrawRotationSelector(snapshot);
        if (snapshot.CurrentRotation != null)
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
        // 放在页签内部的话，另外两页上就看不见。
        if (AcrComponentRenderer.UnsavedSettingsNotice(ui) is { } unsaved)
            UiText.Label(App.Loc("combat.settings_unsaved", unsaved)); // 设置未能保存（{0}），重启后会回退；详见日志

        var customTabKeys = current.Rotation.CustomUiTabKeys;

        // 页签装配只有 `UserPageKeys` 一份声明，绘制按**位置**分派：第 i 个位置画的就是它第 i 项那一页。
        // 位置 0/1/2 是固定三页（`FixedPageKeys` 的顺序），之后的位置依次对应 `customTabKeys`。
        // 把"有 custom tab"与"没有 custom tab"写成两套重复正文，补一支漏一支都是静默的界面缺失。
        //
        // 页签条用 `SegmentedTabs`：它是"一次画完、返回选中索引"的形状，与这里按位置分派正文天然对齐，
        // 也没有 Begin/End 要配对。
        var pageKeys = UserPageKeys(customTabKeys);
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

        var tabKey = customTabKeys[pageIndex - FixedPageKeys.Length];
        current.Rotation.DrawCustomUiTab(tabKey, _customUiTabContext);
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
    internal static IReadOnlyList<string> UserPageKeys(IReadOnlyList<string> customTabKeys)
    {
        var keys = new List<string>(FixedPageKeys.Length + customTabKeys.Count);
        keys.AddRange(FixedPageKeys);
        foreach (var tabKey in customTabKeys)
            keys.Add(tabKey);
        return keys;
    }

    // 设置页：ACR 的公开控件 → 分隔线 → 私有设置 → 恢复默认 → 宿主策略。
    // 这一组整组都是"调参"，所以它们值得独占一页——和浮层开关、热键列表挤在同一条
    // 滚动条里的话，用户要在一列开关中间找自己要改的那一项。
    private void DrawSettingsPage(IRotationUiSession ui)
    {
        AcrComponentRenderer.DrawComponents(ui, ui.Definition.Controls, false, _bindingDispatcher);
        UiLayout.Divider();
        AcrComponentRenderer.DrawComponents(ui, ui.Definition.Settings, true, _bindingDispatcher);
        DrawResetDefaults(ui);
        DrawSchedulingPolicy();
    }

    // ════════════════════════════════════════════════════════════
    //  共用组件与热键页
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
        var status = _combatRoutine.TimelineStatus;
        var candidates = _combatRoutine.TimelineCandidates;
        var activeName = status.ActiveName ?? _combatRoutine.ActiveTimelineName;

        UiText.Label(App.Loc("combat.timeline_current", activeName ?? App.Loc("combat.none"))); // 当前时间轴：{0} / 无

        if (candidates.Count > 1)
        {
            var preview = activeName ?? candidates[0];
            UiLayout.Width(260f, () =>
            {
                using var combo = ImRaii.Combo(App.Loc("combat.timeline_select"), preview); // 选择时间轴
                if (!combo)
                    return;

                foreach (var candidate in candidates)
                {
                    var selected = string.Equals(candidate, activeName, StringComparison.Ordinal);
                    if (UiSelect.Selectable($"{candidate}##timeline-{candidate}", selected))
                        _combatRoutine.SelectTimeline(candidate);
                }
            });
        }

        if (ScaledButton.Draw(App.Loc("combat.timeline_reload"))) // 重载时间轴
            _combatRoutine.ReloadTimeline();

        UiLayout.SameLine(() =>
        {
            if (ScaledButton.Draw(App.Loc("combat.timeline_open_dir"))) // 打开时间轴目录
                OpenTimelinesDirectory(status.TimelinesRootDirectory);
        });

        UiLayout.SameLine(() =>
        {
            if (ScaledButton.Draw(App.Loc("combat.timeline_open_studio"))) // 打开时间轴编辑器
                OpenTimelineStudio(status);
        });

        UiLayout.SameLine(() =>
        {
            if (ScaledButton.Draw(App.Loc("combat.timeline_copy_recap"))) // 复制复盘给 AI
                ImGui.SetClipboardText(_combatRoutine.BuildTimelineRecapMarkdown());
        });

        if (!string.IsNullOrWhiteSpace(_studioLaunchError))
            StatusBadge.Warning(_studioLaunchError);

        if (!string.IsNullOrWhiteSpace(status.LastDiagnostic))
            UiText.Label(App.Loc("combat.timeline_load_error", status.LastDiagnostic)); // 时间轴加载失败：{0}

        if (status.ScriptState == TimelineScriptRuntimeState.Tripped)
            UiText.Label(App.Loc("combat.timeline_script_tripped", status.ScriptTripReason ?? string.Empty)); // 时间轴脚本已熔断：{0}
    }

    private void OpenTimelineStudio(TimelineRuntimeStatus status)
    {
        _studioLaunchError = null;
        var timelinesDir = !string.IsNullOrWhiteSpace(status.TimelinesRootDirectory)
            ? status.TimelinesRootDirectory
            : App.TimelinesDirectory;
        var skillsDir = App.TimelineSkillsDirectory;
        var cliDll = string.IsNullOrWhiteSpace(skillsDir)
            ? string.Empty
            : Path.Combine(skillsDir, "cli", "AEAssist4.Timeline.Validator.dll");
        var openBat = string.IsNullOrWhiteSpace(skillsDir)
            ? string.Empty
            : Path.Combine(skillsDir, "open-studio.bat");

        try
        {
            if (!string.IsNullOrWhiteSpace(timelinesDir))
                Directory.CreateDirectory(timelinesDir);

            ProcessStartInfo startInfo;
            if (!string.IsNullOrEmpty(cliDll) && File.Exists(cliDll))
            {
                startInfo = new ProcessStartInfo
                {
                    FileName = "dotnet",
                    WorkingDirectory = skillsDir,
                    UseShellExecute = true,
                };
                startInfo.ArgumentList.Add(cliDll);
                startInfo.ArgumentList.Add("studio");
            }
            else if (!string.IsNullOrEmpty(openBat) && File.Exists(openBat))
            {
                startInfo = new ProcessStartInfo
                {
                    FileName = openBat,
                    WorkingDirectory = skillsDir,
                    UseShellExecute = true,
                };
            }
            else
            {
                _studioLaunchError = App.Loc("combat.timeline_studio_missing", skillsDir); // 未找到时间轴编辑器（目录：{0}）
                CoreLogger.Warning($"Timeline Studio CLI not found under '{skillsDir}'.");
                return;
            }

            if (!string.IsNullOrWhiteSpace(timelinesDir))
            {
                startInfo.ArgumentList.Add("--timelines-dir");
                startInfo.ArgumentList.Add(timelinesDir);
            }

            var acrDir = _rotationManager.AcrRootDirectory;
            if (!string.IsNullOrWhiteSpace(acrDir) && Directory.Exists(acrDir))
            {
                startInfo.ArgumentList.Add("--acr-dir");
                startInfo.ArgumentList.Add(acrDir);
            }

            if (!string.IsNullOrWhiteSpace(status.ActiveFilePath) && File.Exists(status.ActiveFilePath))
            {
                if (status.ActiveFilePath.EndsWith(".encounter.json", StringComparison.OrdinalIgnoreCase))
                {
                    startInfo.ArgumentList.Add("--encounter");
                    startInfo.ArgumentList.Add(status.ActiveFilePath);
                }
                else if (status.ActiveFilePath.EndsWith(".job.json", StringComparison.OrdinalIgnoreCase))
                {
                    startInfo.ArgumentList.Add("--job");
                    startInfo.ArgumentList.Add(status.ActiveFilePath);
                }
            }

            using var _ = Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            _studioLaunchError = App.Loc("combat.timeline_studio_launch_failed", ex.Message); // 启动时间轴编辑器失败：{0}
            CoreLogger.Warning($"Failed to launch Timeline Studio: {ex.Message}");
        }
    }

    private static void OpenTimelinesDirectory(string rootDirectory)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
            return;

        try
        {
            Directory.CreateDirectory(rootDirectory);
            using var _ = Process.Start(new ProcessStartInfo
            {
                FileName = rootDirectory,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            CoreLogger.Warning($"Failed to open timelines directory '{rootDirectory}': {ex.Message}");
        }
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

    // 热键页：全部热键画成**一排图标格子**，附带录制与冲突提示。
    //
    // 为什么是格子而不是"一行文字 + 一个键位按钮"：热键说的是"按这个键做那件事"，
    // 那件事有图标（技能图标 / 作者声明的 Resources 图片），而图标的识别速度远高于标题文字。
    // 所以格子 = 图标 + 底部一枚**缩写**键位角标（`C+B`），标题与说明进 tooltip（`Tips`）。
    // 这条与浮层热键窗格是同一种格子（`HotkeyIconSkin`）：两处画出来必须是同一颗东西。
    //
    // 交互只占用鼠标的两个键，都写在 tooltip 里：
    //   * 左键 = 改键（进录制）；
    //   * 右键 = 启用/禁用（禁用后画灰，按下去不派发任何东西）。
    // 录制中的右键**仍然是取消**（与左键、Esc 同义）：录制是一个瞬时模式，此时用户想的就是退出。
    //
    // **这一页是唯一的改键入口，所以它列全部热键**：绑 `Mutation` 的那几条会同时以角标形式
    // 贴在它们控制的设置行上，但那枚角标是只读提示（画在设置行里，点它等于点设置），
    // 只列"贴不到控件上"的那几条，会让另外几条**根本没有地方能改键**。
    // 重复出现在两处不是问题：这里是"能改的地方"，设置行上的是"顺带告诉你它绑在哪"。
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

        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var available = ImGui.GetContentRegionAvail().X;
        var cursor = 0f;
        var onRow = false;
        foreach (var hotkey in definition.Hotkeys)
        {
            var recording = _hotkeyCapture.RecordingFor is { } recordingFor
                && string.Equals(recordingFor, hotkey.Key, StringComparison.Ordinal);
            var (enabled, chord) = ui.ReadHotkey(hotkey.Key);
            // 有图标就不写字（图标本身就是标签）；没有图标才退回标题文字。
            var icon = ResolveHotkeyIcon(ui, hotkey);
            var label = icon is null ? App.Loc(hotkey.LabelKey) : null; // 热键标题（由 ACR 声明）
            // 录制中角标只写一个省略号：此刻"按什么键"还没有答案，写旧键位会让人以为已经改好了。
            var badge = recording ? HotkeyRecordingBadge : HotkeyFormatter.Format(chord);
            var cell = HotkeyIconSkin.CellSize(label, badge);

            // 一行放不下就换行。宽度按当前这一格的**实际**宽度累加：长组合键的角标比图标宽，
            // 按图标宽切行会让最后一格压到窗口外。
            if (onRow && cursor + cell.X > available)
            {
                cursor = 0f;
                onRow = false;
            }
            else if (onRow)
            {
                ImGui.SameLine();
            }

            var pressed = _hotkeySkin.Draw(hotkey.Key, cell, icon, label, badge, enabled, recording,
                conflicts.Contains(hotkey.Key));
            var hovered = ImGui.IsItemHovered();
            var rightClicked = hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right);
            var inlineBound = inline.ContainsKey(hotkey.Key);

            if (recording)
            {
                // 录制中：左键、右键、Esc 都是放弃（Esc 先判，否则它会把录制目标绑成主键）。
                if (pressed || rightClicked || ImGui.IsKeyPressed(ImGuiKey.Escape))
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
            else if (pressed)
            {
                // 点一下进录制。同一时刻只录一条：`Begin` 会把上一条换掉，待录制的目标只有 `HotkeyCapture` 存。
                _hotkeyCapture.Begin(hotkey.Key);
            }
            else if (rightClicked)
            {
                // 冲突只提示、不拦人：硬拒绝会让"先把 A 改成 B、再把 B 改成 C"变得不可能。
                ui.SetHotkey(hotkey.Key, !enabled, chord);
            }

            if (hovered)
                ShowHotkeyTileTooltip(hotkey, chord, enabled, recording, conflicts.Contains(hotkey.Key), inlineBound);

            cursor += cell.X + spacing;
            onRow = true;
        }
    }

    // 录制中的角标。一个字面量（不是 i18n 键）：省略号在任何语言里都是同一件事，
    // 而排查时"这一格写着 …"比"这一格写着某语言的提示语"更容易被认出来。
    private const string HotkeyRecordingBadge = "…";

    // 格子的悬停说明：标题 + 键位（**全称**：缩写给角标看，悬停的人要的是"到底哪个键"）+ 状态。
    // `inlineBound` = 这条热键绑的是某个设置（它也会以角标形式出现在设置页那一行上）：
    // 那时多写一句"这枚键也贴在它控制的设置行上"，用户就能把两处看到的东西对上号。
    private static void ShowHotkeyTileTooltip(RotationHotkey hotkey, HotkeyChord chord, bool enabled, bool recording, bool conflict, bool inlineBound)
    {
        var text = $"{App.Loc(hotkey.LabelKey)}\n{HotkeyFormatter.Describe(chord)}"; // 热键标题（由 ACR 声明）
        text += "\n" + (recording
            ? App.Loc("combat.hotkey_recording") // 按下要绑定的键…（再点一次、Esc 或右键取消）
            : App.Loc("combat.hotkey_tile_hint")); // 左键改键，右键启用或禁用
        if (!enabled && !recording)
            text += "\n" + App.Loc("combat.overlay_hotkey_disabled"); // 已禁用：按下去不会派发
        if (conflict)
            text += "\n" + App.Loc("combat.hotkey_conflict"); // 与其他热键同键位
        if (inlineBound && !recording)
            text += "\n" + App.Loc("combat.hotkey_mutation_elsewhere"); // 这枚键也贴在它控制的设置行上，浮层开关窗格里同样能看到
        UiTooltip.ForLast(text);
    }

    // 共享纹理的 wrap 与句柄只保证当前绘制帧有效，不能按会话缓存。
    // 每次绘制重新取图，也让尚未加载完的图标在后续帧恢复，而不是永久退回文字。
    internal ImTextureID? ResolveHotkeyIcon(IRotationUiSession ui, RotationHotkey hotkey)
    {
        var actionId = HotkeyIconResolver.ActionIdFor(ui.Definition, ui.Catalog, hotkey.IconActionId, hotkey.Binding);
        return HotkeyIconResolver.Resolve(_icons, hotkey.IconFile, hotkey.IconId, actionId);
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

    private void DrawSchedulingPolicy()
    {
        ConfigCheckbox.Draw(App.Loc("combat.allow_triple_weave"), _configuration.CombatRoutine.AllowTripleWeave, allowTriple => // 允许第三插
        {
            _configuration.CombatRoutine.AllowTripleWeave = allowTriple;
            SaveConfiguration();
        });

        // 说明性文字只走 tooltip（`Tips`）：常驻一行会把它下面那一屏窗格列表往下推。
        UiTooltip.ForLast(App.Loc("combat.allow_triple_weave_hint")); // 开启后一次 GCD 里允许安排三个能力技…

        DrawFrameworkToggle(FrameworkCombatToggle.AutoMitigation);
        UiLayout.SameLine(() => DrawFrameworkToggle(FrameworkCombatToggle.Burst));
        UiLayout.SameLine(() => DrawFrameworkToggle(FrameworkCombatToggle.Aoe));
    }

    private void DrawFrameworkToggle(FrameworkCombatToggle toggle)
    {
        ConfigCheckbox.Draw(App.Loc(toggle.LabelKey), toggle.Read(_combatRoutine), value => // 框架开关名称
            toggle.Write(_combatRoutine, value));
        UiTooltip.ForLast(App.Loc(toggle.DescriptionKey)); // 框架开关说明
    }

    private void SaveConfiguration() => _configuration.Save(_pluginInterface);
}
