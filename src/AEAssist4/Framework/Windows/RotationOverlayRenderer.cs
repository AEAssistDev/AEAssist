using System.Globalization;
using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Lifecycle;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
using AEAssist4.ImGuiEx.Primitives;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.Framework.Windows;

// 战斗浮层的渲染器：**一个服务、N 个裸 ImGui 窗口**，不是 `Window` 子类。
//
// 为什么不做 `Window`：窗格数量是**运行期数据**（作者声明几个就画几个），而 AEAS0005 要求
// `Window` 子类固定在 `Framework/Windows`、`internal sealed`、`[Service]` 注册——那样每多一格
// 就要多一个类型，作者声明面根本表达不出来。裸 `ImGui.Begin` 没有这个限制。
//
// 为什么它写在 `Framework/Windows`（本目录惯例是"不放模块专有的东西"）：它画的是当前 ACR 会话
// 自己那份布局，没有一份"框架级"的数据可以传进来。
//
// **窗格尺寸是自适应的**：每格用 `AlwaysAutoResize` 跟随内容，按钮尺寸由自己的文本或图标决定
// （`MeasureItem` 量出整格统一的格宽/格高）。用户能摆的只有位置、显隐、每行个数、透明度与锁定；
// "按钮多宽 / 字体多大"不再进布局存档——那些手动项只会让"内容变多之后装不下"变成用户的活。
//
// **它是第二个 `IFrameworkUpdate` 生产实现，而这与"每帧只有一个驱动入口"不冲突**：
// 那条规矩管的是**战斗决策**（`CombatRoutineFrameCoordinator` 一个入口，否则同一帧会有两套决策
// 各推一次）。本类的 `OnFrameworkUpdate` 只做一件事：把渲染器攒下的窗格位置节流后交给会话落盘。
// 它不读帧、不选意图、不提交动作，也不产生任何战斗结果——所以它是安全的。
// 落盘**必须**在这里、不能在 `Draw()` 里：`AtomicJsonStore.QueueSave` 的同步前段会
// `Directory.CreateDirectory` + `new FileStream`（`Framework/Services/AtomicJsonStore.cs`），
// 而 `Draw()` 跑在 ImGui 绘制路径上，那里做磁盘 I/O 会直接卡帧。
//
// **全文没有锁，这是结构保证而不是省略**：`Draw`（Dalamud 从框架线程抬起 `IUiBuilder.Draw`）
// 与 `OnFrameworkUpdate`（`App` 的每帧管线，同样在框架线程上）都只被框架线程调，所以那几份
// 可变的窗格状态（`_panes` / `_sessionLayout` / `_dirtySinceMs`）之间插不进第二个线程。
[Service]
internal sealed class RotationOverlayRenderer : IFrameworkUpdate
{
    // 布局落盘的节流间隔。拖动时每帧都会变化，而每帧写一次盘既没必要（用户还在拖）
    // 又会把写循环排满；500ms 是"松手之后很快就存下了"与"拖的过程中不刷盘"的交点。
    internal const long LayoutFlushThrottleMs = 500;

    // 热键的图标皮肤。三张边框图与旧框架 `SpellHelper.DrawSpellInfo` 用的是同一套贴图
    // （`Resources/Spells/Icon/`），按下高亮沿用旧框架的 600ms。
    private const string FrameFile = "iconframe.png";
    private const string DisabledFrameFile = "icona_frame_disabled.png";
    private const string ActiveFrameFile = "activeaction.png";
    private const long HotkeyActiveMs = 600;
    // "这个复唱就是当前 GCD"的判定容差（毫秒）：两者差得比这更小，就不把 GCD 画成冷却。
    private const float GcdCooldownToleranceMs = 250f;

    private readonly IRotationUiService _ui;
    private readonly IBindingDispatcher _dispatcher;
    private readonly IClock _clock;
    private readonly IMemApiIcon _icons;
    private readonly IMemApiAction _action;

    // 边框图/充能图只取一次：纹理服务有缓存，但每帧每格都排队去要一遍没有收益。
    // `_framesResolved` 让"取不到"也只试一次（取不到就退回没有边框的图标，不是每帧重试）。
    private bool _framesResolved;
    private ImTextureID? _frame;
    private ImTextureID? _frameDisabled;
    private ImTextureID? _frameActive;
    private bool _chargesResolved;
    private readonly ImTextureID?[] _chargeTextures = new ImTextureID?[4];
    // 刚按过的热键：键 -> 高亮截止时刻（`IClock` 单调毫秒）。只影响边框，不参与派发。
    private readonly Dictionary<string, long> _hotkeyActiveUntilMs = new(StringComparer.Ordinal);

    private readonly List<PaneState> _panes = [];
    private bool _hasSession;
    private PackageSessionKey _sessionKey;
    // 会话里那一份布局（最后一次读到的实例）。引用变化 = 别处改过它（设置页 / 重置位置），
    // 于是渲染器要采纳并把位置下发一次。**引用比较就够**：`ApplyOverlayLayout` 每次都换实例。
    private OverlayLayout? _sessionLayout;
    // 非空 = 内存里有还没落盘的位置改动；值是"第一次变脏"的时刻（`IClock` 的单调毫秒）。
    private long? _dirtySinceMs;

    public RotationOverlayRenderer(IRotationUiService ui, IBindingDispatcher dispatcher, IClock clock, IMemApiIcon icons,
        IMemApiAction action)
    {
        _ui = ui;
        _dispatcher = dispatcher;
        _clock = clock;
        _icons = icons;
        _action = action;
    }

