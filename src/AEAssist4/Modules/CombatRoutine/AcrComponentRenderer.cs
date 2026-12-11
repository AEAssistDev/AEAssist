using AEAssist4.Framework.Log;
using AEAssist4.Framework.Localization;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Windows;
using AEAssist4.Framework.Services;
using AEAssist4.ImGuiEx.Automation;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// ACR 作者面板的控件渲染器与辅助方法。全部 static，无状态（除缺失标签诊断缓存）。
/// 从 CombatRoutineModule 中提取，便于独立测试和复用。
/// </summary>
internal static class AcrComponentRenderer
{
    private const int MissingLabelDiagnosticCapacity = 32;
    private static readonly HashSet<string> MissingLabelKeys = new(StringComparer.Ordinal);
    private static readonly Queue<string> MissingLabelOrder = new();

    /// <summary>渲染 ACR 声明式控件列表。</summary>
    public static void DrawComponents(IRotationUiSession ui, IReadOnlyList<Contracts.UiControl> definitions, bool settings, IBindingDispatcher dispatcher)
    {
        var snapshot = settings ? ui.Snapshot.Settings : ui.Snapshot.Controls;
        // 热键贴行：只有 Mutation 档查得出来（它写的是一个设置）。`settings == true` 的私有设置页不显示——
        // 那里是"调参"，不是"打的时候要按的东西"。
        IReadOnlyDictionary<string, IReadOnlyList<string>> chords = settings
            ? new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
            : HotkeyBindingIndex.ChordsByControl(ui.Definition, key => HotkeyFormatter.Format(ui.ReadHotkey(key).Chord));
        foreach (var section in UiSections.Group(definitions))
        {
            // 段标题只是分隔与标签，不折叠：20 行控件分四段折叠是负收益（多四次点击换 20 行显隐）。
            if (section.Key is { } key)
            {
                UiLayout.Divider();
                UiText.Disabled(LocalizeLabel(key));
            }
            foreach (var definition in section.Controls)
                DrawOne(ui, snapshot, definition, settings, dispatcher, chords);
        }
    }

    /// <summary>按分段将 ACR 声明式控件分组渲染到独立 <see cref="Card"/> 容器中。</summary>
    public static void DrawComponentsInCards(
        IRotationUiSession ui,
        IReadOnlyList<Contracts.UiControl> definitions,
        bool settings,
        IBindingDispatcher dispatcher,
        string cardIdPrefix,
        string fallbackTitle)
    {
        if (definitions.Count == 0)
            return;

        var snapshot = settings ? ui.Snapshot.Settings : ui.Snapshot.Controls;
        IReadOnlyDictionary<string, IReadOnlyList<string>> chords = settings
            ? new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
            : HotkeyBindingIndex.ChordsByControl(ui.Definition, key => HotkeyFormatter.Format(ui.ReadHotkey(key).Chord));

        var sectionIndex = 0;
        foreach (var section in UiSections.Group(definitions))
        {
            var title = section.Key is { } key ? LocalizeLabel(key) : fallbackTitle;
            var controls = section.Controls;
            new Card
            {
                Id = $"{cardIdPrefix}-{ui.Owner.Rotation}-{sectionIndex}",
                Label = title,
                ContentsAction = () =>
                {
                    for (var i = 0; i < controls.Count; i++)
                        DrawOne(ui, snapshot, controls[i], settings, dispatcher, chords);
                },
            }.Draw();
            UiLayout.Spacer();
            sectionIndex++;
        }
    }

