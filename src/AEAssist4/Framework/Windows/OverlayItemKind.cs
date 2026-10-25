using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Framework.Windows;

// 浮层上的一个项被画成哪一类。三分而不是"能画/不能画"两分：开关要画两态、动作只派发一次、
// 值类控件根本没有"按一下有确定后果"的语义（spec §6.8①：滑块要么只读像坏的、要么做成循环点像猜谜）。
public enum OverlayItemRenderKind : byte
{
    /// <summary>开关：画成两态按钮，点一下取反。</summary>
    Toggle,
    /// <summary>动作：点一下派发一次（`Button` 控件与全部热键）。</summary>
    Action,
    /// <summary>不画：值类控件那七个（`UiControlKind` 里除 Toggle/Button 之外的成员之一）。</summary>
    Omitted
}

// `UiControlKind` → 浮层渲染类别。
//
// 它必须是**纯函数**：三种画错的形态（值类控件被画成按钮 / 动作被静默吞掉 / 开关的正负画反）
// 在界面上都不报错、不打日志，声明面测试也全绿，所以判据只有离开 ImGui 才钉得住
// （网是 `OverlayItemKindTests`）。
internal static class OverlayItemKind
{
    // 八个 kind 逐个写出来，**没有兜底分支**——兜底那一行的症状是"将来新增一个控件类型，
    // 浮层上永远没有它，而没有任何东西说为什么"（这正是本变更之前的样子：判据是一句
    // `kind is Toggle or Button`，新增 kind 静默落进"不画"）。
    //
    // 用 `switch` 语句而不是不带 `_` 的 `switch` 表达式：表达式少一支会吃一条 CS8509 警告
    // （本仓的警告基线是"不新增"），语句则允许末尾那句显式的抛。抛比"安静地算成 Omitted"好：
    // 它只会在声明期/换会话时发生（`BuildItems`），日志里能看到，而不是浮层上少一格。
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