    // 节流水位的落点。见类头：它只做落盘，不参与任何决策。
    public int Priority => UpdatePriorities.OverlayLayoutFlush;

    // `IUiBuilder.Draw` 的订阅点（`CoreEntry` 里 `+=` / `-=`）。
    public void Draw()
    {
        if (_ui.Current is not { } session)
        {
            // 没有当前 ACR 就什么都不画：浮层是"看着改"的控制面，没有内容时它只是一块
            // 挡住视野的空窗格。会话换掉时把缓存也丢掉，免得下一个 ACR 用上一个的窗格表。
            ForgetSession();
            return;
        }

        if (!_hasSession || session.SessionKey != _sessionKey)
            SyncSession(session);
        else
            AdoptSessionLayout(session.OverlayLayout);

        var layout = _sessionLayout;
        if (layout is null)
            return;

        // 逐个窗格画。**这里一个 LINQ、一个闭包都不建**：这是每帧路径。
        for (var index = 0; index < _panes.Count; index++)
        {
            var pane = _panes[index];
            // 隐藏的窗格整份不画（连位置都不读回）：用户把它关掉之后，"那一格现在在哪"
            // 不该继续被记录成他的选择。
            if (pane.Layout is not { Visible: true } windowLayout)
                continue;
            DrawPane(session, layout, pane, windowLayout);
        }
    }

    // 落盘：脏了且距第一次变脏 ≥ 500ms。**只在框架线程**（`IFrameworkUpdate` 保证）。
    public void OnFrameworkUpdate()
    {
        if (_dirtySinceMs is not { } dirtySince)
            return;
        if (_ui.Current is not { } session || !_hasSession || session.SessionKey != _sessionKey)
        {
            // 会话没了（重载 / 换 ACR）：这一份改动已经没有归属，丢掉而不是写给下一个会话。
            _dirtySinceMs = null;
            return;
        }
        if (_clock.ElapsedMs - dirtySince < LayoutFlushThrottleMs)
            return;

        _dirtySinceMs = null;
        session.ApplyOverlayLayout(BuildLayout());
    }

    // 会话换了：重建窗格表与项表，并把每个热键的图标解析一次。**只在换会话时做这些**（声明在
    // 会话生命周期里不变），不是每帧。项表在这里解析成"能画/不能画 + 有没有图标"，而不是每帧去
    // `Definition` 里翻。
    private void SyncSession(IRotationUiSession session)
    {
        _hasSession = true;
        _sessionKey = session.SessionKey;
        _panes.Clear();
        _sessionLayout = null;
        _dirtySinceMs = null;

        var controls = session.Definition.Controls;
        var hotkeys = session.Definition.Hotkeys;
        foreach (var pane in session.Panes)
        {
            var items = BuildItems(pane, controls, hotkeys);
            if (pane.Kind == OverlayPaneKind.Hotkeys)
                foreach (var item in items.Values)
                    ResolveIcon(session, item);
            _panes.Add(new PaneState(pane.Key, pane.TitleKey, items));
        }

        AdoptSessionLayout(session.OverlayLayout);
    }

    private void ForgetSession()
    {
        if (!_hasSession)
            return;
        _hasSession = false;
        _panes.Clear();
        _sessionLayout = null;
        _dirtySinceMs = null;
        // 高亮是按热键 key 记的；换会话后这些 key 属于上一个 ACR，留着只会让同名的键"一上来就亮"。
        _hotkeyActiveUntilMs.Clear();
    }

    // 采纳会话里那一份布局。位置/显隐与渲染器内存值不同 -> 记一次"要下发"，
    // 于是**存档值变了**（用户点了重置位置、或在设置页拖了位置）会在下一帧生效一次。
    private void AdoptSessionLayout(OverlayLayout layout)
    {
        if (ReferenceEquals(layout, _sessionLayout))
            return;
        _sessionLayout = layout;

        foreach (var pane in _panes)
        {
            if (FindPane(layout, pane.Key) is not { } row)
            {
                // 对不上只可能是"声明在会话中途变过"，而它在会话生命周期里是冻结的。
                // 真出现时按"要下发一次"处理，而不是每帧都用旧位置硬画。
                pane.PushGeometry = true;
                continue;
            }

            var changed = pane.Layout is not { } previous
                || row.X != previous.X || row.Y != previous.Y
                || row.Visible != previous.Visible
                || row.PerRow != previous.PerRow
                || !ReferenceEquals(row.Hidden, previous.Hidden);
            pane.Layout = row;
            if (changed)
                pane.PushGeometry = true;
        }
    }

