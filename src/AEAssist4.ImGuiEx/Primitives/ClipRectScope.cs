using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace AEAssist4.ImGuiEx.Primitives;

/// <summary>
/// <see cref="ImDrawListPtr"/> 裁剪矩形的值类型 <c>using</c> 作用域：
/// 构造时压入局部或全屏裁剪矩形，释放时在任意早退或异常路径下无条件配对 <c>PopClipRect</c>。
/// </summary>
public readonly struct ClipRectScope : IDisposable
{
    private readonly ImDrawListPtr _drawList;
    private readonly bool _active;

    /// <summary>向指定绘制列表压入局部裁剪矩形。</summary>
    public ClipRectScope(
        ImDrawListPtr drawList,
        Vector2 clipRectMin,
        Vector2 clipRectMax,
        bool intersectWithCurrentClipRect = true)
    {
        _drawList = drawList;
        _active = !drawList.IsNull;
        if (_active)
            drawList.PushClipRect(clipRectMin, clipRectMax, intersectWithCurrentClipRect);
    }

    private ClipRectScope(ImDrawListPtr drawList, bool fullScreen)
    {
        _drawList = drawList;
        _active = fullScreen && !drawList.IsNull;
        if (_active)
            drawList.PushClipRectFullScreen();
    }

    /// <summary>向指定绘制列表压入全屏裁剪矩形作用域。</summary>
    public static ClipRectScope FullScreen(ImDrawListPtr drawList) => new(drawList, fullScreen: true);

    /// <summary>弹出当前裁剪矩形。</summary>
    public void Dispose()
    {
        if (_active)
            _drawList.PopClipRect();
    }
}
