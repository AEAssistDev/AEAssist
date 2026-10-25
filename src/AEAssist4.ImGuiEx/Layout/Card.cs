using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.ImGuiEx.Layout;

/// <summary>
/// 卡片式容器：圆角填充背景 + 细边框 + 可选标题（强调色竖条 + 标题 + 分隔线）。
/// 内容绘制在独立子窗口中，可用宽度被约束为卡片宽度减去左右内边距。
/// 背景/边框/标题画在父窗口 DrawList 上，始终垫在子窗口内容之下。
/// </summary>
/// <remarks>
/// 内容区子窗口的 ImGui ID 由 <see cref="MakeId"/> 从 <see cref="Id"/>（缺省取 <see cref="Label"/>）派生，
/// 而量到的高度按同一个 id 缓存在 <see cref="CardHeightCache"/>——**两者都不存在实例字段里**，
/// 因为调用方可以每帧 `new Card`（它的全部状态都在参数与缓存里）。
/// 实例字段的版本在"每帧新建"下表现为：ID 每帧都变（内容区滚动位置丢光）、高度恒为一行（内容被裁）。
/// </remarks>
public class Card
{
    /// <summary>卡片强调色（标题竖条、边框高亮）。</summary>
    public Vector4 AccentColor { get; set; } = new(0x9B / 255f, 0xA0 / 255f, 0xA8 / 255f, 1f);

    /// <summary>卡片背景色。</summary>
    public Vector4 BackgroundColor { get; set; } = new(0x1F / 255f, 0x22 / 255f, 0x28 / 255f, 1f);

    /// <summary>卡片标题（空字符串表示无标题）。</summary>
    public string Label { get; set; } = "";

    /// <summary>
    /// 卡片标识，决定内容区子窗口的 ImGui ID 与高度缓存的键。
    /// 空字符串时取 <see cref="Label"/>；两者都空时 <see cref="Draw"/> 会抛。
    /// 同一个窗口里两张**标题相同**的卡片必须显式给不同的 Id，否则它们会共用一个子窗口 ID。
    /// </summary>
    public string Id { get; set; } = "";

    /// <summary>卡片内容绘制回调。</summary>
    public Action ContentsAction { get; set; } = () => { };

    /// <summary>内容区最大高度；超过时在内容区内部滚动。0 表示不限制。</summary>
    public float BodyMaxHeight { get; set; }

    /// <summary>内容区最小高度；不足时卡片仍按此高度撑开。0 表示不限制。</summary>
    public float BodyMinHeight { get; set; }

    /// <summary>卡片左右内边距。</summary>
    public static float PadX => 10f * ImGuiHelpers.GlobalScale;

    /// <summary>卡片上下内边距。</summary>
    public static float PadY => 7f * ImGuiHelpers.GlobalScale;

    /// <summary>
    /// 卡片自身框架高度 = 上下内边距 + 可选标题行。
    /// 外层若要用 BodyMinHeight/BodyMaxHeight 让卡片铺满可用高度，需先扣除此值。
    /// </summary>
    public static float ChromeHeight(bool withLabel = false)
        => PadY * 2 + (withLabel ? ImGui.GetTextLineHeight() + 11f * ImGuiHelpers.GlobalScale : 0f);