    private void DrawPane(IRotationUiSession session, OverlayLayout layout, PaneState pane, OverlayPaneLayout windowLayout)
    {
        // 锁住 = 不可拖。**不锁**时不加 `NoMove`：位置由 ImGui 自己攒，我们只在必要时下发一次
        // （否则每帧 `Always` 会把用户的拖动当场覆盖掉）。
        // `AlwaysAutoResize` 让窗格按内容定尺寸；它同时意味着不能手动缩放，所以 `NoResize` 总是加着。
        var flags = ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoResize;
        if (windowLayout.Locked)
            flags |= ImGuiWindowFlags.NoMove;
        // 鼠标穿透：`NoInputs` 让整个窗口不吃输入——按钮点不动，窗格也拖不动。
        // 这与旧窗口的 `AllowClickthrough` 是同一件事的裸 ImGui 等价物，界面文案里必须说清。
        if (layout.Clickthrough)
            flags |= ImGuiWindowFlags.NoInputs;

        if (pane.PushGeometry)
        {
            // 只下发位置：尺寸交给内容。
            ImGui.SetNextWindowPos(new Vector2(windowLayout.X, windowLayout.Y), ImGuiCond.Always);
            pane.PushGeometry = false;
        }

        // 颜色与窗口都靠作用域配对：`using` 的退出顺序是窗口先 `End`、颜色后弹，与手写时一致。
        using var paneColors = PushPaneColors(layout.AccentColor, (float)windowLayout.Alpha);

        // 标题栏是**唯一**的拖动把手，所以 `TitleKey` 空串时的语义是"标题显示窗格 key"，
        // 不是"不画标题栏"（`NoTitleBar` 会让窗格锁死，用户再也拖不动它）。
        // `###` 之后那段才是窗口 ID：换语言、改标题文案都不该重置用户摆好的位置。
        var title = string.IsNullOrEmpty(pane.TitleKey) ? pane.Key : App.Loc(pane.TitleKey); // 浮层窗格标题（由 ACR 声明）
        using var window = UiWindow.Begin($"{title}###acr-overlay-{pane.Key}", flags);
        if (!window.Visible)
            return;

        // 先读回再画内容：拖动的结果要在**这一帧**就被记下来，否则松手那一刻的变化会晚一帧。
        ReadBackGeometry(pane, windowLayout);
        DrawItems(session, pane, layout, pane.Layout ?? windowLayout);
    }

    // 每帧把 ImGui 手里的位置读回来与内存值比。尺寸不读：它由内容决定，写回存档只会变成一份
    // 很快就对不上的快照。不同就更新内存并记脏时刻——落盘不在这里（见类头）。
    private void ReadBackGeometry(PaneState pane, OverlayPaneLayout current)
    {
        var position = ImGui.GetWindowPos();
        if (position.X == current.X && position.Y == current.Y)
            return;

        pane.Layout = current with { X = position.X, Y = position.Y };
        _dirtySinceMs ??= _clock.ElapsedMs;
    }

    private void DrawItems(IRotationUiSession session, PaneState pane, OverlayLayout layout, OverlayPaneLayout windowLayout)
    {
        var perRow = Math.Clamp(windowLayout.PerRow, OverlayLayoutLimits.MinPerRow, OverlayLayoutLimits.MaxPerRow);
        var hidden = pane.HiddenSetFor(windowLayout.Hidden);

        // 第一遍只数 + 量：整格统一尺寸，列才是齐的。量出来的宽度是**这一格最宽的那个元素**
        // 需要多少——窗格自适应之后，"元素需要多大就显示多大"的落点就在这里。
        var visibleCount = 0;
        var cell = Vector2.Zero;
        foreach (var key in windowLayout.Order)
        {
            if (hidden.Contains(key) || !pane.Items.TryGetValue(key, out var counted) || !counted.Renderable)
                continue;
            visibleCount++;
            var measured = MeasureItem(session, counted);
            if (measured.X > cell.X) cell.X = measured.X;
            if (measured.Y > cell.Y) cell.Y = measured.Y;
        }

        if (visibleCount == 0)
            return;

        var (_, columns) = OverlayGrid.Split(visibleCount, perRow);
        var slot = 0;
        foreach (var key in windowLayout.Order)
        {
            if (hidden.Contains(key) || !pane.Items.TryGetValue(key, out var item) || !item.Renderable)
                continue;

            if (slot % columns != 0)
                ImGui.SameLine();
            // 每个项一个 ID：两格声明了同一条标签时，ImGui 按标签文本做 ID 会让它们撞在一起
            // （点一个两个一起变），而 `##` 之后那段只算 ID、不显示。
            using (ImRaii.PushId(item.Key))
                DrawItem(session, item, cell, layout.AccentColor);
            slot++;
        }

        // 最后一行不满时用 `Dummy` 补齐到这一行的列数：不补的话每行按钮宽度不同，
        // 窗格会随着内容变化左右抽动。
        var remainder = slot % columns;
        if (remainder != 0)
        {
            for (var index = remainder; index < columns; index++)
            {
                ImGui.SameLine();
                UiLayout.Placeholder(cell);
            }
        }
    }

    // 一个项需要多大：有图标的热键是一个图标 + 底部键位条；其余按自己的两行文本量。
    // 量的是**屏幕像素**（`CalcTextSize` 与 `FramePadding` 都在这个坐标系里），
    // 所以 `ImGui.Button(label, size)` 直接收它、不再乘 `GlobalScale`。
    private static Vector2 MeasureItem(IRotationUiSession session, OverlayItem item)
    {
        if (item.IsHotkey && item.IconHandle is not null)
        {
            var scale = ImGuiHelpers.GlobalScale;
            var side = OverlayLayoutLimits.IconButtonSize * scale;
            // 宽度取"图标"与"底部键位条"的较大者：长组合键（`Ctrl+Shift+O`）比图标宽，
            // 按图标宽定格子会让文字压到旁边那一格上。
            var chordWidth = ImGui.CalcTextSize(HotkeyFormatter.Format(session.ReadHotkey(item.Key).Chord)).X + 2f * scale;
            return new Vector2(MathF.Max(side, chordWidth), side + ImGui.GetTextLineHeight() + 2f * scale);
        }

        return item.RenderKind switch
        {
            // 开关量**两态取大**：`On`/`Off` 或「开」/「关」宽度不同，按当前态量会让窗格宽度
            // 每次切换都抖一下。
            OverlayItemRenderKind.Toggle => MaxOf(MeasureText(ToggleLabel(item, true)), MeasureText(ToggleLabel(item, false))),
            _ when item.IsHotkey => MeasureText(HotkeyLabel(item, session.ReadHotkey(item.Key).Chord)),
            _ => MeasureText(LocalizeLabel(item.LabelKey)),
        };
    }