    private static void DrawOne(IRotationUiSession ui, SettingSnapshot snapshot, Contracts.UiControl definition, bool settings, IBindingDispatcher dispatcher, IReadOnlyDictionary<string, IReadOnlyList<string>> chords)
    {
        // 用 ImRaii 而不是手写 PushID/PopID：派发与写回都会走进别的代码，手工配对漏一处就是 ID 栈泄漏，
        // 而这种泄漏在没有 ImGui context 的无头测试里查不出来（进程级访问违例，连 catch 都走不到）。
        using var id = ImRaii.PushId($"rotation-ui-{ui.Owner.Rotation}-{definition.Key}");
        var label = LocalizeLabel(definition.LabelKey);
        var read = snapshot.Read(definition.Key, ExpectedKind(definition.Kind));
        if (definition.Kind == Contracts.UiControlKind.Button)
        {
            if (definition.Binding is { } binding && ScaledButton.Draw(label))
            {
                if (!dispatcher.Dispatch(binding, ui.SessionKey).Accepted)
                    UiText.Label(App.Loc("combat.authoring_request_rejected")); // 请求被拒绝
            }
        }
        else if (read.Kind == SettingReadStatus.Found)
        {
            var changed = definition.Kind switch
            {
                Contracts.UiControlKind.Toggle => DrawToggle(label, ref read),
                Contracts.UiControlKind.Select => DrawSelect(label, definition, ref read),
                Contracts.UiControlKind.Slider => DrawSlider(label, definition, ref read),
                Contracts.UiControlKind.Text => DrawText(label, ref read),
                Contracts.UiControlKind.Integer => DrawInteger(label, definition, ref read),
                Contracts.UiControlKind.OrderedUniqueList => DrawOrderedUniqueList(label, definition, ref read),
                Contracts.UiControlKind.StructuredList => DrawStructuredList(label, ref read),
                _ => false
            };
            if (changed)
            {
                var persisted = settings
                    ? ui.SetSetting(definition.Key, read.Value)
                    : ui.SetControl(definition.Key, read.Value);
                if (!persisted)
                    UiText.Label(App.Loc("combat.authoring_value_rejected")); // 值被拒绝
            }
        }
        else
            UiText.Label(App.Loc("combat.authoring_value_unavailable", label)); // 控件值不可用：{0}
        ShowDescription(definition);
        // 热键贴在它控制的开关同一行上（旧 QT 面板就是这么画的）：用户不用翻源码才知道有 Ctrl+D。
        // 画成**缩写的键位角标**（`C+D`）而不是一段灰字：键位是按键的代号，不是句子的一部分，
        // 画成牌子才和它描述的那个控件是一个整体（`KeyCap` 与浮层、热键页共用一份文字规则）。
        // 放在 ShowDescription 之后：那里面读的是 `IsItemHovered()`，先把 SameLine 插进去就会指向这段文本。
        if (chords.TryGetValue(definition.Key, out var controlChords))
            UiLayout.SameLine(() => DrawChordCaps(controlChords));
    }

    // 一行并排的键位角标。一个设置可以被**多条**热键驱动（爆发开 / 爆发关挂在同一个开关上），
    // 所以角标要能排成一串，而不是把键位拼成一句" / "分隔的文本。
    private static void DrawChordCaps(IReadOnlyList<string> chords)
    {
        for (var index = 0; index < chords.Count; index++)
        {
            if (index > 0)
                ImGui.SameLine();
            KeyCap.Draw(chords[index]);
        }
    }

    // 悬停说明只在鼠标真的落在控件上时弹。空键不弹：没有描述就该安静，而不是弹一个空框。
    private static void ShowDescription(Contracts.UiControl definition)
    {
        if (string.IsNullOrEmpty(definition.DescriptionKey))
            return;
        UiTooltip.ForLast(LocalizeLabel(definition.DescriptionKey));
    }

    /// <summary>
    /// ACR 作者面板的"设置未能保存"提示；四个持久化文件都正常时返回 null。
    /// 抽成纯函数是为了让它能被测试直接调用——面板里那一行只是把这个字符串画出来，而 ImGui
    /// 在没有 context 的无头测试进程里是进程级访问违例（连 catch 都走不到），测不了。
    /// </summary>
    internal static string? UnsavedSettingsNotice(IRotationUiSession ui)
    {
        var persistence = ui.Persistence;
        return DescribeFailure(persistence.Controls, RotationUiService.ControlPanelFile)
            ?? DescribeFailure(persistence.Settings, RotationUiService.PrivateSettingsFile)
            ?? DescribeFailure(persistence.Preferences, RotationUiService.HostPreferencesFile)
            ?? DescribeFailure(persistence.Hotkeys, RotationUiService.HotkeysFile);
    }

    private static string? DescribeFailure(AtomicJsonStoreState state, string file) => state.HasFailure ? $"{file} ({state.LastFailure})" : null;

    private static Contracts.SettingValueKind ExpectedKind(Contracts.UiControlKind kind) => kind switch
    {
        Contracts.UiControlKind.Toggle => Contracts.SettingValueKind.Bool,
        Contracts.UiControlKind.Select => Contracts.SettingValueKind.OptionKey,
        Contracts.UiControlKind.Slider => Contracts.SettingValueKind.FiniteDouble,
        Contracts.UiControlKind.Text => Contracts.SettingValueKind.Text,
        Contracts.UiControlKind.Integer => Contracts.SettingValueKind.Int64,
        Contracts.UiControlKind.OrderedUniqueList => Contracts.SettingValueKind.OrderedUniqueList,
        Contracts.UiControlKind.StructuredList => Contracts.SettingValueKind.CustomOpenerSteps,
        _ => default
    };

