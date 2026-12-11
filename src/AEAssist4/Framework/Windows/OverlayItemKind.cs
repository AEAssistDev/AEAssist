using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Framework.Windows;

// 浮层上的一个项被画成哪一类。三分而不是"能画/不能画"两分：开关要画两态、动作只派发一次、
// 值类控件根本没有"按一下有确定后果"的语义（滑块要么只读像坏的、要么做成循环点像猜谜）。
public enum OverlayItemRenderKind : byte
{
    /// <summary>开关：画成两态按钮，点一下取反。</summary>
    Toggle,
    /// <summary>动作：点一下派发一次（`Button` 控件与全部热键）。</summary>
    Action,
    /// <summary>不画：值类控件那七个（`UiControlKind` 里除 Toggle/Button 之外的成员之一）。</summary>
    Omitted
}

// UiControlKind → 浮层渲染类别纯函数。
internal static class OverlayItemKind
{
    // 显式穷举全部 UiControlKind（不使用 _ 兜底），新增未分类控件时在构建期及时抛异常暴露，而非静默遗漏。
    internal static OverlayItemRenderKind Classify(UiControlKind kind)
    {
        switch (kind)
        {
            case UiControlKind.Toggle:
                return OverlayItemRenderKind.Toggle;
            case UiControlKind.Button:
                return OverlayItemRenderKind.Action;
            // 七个值类控件：没有"按一下有确定后果"的语义，浮层上静默不画（值在面板上改）。
            case UiControlKind.Select:
            case UiControlKind.Slider:
            case UiControlKind.Text:
            case UiControlKind.Integer:
            case UiControlKind.OrderedUniqueList:
            case UiControlKind.StructuredList:
                return OverlayItemRenderKind.Omitted;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind,
                    "Unknown UiControlKind: classify it before drawing it on the overlay.");
        }
    }
}