    private static Vector2 MaxOf(Vector2 left, Vector2 right)
        => new(MathF.Max(left.X, right.X), MathF.Max(left.Y, right.Y));

    private static Vector2 MeasureText(string text)
    {
        var padding = ImGui.GetStyle().FramePadding;
        var size = ImGui.CalcTextSize(text);
        return new Vector2(size.X + padding.X * 2f, size.Y + padding.Y * 2f);
    }

    private void DrawItem(IRotationUiSession session, OverlayItem item, Vector2 cell, double[] accent)
    {
        // 三分判据在 `Framework/Windows/OverlayItemKind.Classify`；这里只按分类画。`Omitted` 已经在
        // `DrawItems` 里被 `Renderable` 挡掉（网格连占位都不给它），所以 `default` 什么都不画：
        // 走到了就说明"网格数的"和"画的时候选的"不一致，那是一条第内部不变量，不该留半个按钮。
        switch (item.RenderKind)
        {
            case OverlayItemRenderKind.Toggle:
                DrawToggle(session, item, cell, accent);
                return;
            case OverlayItemRenderKind.Action:
                if (item.IsHotkey)
                    DrawHotkey(session, item, cell);
                else
                    DrawAction(session, item, cell);
                return;
            default:
                return;
        }
    }

    // 动作按钮（`UiControlKind.Button`）：派发它声明的 binding，与面板上那个按钮走**同一条**派发路径。
    private void DrawAction(IRotationUiSession session, OverlayItem item, Vector2 cell)
    {
        if (ImGui.Button(LocalizeLabel(item.LabelKey), cell) && item.Binding is { } binding)
            _dispatcher.Dispatch(binding, session.SessionKey);
        ShowControlTooltip(item);
    }

    // 开关：按一下取反。**两态文案 + 主色/灰两色**——状态不能只靠颜色：色觉不同的用户看不出
    // 主色与灰的差别，而"这个开关到底开没开"正是他下一发要不要按的东西。
    // **开关一律显示文本**（与热键用图标相对）：它管的是一个设置，不是一个技能。
    private void DrawToggle(IRotationUiSession session, OverlayItem item, Vector2 cell, double[] accent)
    {
        var on = ReadToggle(session, item);
        // 开/关两种配色是同一个作用域，`using` 一退就还原——以前那条 `finally { PopStyleColor(3) }` 的分支已经不用写。
        using var toggleColors = on ? PushEnabledColors(accent) : PushInactiveColors();
        if (ImGui.Button(ToggleLabel(item, on), cell))
            session.SetControl(item.Key, SettingValue.FromBool(!on));
        ShowControlTooltip(item);
    }

    private static bool ReadToggle(IRotationUiSession session, OverlayItem item)
    {
        var read = session.Snapshot.Controls.Read(item.Key, SettingValueKind.Bool);
        return read.Kind == SettingReadStatus.Found && read.Value.Bool;
    }

    private static string ToggleLabel(OverlayItem item, bool on)
    {
        var state = on
            ? App.Loc("combat.overlay_toggle_on") // 开
            : App.Loc("combat.overlay_toggle_off"); // 关
        return $"{LocalizeLabel(item.LabelKey)}\n{state}";
    }

    // 热键：**有图标就画图标**（技能图标或作者声明的 Resources 图片），没有图标才退回两行文本。
    // 图标来自 `ResolveIcon`（换会话时解析一次）；键位压在图标底部一条暗底上——图标是主信息，
    // 但"这个键怎么按"不能只藏在 tooltip 里。
    private void DrawHotkey(IRotationUiSession session, OverlayItem item, Vector2 cell)
    {
        var (enabled, chord) = session.ReadHotkey(item.Key);
        // 被禁用的热键画成灰：按下去不会派发任何东西，把它画得和能用的一样就是假信号
        // （与 `DrawToggle` 那一句灰是同一个语义，两处说法不同就会让用户去猜差别）。
        using var hotkeyColors = PushInactiveColors(!enabled);

        var pressed = item.IconHandle is { } icon
            ? DrawHotkeyIcon(item, icon, enabled, cell, HotkeyFormatter.Format(chord))
            : ImGui.Button(HotkeyLabel(item, chord), cell);

        if (pressed)
            session.InvokeHotkey(item.Key, candidate => CombatRoutineHotkeys.Dispatch(_dispatcher, session, candidate));
        ShowHotkeyTooltip(session, item);
    }