    // 数值类控件的固定宽度（逻辑像素），避免 DragInt/SliderFloat 占满整行显得空旷。
    private const float NumericWidgetWidth = 120f;

    private static bool DrawToggle(string label, ref SettingRead read)
    {
        var value = read.Value.Bool;
        var pressed = ImGui.Checkbox(label, ref value);
        if (UiAutomationProbe.Enabled)
            UiAutomationProbe.RecordLastItem(UiWidgetRole.Checkbox, label, isChecked: value);
        if (!pressed)
            return false;
        read = read with { Value = Contracts.SettingValue.FromBool(value) };
        return true;
    }

    private static bool DrawSelect(string label, Contracts.UiControl definition, ref SettingRead read)
    {
        var value = read.Value.Text!;
        var selectedLabel = value;
        for (var index = 0; index < definition.Options.Count; index++)
        {
            var option = definition.Options[index];
            if (string.Equals(value, option.Key, StringComparison.Ordinal))
            {
                selectedLabel = LocalizeLabel(option.LabelKey);
                break;
            }
        }
        // 选中项在 lambda 里算，写回留到 lambda 外：`read` 是 ref 参数，C# 不允许在 lambda 里碰它（CS1628）。
        string? picked = null;
        UiLayout.Width(200f, () =>
        {
            UiSelect.Combo(label, selectedLabel, () =>
            {
                foreach (var option in definition.Options)
                {
                    if (UiSelect.Selectable(LocalizeLabel(option.LabelKey), string.Equals(value, option.Key, StringComparison.Ordinal)))
                        picked = option.Key;
                }
            });
        });

        if (picked is null)
            return false;
        read = read with { Value = Contracts.SettingValue.FromOptionKey(picked) };
        return true;
    }

    private static bool DrawSlider(string label, Contracts.UiControl definition, ref SettingRead read)
    {
        var value = (float)read.Value.Number;
        var speed = SliderSpeed(definition);
        // 格式串由作者声明的 Step 决定（DragFormat），所以不能走 UiInput.DragFloat 的默认三位小数。
        var format = DragFormat(definition.Step);
        var changed = false;
        // DragFloat 而不是 SliderFloat：SliderFloat 没有步进，作者声明的 Step 会被丢掉。
        UiLayout.Width(NumericWidgetWidth, () => changed = UiInput.DragFloat(
            label, ref value, speed, (float)definition.Minimum, (float)definition.Maximum, format));
        if (!changed)
            return false;
        read = read with { Value = Contracts.SettingValue.FromFiniteDouble(value) };
        return true;
    }

    // 拖动速度与格式串是 `UiControl.Step` 的两个消费者，抽成纯函数才能被无头测试直接断言。
    //
    // 这段抽取的理由是"别再让它变回死字段"：`Step` 若没有读者（`DrawInteger` 硬编码 1f、
    // `DrawSlider` 用没有步进的 SliderFloat），作者写了 `step: 1_000` 也只会一格一格拖。
    // 浮点滑块的兜底速度取"范围的一百分之一"（作者没声明步长时的手感），整数控件至少 1。
    internal static float SliderSpeed(Contracts.UiControl definition)
        => definition.Step > 0
            ? (float)definition.Step
            : Math.Max((float)(definition.Maximum - definition.Minimum) / 100f, 0.01f);

    internal static float IntegerSpeed(Contracts.UiControl definition) => (float)Math.Max(definition.Step, 1);

    // 步长小数位格式常量：避免每帧通过字符串插值重复分配。
    private const string DragFormatZeroDecimals = "%.0f";
    private const string DragFormatOneDecimal = "%.1f";
    private const string DragFormatTwoDecimals = "%.2f";

    // 步长决定显示几位小数：步长 ≥1 零位、≥0.1 一位、否则两位。写死两位会让整数设置看起来像浮点。
    internal static string DragFormat(double step) => step >= 1
        ? DragFormatZeroDecimals
        : step >= 0.1
            ? DragFormatOneDecimal
            : DragFormatTwoDecimals;

