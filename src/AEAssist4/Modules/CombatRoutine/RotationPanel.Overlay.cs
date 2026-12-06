using System.Numerics;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Windows;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.CombatRoutine;

// RotationPanel 的浮层配置页分段：管理全局主色/不透明度/鼠标穿透以及各窗格的位置、显隐与项排序。
internal sealed partial class RotationPanel
{
    // 浮层页：全局一节（主色 / 不透明度 / 鼠标穿透 / 全部显示·全部隐藏）+ 每个窗格一节。
    //
    // 所有编辑都走 `OverlayLayoutEdit` 那三个纯函数：页面不就地改 record、也不自己算新旧值，
    // 于是"点了按钮到底改了什么"由那三个纯函数决定，页面这一半只负责摆控件。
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
        // 这句不是客套：穿透开着时浮层真的不吃鼠标（`NoInputs`），而用户的第一反应是"按钮坏了"。
        // 说明性文字一律走 tooltip（`Tips`），不占版面——常驻一行会把下面的窗格列表往下推。
        UiTooltip.ForLast(App.Loc("combat.overlay_clickthrough_hint")); // 穿透开着时浮层上的按钮点不动，窗格也拖不动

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
    // 顺序与显隐都是**用户改过的东西**：reconcile 只在新键出现时往末尾追加，被去掉的静默退出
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
        if (FrameworkCombatToggle.FindOverlayToggle(itemKey, ui.Definition.Controls, ui.Definition.Hotkeys) is { } toggle)
            return App.Loc(toggle.LabelKey); // 框架开关的标签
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
}