    // 图标按钮：先画一个同尺寸的按钮吃点击与悬停（图片本身不吃输入），再按**旧框架的图标皮肤**
    // 铺几层：
    //   ① 技能图标本体，四周留 10% 内边距（旧框架 `Draw` 是 `size * 0.1f` 起画、`size * 0.8f`）；
    //   ② 游戏原生边框（正常 / 禁用 / 刚按过的 `activeaction`），就是 `Resources/Spells/Icon/` 那三张；
    //   ③ 左下角冷却秒数、右下角充能层数（多充能技能才有）。
    // 冷却与充能只对"有单一动作"的热键成立（`ActionId != 0`）：命令 / 写设置的热键没有动作可读，
    // 它们本来也不该显示某个技能的 CD。
    private bool DrawHotkeyIcon(OverlayItem item, ImTextureID icon, bool enabled, Vector2 cell, string chord)
    {
        var pressed = ImGui.Button($"##{item.Key}", cell);
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var scale = ImGuiHelpers.GlobalScale;
        var side = OverlayLayoutLimits.IconButtonSize * scale;
        var drawList = ImGui.GetWindowDrawList();
        var iconMax = new Vector2(min.X + side, min.Y + side);

        // ① 图标本体：留出内边距，外圈由边框图补满。
        var inset = side * 0.1f;
        drawList.AddImage(icon, min + new Vector2(inset, inset), iconMax - new Vector2(inset, inset),
            Vector2.Zero, Vector2.One, 0xFFFFFFFFu);

        // ② 边框：按下高亮优先于"正常/禁用"——按下去那一刻要立刻有反馈，像旧框架的 0.5 秒激活态。
        EnsureFrameTextures();
        var frame = IsHotkeyActive(item.Key) ? _frameActive : enabled ? _frame : _frameDisabled;
        if (frame is { } frameHandle)
            drawList.AddImage(frameHandle, min, iconMax);

        // ③ 冷却与充能：数字压在左下角，充能层数在右下角。
        if (item.ActionId > 0)
        {
            // 有充能层时 `GetCooldownMs` 是 0（"还能放"），所以先读下一层。
            var remainingMs = _action.GetNextChargeMs(item.ActionId);
            if (remainingMs <= 0f)
                remainingMs = _action.GetCooldownMs(item.ActionId);
            // GCD 技能自己的"复唱"就是当前这一格 GCD：它每 2.5 秒都会非零，照着画会让每个 GCD
            // 图标上永远挂着一个 2 秒倒计时。旧框架 `DrawSpellInfo` 也是拿剩余量和 GCD 窗口比过才画。
            if (remainingMs > 0f && MathF.Abs(remainingMs - _action.GetRemainingGCDMs()) < GcdCooldownToleranceMs)
                remainingMs = 0f;
            if (remainingMs > 0f)
            {
                var seconds = ((int)MathF.Ceiling(remainingMs / 1000f)).ToString(CultureInfo.InvariantCulture);
                var position = new Vector2(min.X + 3f * scale, iconMax.Y - ImGui.GetTextLineHeight() - 2f * scale);
                // 数字要压在任意亮度的技能图上：先垫一层深色描影再画本体。
                drawList.AddText(position + new Vector2(scale, scale), 0xB0000000u, seconds);
                drawList.AddText(position, 0xFFFFFFFFu, seconds);
            }

            if (_action.MaxCharges(item.ActionId) > 1)
            {
                EnsureChargeTextures();
                var charges = (int)_action.CurrentCharges(item.ActionId);
                if (charges >= 0 && charges < _chargeTextures.Length && _chargeTextures[charges] is { } chargeHandle)
                {
                    var pip = side * 0.3f;
                    drawList.AddImage(chargeHandle,
                        new Vector2(iconMax.X - pip - 2f * scale, iconMax.Y - pip - 2f * scale),
                        new Vector2(iconMax.X - 2f * scale, iconMax.Y - 2f * scale));
                }
            }
        }

        // 底部键位条。文字可能比格子宽（长组合键）：居中不了就贴左，宁可出一点也胜过截断。
        var lineHeight = ImGui.GetTextLineHeight();
        var stripTop = max.Y - lineHeight - scale;
        drawList.AddRectFilled(new Vector2(min.X, stripTop), max, 0xC0000000u);
        var textWidth = ImGui.CalcTextSize(chord).X;
        var textX = min.X + MathF.Max(scale, (max.X - min.X - textWidth) * 0.5f);
        drawList.AddText(new Vector2(textX + scale, stripTop + scale), 0xB0000000u, chord);
        drawList.AddText(new Vector2(textX, stripTop), 0xFFFFFFFFu, chord);

        if (ImGui.IsItemHovered())
            drawList.AddRect(min, iconMax, ImGui.GetColorU32(ImGuiCol.ButtonHovered), ImGui.GetStyle().FrameRounding);

        if (pressed)
            _hotkeyActiveUntilMs[item.Key] = _clock.ElapsedMs + HotkeyActiveMs;

        return pressed;
    }

    private bool IsHotkeyActive(string key)
        => _hotkeyActiveUntilMs.TryGetValue(key, out var until) && _clock.ElapsedMs < until;

    // 三张边框图各取一次。取不到就保持 null：没有边框的图标仍然能按，皮肤不该是功能的前提。
    private void EnsureFrameTextures()
    {
        if (_framesResolved)
            return;
        _framesResolved = true;
        _frame = LoadIconSkinTexture(FrameFile);
        _frameDisabled = LoadIconSkinTexture(DisabledFrameFile);
        _frameActive = LoadIconSkinTexture(ActiveFrameFile);
    }

    private void EnsureChargeTextures()
    {
        if (_chargesResolved)
            return;
        _chargesResolved = true;
        for (var index = 0; index < _chargeTextures.Length; index++)
            _chargeTextures[index] = LoadIconSkinTexture($"Charge{index}.png");
    }