    private static bool DrawText(string label, ref SettingRead read)
    {
        var value = read.Value.Text!;
        var changed = false;
        UiLayout.Width(200f, () => changed = UiInput.Text(label, ref value));
        if (!changed)
            return false;
        read = read with { Value = Contracts.SettingValue.FromText(value) };
        return true;
    }

    private static bool DrawInteger(string label, Contracts.UiControl definition, ref SettingRead read)
    {
        var value = (int)read.Value.Integer;
        var min = (int)definition.Minimum;
        var max = (int)definition.Maximum;
        // 拖动速度消费作者声明的 Step，所以作者写的 step 不会变成死字段。
        var speed = IntegerSpeed(definition);
        var changed = false;
        UiLayout.Width(NumericWidgetWidth, () => changed = UiInput.DragInt(label, ref value, speed, min, max));
        if (!changed)
            return false;
        read = read with { Value = Contracts.SettingValue.FromInt64(value) };
        return true;
    }

    // 有序列表画成"每行一项 + 上移/下移/移除三个按钮"。
    //
    // 写回只改 `read`，由 `DrawOne` 里既有的 `changed` 那条路去 `SetControl`——渲染器不直接写会话，
    // 否则 `ValidateValue` 与落盘排队都会被绕过（界面上看着改了，磁盘上还是旧值）。
    // 行身份用 `ImRaii.PushId` 而不是手写 `PushID`/`PopID`：手工配对漏一处就是 ID 栈泄漏，
    // 而这类泄漏在无头测试里查不出来（没有 ImGui context）。
    // 三个按钮的点击结果先落到局部 `next` 再统一写 `read`：`read` 是 ref 参数，lambda 里碰不到（CS1628）。
    private static bool DrawOrderedUniqueList(string label, Contracts.UiControl definition, ref SettingRead read)
    {
        var items = read.Value.Items ?? [];
        IReadOnlyList<string>? next = null;

        UiText.Label(label);
        for (var index = 0; index < items.Count; index++)
        {
            using var row = ImRaii.PushId($"{definition.Key}-{index}");
            // 显示选项声明里的中文标签而不是存储键：用户看到 `wanderer` 时没有任何线索知道那是哪首歌。
            UiText.Label(DisplayName(definition, items[index]));

            var at = index;
            UiLayout.SameLine(() =>
            {
                if (next is null && ScaledButton.Small(App.Loc("combat.list_move_up"))) // 上移
                    next = OrderedListEdit.Move(items, at, at - 1);
            });
            UiLayout.SameLine(() =>
            {
                if (next is null && ScaledButton.Small(App.Loc("combat.list_move_down"))) // 下移
                    next = OrderedListEdit.Move(items, at, at + 1);
            });
            UiLayout.SameLine(() =>
            {
                if (next is null && ScaledButton.Small(App.Loc("combat.list_remove"))) // 移除
                    next = OrderedListEdit.Remove(items, at);
            });

            // 点到任何一个按钮就当帧收工：后面那些行下一帧照旧画。
            if (next is not null)
                break;
        }

        if (next is null)
            return false;
        read = read with { Value = Contracts.SettingValue.FromOrderedUniqueList(next) };
        return true;
    }

    // 存储键 → 控件声明的显示名。查不到就退回原始键——不猜，也不藏：
    // 藏起来会让人以为设置里没有这一项，猜一个名字则更糟。
    private static string DisplayName(Contracts.UiControl definition, string item)
    {
        foreach (var option in definition.Options)
            if (string.Equals(option.Key, item, StringComparison.Ordinal))
                return LocalizeLabel(option.LabelKey);
        return item;
    }

    private static bool DrawStructuredList(string label, ref SettingRead read)
    {
        var steps = read.Value.OpenerSteps ?? [];
        // 结构化列表（起手序列）在宿主这一侧只有一行只读读数：真正的编辑入口在作者自己的 tab 里。
        UiText.Label($"{label}: {App.Loc("combat.list_step_count", steps.Count)}"); // 已配的步数
        return false;
    }

    internal static string LocalizeLabel(string key)
    {
        var label = App.Loc(key); // ACR 控件标签
        if (!string.Equals(label, key, StringComparison.Ordinal))
            return label;

        if (MissingLabelKeys.Add(key))
        {
            if (MissingLabelOrder.Count == MissingLabelDiagnosticCapacity)
                MissingLabelKeys.Remove(MissingLabelOrder.Dequeue());
            MissingLabelOrder.Enqueue(key);
            CoreLogger.Warning($"Missing ACR localization key: {key}");
        }
        return $"[{key}]";
    }
}