    /// <summary>
    /// 由 id / label 派生内容区子窗口的 ImGui 标识。
    /// **纯函数**：不读 ImGui 状态、不带静态计数器，同一个 (id, label) 永远给出同一个字符串，
    /// 因而同一张卡片每帧拿到同一个 ImGui ID（ImGui 对同一个字符串算出同一个 64 位哈希）。
    /// </summary>
    /// <param name="id">显式标识；非空时优先。</param>
    /// <param name="label">标题；id 为空时用它。</param>
    /// <exception cref="InvalidOperationException">id 与 label 都为空——没有标识就没有稳定的 ID。</exception>
    public static string MakeId(string? id, string? label)
    {
        var key = !string.IsNullOrEmpty(id) ? id : label;

        // 没有标识的两种故障都只在运行时看得见：ID 每帧变（滚动位置丢），或者与同窗口另一张无名卡片
        // 撞 ID（ImGui 里出现两个同 ID 的子窗口）。所以在压任何栈之前就抛——此时抛出不会把 ImGui 栈
        // 留在半空，代价只是这一帧没有卡片。
        if (string.IsNullOrEmpty(key))
            throw new InvalidOperationException("Card needs a stable id: set Card.Id (or Card.Label) to a non-empty value.");

        return "###AECard/" + key;
    }

    /// <summary>绘制卡片。</summary>
    /// <exception cref="InvalidOperationException"><see cref="Id"/> 与 <see cref="Label"/> 都为空。</exception>
    public void Draw()
    {
        var cardId = MakeId(Id, Label);

        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var drawList = ImGui.GetWindowDrawList();
        var rounding = 10f * ImGuiHelpers.GlobalScale;
        var padX = PadX;
        var padY = PadY;

        var hasLabel = !string.IsNullOrEmpty(Label);
        var titleSize = hasLabel ? ImGui.CalcTextSize(Label) : Vector2.Zero;

        var bodyTop = start.Y + padY;
        float dividerY = 0;
        if (hasLabel)
        {
            dividerY = bodyTop + titleSize.Y + 5f * ImGuiHelpers.GlobalScale;
            bodyTop = dividerY + 6f * ImGuiHelpers.GlobalScale;
        }

        // 计算内容区高度：上一帧量到的高度（按 id 缓存）优先于"一行"
        var bodyHeight = MathF.Max(CardHeightCache.TryGet(cardId, out var cached) ? cached : 0f, ImGui.GetTextLineHeight());
        if (BodyMinHeight > 0 && bodyHeight < BodyMinHeight)
            bodyHeight = BodyMinHeight;
        var scrolling = BodyMaxHeight > 0 && bodyHeight > BodyMaxHeight;
        if (scrolling)
            bodyHeight = BodyMaxHeight;

        var childFlags = scrolling
            ? ImGuiWindowFlags.NoBackground
            : ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBackground;

        // 使用 ImRaii 保证栈安全
        ImGui.SetCursorScreenPos(new Vector2(start.X + padX, bodyTop));
        using var color = ImRaii.PushColor(ImGuiCol.ChildBg, Vector4.Zero);
        using var style = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        using var child = ImRaii.Child(cardId, new Vector2(width - padX * 2, bodyHeight), false, childFlags);
        if (child)
        {
            using var group = ImRaii.Group();
            ContentsAction();
            CardHeightCache.Remember(cardId, MathF.Max(
                ImGui.GetItemRectMax().Y - bodyTop + ImGui.GetScrollY(),
                ImGui.GetTextLineHeight()));
        }

        // 在父窗口 DrawList 上绘制卡片框架
        var cardEnd = new Vector2(start.X + width, bodyTop + bodyHeight + padY);

        // 背景
        drawList.AddRectFilled(start, cardEnd,
            ImGui.ColorConvertFloat4ToU32(BackgroundColor), rounding);

        // 边框
        drawList.AddRect(start, cardEnd,
            ImGui.ColorConvertFloat4ToU32(AccentColor with { W = 0.3f }), rounding);

        if (hasLabel)
        {
            // 标题文字
            drawList.AddText(new Vector2(start.X + padX, start.Y + padY),
                ImGui.ColorConvertFloat4ToU32(new Vector4(1, 1, 1, 1)), Label);

            // 分隔线
            drawList.AddLine(
                new Vector2(start.X + padX, dividerY),
                new Vector2(cardEnd.X - padX, dividerY),
                ImGui.ColorConvertFloat4ToU32(AccentColor with { W = 0.3f }));
        }
    }
}