    private ImTextureID? LoadIconSkinTexture(string fileName)
    {
        var path = Path.Combine(App.BaseDirectory, "Resources", "Spells", "Icon", fileName);
        return _icons.TryGetTexture(path, out var texture) && texture is not null ? texture.Handle : null;
    }

    private static string HotkeyLabel(OverlayItem item, HotkeyChord chord)
        => $"{LocalizeLabel(item.LabelKey)}\n{HotkeyFormatter.Format(chord)}";

    // 控件的悬停说明。**长标签的唯一出路**：按钮宽度由内容决定，但一列里的统一格可能在
    // 更长的兄弟项出现前就定下了；tooltip 里是完整的 `App.Loc(LabelKey)`；有 `DescriptionKey` 就多一行。
    private static void ShowControlTooltip(OverlayItem item)
    {
        var label = LocalizeLabel(item.LabelKey);
        var description = LocalizeLabel(item.DescriptionKey ?? string.Empty);
        if (label.Length == 0 && description.Length == 0)
            return;
        UiTooltip.ForLast(description.Length == 0 ? label : $"{label}\n{description}");
    }

    // 热键的悬停说明：标签 + 键位（用户要知道按什么），再加两条只在真成立时才出现的事实——
    // 被禁用（按下去不会派发）与长按重复（Pulse：按住会连发）。
    private static void ShowHotkeyTooltip(IRotationUiSession session, OverlayItem item)
    {
        // 悬停判据留在前面：`ReadHotkey` 每项每帧都会走一遍会话，没悬停时不该为一段看不见的文本付这笔钱。
        if (!ImGui.IsItemHovered())
            return;
        var (enabled, chord) = session.ReadHotkey(item.Key);
        var text = $"{LocalizeLabel(item.LabelKey)}\n{HotkeyFormatter.Format(chord)}";
        if (!enabled)
            text += "\n" + App.Loc("combat.overlay_hotkey_disabled"); // 已禁用：按下去不会派发
        if (item.RepeatIntervalMs > 0)
            text += "\n" + App.Loc("combat.overlay_hotkey_repeat", item.RepeatDelayMs, item.RepeatIntervalMs); // 长按重复：{0}ms 后开始，此后每 {1}ms
        UiTooltip.ForLast(text);
    }

    // 控件/热键的标签：作者写的是 i18n 键，这里代查。空键原样返回（作者写空串就是没写）。
    private static string LocalizeLabel(string labelKey) => string.IsNullOrEmpty(labelKey) ? string.Empty : App.Loc(labelKey); // 控件/项标签（由 ACR 声明）

    // 主色派生的六条 + 背景不透明度。**主色只在布局文件里有一份**（per-ACR），派生规则也只在
    // 这一处，否则"同一个主色"在设置页与浮层上会长得不一样。
    // 返回值是 `ImRaii` 的颜色作用域：退出时按它自己记的条数弹回，**没有"7"这个数要人记**。
    private static ImRaii.ColorDisposable PushPaneColors(double[] accent, float alpha)
    {
        var red = (float)accent[0];
        var green = (float)accent[1];
        var blue = (float)accent[2];
        return UiColors
            .Push(ImGuiCol.WindowBg, new Vector4(0f, 0f, 0f, Math.Clamp(alpha, (float)OverlayLayoutLimits.MinAlpha, (float)OverlayLayoutLimits.MaxAlpha)))
            .Push(ImGuiCol.Header, Shade(red, green, blue, 0.8f))
            .Push(ImGuiCol.Button, Shade(red, green, blue, 0.55f))
            .Push(ImGuiCol.ButtonHovered, Shade(red, green, blue, 0.75f))
            .Push(ImGuiCol.ButtonActive, Shade(red, green, blue, 1.0f))
            .Push(ImGuiCol.Border, Shade(red, green, blue, 0.4f))
            // 文字往白里提：直接用主色当字色在深底上读不清，而浮层上的字是"打的时候要看清"的东西。
            .Push(ImGuiCol.Text, new Vector4(0.85f + 0.15f * red, 0.85f + 0.15f * green, 0.85f + 0.15f * blue, 1f));
    }

    private static Vector4 Shade(float red, float green, float blue, float scale)
        => new(red * scale, green * scale, blue * scale, 1f);

    // 开着的开关用主色的亮档：与旁边那些关着的按钮一眼分得开。
    private static ImRaii.ColorDisposable PushEnabledColors(double[] accent)
    {
        return UiColors
            .Push(ImGuiCol.Button, Shade((float)accent[0], (float)accent[1], (float)accent[2], 1.0f))
            .Push(ImGuiCol.ButtonHovered, Shade((float)accent[0], (float)accent[1], (float)accent[2], 1.15f))
            .Push(ImGuiCol.ButtonActive, Shade((float)accent[0], (float)accent[1], (float)accent[2], 0.9f));
    }

    // "这一格现在不生效"的灰：**关着的开关**与**被禁用的热键**共用一份——
    // 两处的语义是同一句"按下去不会改变任何东西"，画成两种灰只会让用户去猜差别。
    // `condition` 一路传给 `PushColor`：它为假时三条都不压、`Dispose` 自然也不弹。
    private static ImRaii.ColorDisposable PushInactiveColors(bool condition = true)
    {
        return UiColors
            .Push(ImGuiCol.Button, new Vector4(0.22f, 0.22f, 0.22f, 1f), condition)
            .Push(ImGuiCol.ButtonHovered, new Vector4(0.26f, 0.26f, 0.26f, 1f), condition)
            .Push(ImGuiCol.ButtonActive, new Vector4(0.30f, 0.30f, 0.30f, 1f), condition);
    }

    // 从渲染器内存值拼一份布局交给会话落盘。窗格顺序与声明序一致（reconcile 的产物就是这样）。
    private OverlayLayout BuildLayout()
    {
        var rows = new OverlayPaneLayout[_panes.Count];
        for (var index = 0; index < _panes.Count; index++)
            rows[index] = _panes[index].Layout!;
        return _sessionLayout! with { Panes = rows };
    }

    private static OverlayPaneLayout? FindPane(OverlayLayout layout, string key)
    {
        for (var index = 0; index < layout.Panes.Count; index++)
            if (string.Equals(layout.Panes[index].PaneKey, key, StringComparison.Ordinal))
                return layout.Panes[index];
        return null;
    }

    // 一项能不能画、以及画它需要什么。**值类控件不进浮层**（spec §6.8①：滑块要么只读像坏的、
    // 要么做成循环点像猜谜），声明里列了则静默不画 + 一条 Debug 让作者查得到——
    // 静默不画又不打日志的话，"我声明了但浮层上没有"没有任何线索。
    //
    // 三分判据在 `Framework/Windows/OverlayItemKind.Classify`（纯函数、无头可测），这里只做"查声明"。
    //
    // `internal` 是为了让那条判据能被无头断言（`OverlayItemKindTests`）：它只在换会话时跑一次，
    // 不在每帧热路径上，所以放开可见性没有性能含义。
    internal static Dictionary<string, OverlayItem> BuildItems(OverlayPane pane, IReadOnlyList<UiControl> controls, IReadOnlyList<RotationHotkey> hotkeys)
    {
        var items = new Dictionary<string, OverlayItem>(pane.ItemKeys.Count, StringComparer.Ordinal);
        foreach (var key in pane.ItemKeys)
        {
            if (pane.Kind == OverlayPaneKind.Hotkeys)
            {
                var hotkey = FindHotkey(hotkeys, key);
                items[key] = hotkey is null
                    ? OverlayItem.Unrenderable(key)
                    // 热键与 `Button` 控件同属"按一下派发一次"；`IsHotkey` 是渲染上的区别（图标 + 键位）。
                    // binding 留着给 `ResolveIcon` 用：`PriorityRequest` 能从这里反查到动作 id。
                    : new OverlayItem(key, OverlayItemRenderKind.Action, hotkey.LabelKey, hotkey.Binding, isHotkey: true)
                    {
                        RepeatDelayMs = hotkey.RepeatDelayMs,
                        RepeatIntervalMs = hotkey.RepeatIntervalMs,
                        IconFile = hotkey.IconFile,
                        IconId = hotkey.IconId,
                    };
                continue;
            }

            if (FindControl(controls, key) is not { } control)
            {
                items[key] = OverlayItem.Unrenderable(key);
                continue;
            }

            var kind = OverlayItemKind.Classify(control.Kind);
            // 一条按 (paneKey, itemKey) 门控的 Debug：两个键都在消息里，作者才能一眼找到是哪一格的哪一项。
            // 它**不需要限流**：`BuildItems` 只在换会话时跑一次（不是每帧），值类控件声明了也不会刷屏。
            if (kind == OverlayItemRenderKind.Omitted)
                CoreLogger.Debug($"Overlay pane '{pane.Key}' lists a value control '{key}' ({control.Kind}); value controls are not drawn on the overlay.");
            items[key] = new OverlayItem(key, kind, control.LabelKey, control.Binding, isHotkey: false)
            {
                DescriptionKey = control.DescriptionKey,
            };
        }
        return items;
    }

    // 解析一个热键的图标。取值顺序就是作者能声明的顺序：
    //   ① `IconFile`（宿主 `Resources/` 下的相对路径）——起手/预设这类没有单一技能的动作；
    //   ② `IconId`（游戏图标 id）；
    //   ③ `PriorityRequest` 绑定指向的动作的规范 id → 游戏技能图标；药水的规范 id 是 0（由宿主按
    //      玩家配置解析），所以药水必须自己写 `IconFile`。
    // 三条都取不到就保持 null：`DrawHotkey` 退回文本，图标**只是展示层**，取不到不影响派发。
    //
    // 顺带记下动作 id：图标皮肤上的冷却秒数与充能层数都挂在它上面，而它是"声明"的一部分
    // （同一个热键永远对应同一个动作），所以只在换会话时算一次，不每帧从 binding 反查。
    private void ResolveIcon(IRotationUiSession session, OverlayItem item)
    {
        if (!item.IsHotkey || !item.Renderable)
            return;

        if (item.Binding is { Kind: BindingKind.PriorityRequest } request)
            item.ActionId = CanonicalIdFor(session.Definition, session.Catalog, request);

        if (!string.IsNullOrEmpty(item.IconFile))
        {
            // 声明阶段已经拒绝绝对路径与 `..`（`InvalidIconFile`），这里只管拼接。
            var path = Path.Combine(App.BaseDirectory, "Resources", item.IconFile);
            if (_icons.TryGetTexture(path, out var fileTexture) && fileTexture is not null)
            {
                item.IconHandle = fileTexture.Handle;
                return;
            }
        }

        if (item.IconId > 0 && _icons.GetIconTexture((int)item.IconId, out var iconTexture) && iconTexture is not null)
        {
            item.IconHandle = iconTexture.Handle;
            return;
        }

        if (item.ActionId > 0
            && _icons.GetActionTexture(item.ActionId, out var actionTexture) && actionTexture is not null)
        {
            item.IconHandle = actionTexture.Handle;
        }
    }

    // `PriorityRequest` 的 SourceKey → 模板 → 动作键 → 目录里的规范 id。任何一跳落空就返回 0
    // （0 是"这个热键没有单一动作"的诚实答案，不是错误）。
    //
    // `internal` 是为了让这条"技能 id → 图标"的判据能在无头进程里直接断言：走 `ResolveIcon` 的话
    // 要一份真会话 + 真纹理服务，而这条规则本身与渲染无关。
    internal static uint CanonicalIdFor(RotationUi definition, ActionCatalog catalog, Binding binding)
    {
        if (binding.Kind != BindingKind.PriorityRequest)
            return 0;

        var templates = definition.PriorityRequests;
        for (var index = 0; index < templates.Count; index++)
        {
            if (!string.Equals(templates[index].SourceKey, binding.Name, StringComparison.Ordinal))
                continue;
            var actionKey = templates[index].ActionKey;
            var entries = catalog.Entries;
            for (var entryIndex = 0; entryIndex < entries.Count; entryIndex++)
                if (entries[entryIndex].Key.Equals(actionKey))
                    return entries[entryIndex].CanonicalId;
            return 0;
        }
        return 0;
    }

    private static UiControl? FindControl(IReadOnlyList<UiControl> controls, string key)
    {
        for (var index = 0; index < controls.Count; index++)
            if (string.Equals(controls[index].Key, key, StringComparison.Ordinal))
                return controls[index];
        return null;
    }

    private static RotationHotkey? FindHotkey(IReadOnlyList<RotationHotkey> hotkeys, string key)
    {
        for (var index = 0; index < hotkeys.Count; index++)
            if (string.Equals(hotkeys[index].Key, key, StringComparison.Ordinal))
                return hotkeys[index];
        return null;
    }

    // 一个窗格的渲染器侧状态：项表（换会话才有）、当前几何、要不要下发一次。
    private sealed class PaneState(string key, string titleKey, Dictionary<string, OverlayItem> items)
    {
        public string Key { get; } = key;
        public string TitleKey { get; } = titleKey;
        public Dictionary<string, OverlayItem> Items { get; } = items;
        // 当前内存里的那一条布局。换实例 = 用户拖过它（或采纳了别处的改动）。
        public OverlayPaneLayout? Layout { get; set; }
        // 下一帧要不要用 `ImGuiCond.Always` 下发一次位置。
        public bool PushGeometry { get; set; }
        // `Hidden` 的快速判据：只在来源列表换实例时重建（设置页改显隐会换实例）。
        private IReadOnlyList<string>? _hiddenSource;
        private HashSet<string> _hidden = new(StringComparer.Ordinal);

        public HashSet<string> HiddenSetFor(IReadOnlyList<string> hidden)
        {
            if (ReferenceEquals(hidden, _hiddenSource))
                return _hidden;
            _hiddenSource = hidden;
            _hidden = new HashSet<string>(hidden, StringComparer.Ordinal);
            return _hidden;
        }
    }

    // 一个项：键、画成哪一类、画它需要什么。`Omitted` 的项也留在表里，只是画的时候跳过
    // （留着是为了让"声明了但画不出来"在项表里可数——网格数的是"画得出来的"，不是总数）。
    internal sealed class OverlayItem(string key, OverlayItemRenderKind renderKind, string labelKey, Binding? binding, bool isHotkey)
    {
        public string Key { get; } = key;
        public OverlayItemRenderKind RenderKind { get; } = renderKind;
        // "画不画"是三分判据的派生值：`Omitted` 的那一类在网格里连占位都不该有。
        public bool Renderable => RenderKind != OverlayItemRenderKind.Omitted;
        public string LabelKey { get; } = labelKey;
        public Binding? Binding { get; } = binding;
        public bool IsHotkey { get; } = isHotkey;
        public string? DescriptionKey { get; init; }
        // 热键的长按重复声明，只用于 tooltip 的说明文字（渲染侧不实现重复，那是会话的语义）。
        public int RepeatDelayMs { get; init; }
        public int RepeatIntervalMs { get; init; }
        // 图标声明（换会话时抄自热键声明）与解析出来的纹理句柄（解析失败为 null = 画文本）。
        public string? IconFile { get; init; }
        public uint IconId { get; init; }
        public ImTextureID? IconHandle { get; set; }
        // 这个热键指向的动作规范 id（`PriorityRequest` 才有；命令 / 写设置是 0）。图标皮肤读它取
        // 冷却与充能——没有动作的热键显示冷却就成了编出来的信息。
        public uint ActionId { get; set; }

        // 声明里查不到的键（作者删了声明、布局存档里还留着）：不可画，原因不是"值类控件不进浮层"，
        // 而是"这一项已经不存在"——所以它不是 `Omitted`，只是 `Renderable` 为假。
        public static OverlayItem Unrenderable(string key)
            => new(key, OverlayItemRenderKind.Omitted, string.Empty, binding: null, isHotkey: false);
    }
}
