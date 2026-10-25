using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AEAssist4.ImGuiEx.Primitives;

/// <summary>
/// 图片。一对一替换 <c>ImGui.Image</c>，尺寸走逻辑像素（内部乘 <c>GlobalScale</c>）。
/// </summary>
/// <remarks>
/// 只收"按尺寸画"这一种：调用点手里已经有纹理句柄（图标来自 <c>IMemApiTextures</c> 之类），
/// 这里只管画与缩放。路径加载、缓存、失败兜底都不在本库——那会把 Dalamud 的纹理服务拖进一个
/// 只说 ImGui 的库。
/// </remarks>
public static class UiImage
{
    /// <summary>按逻辑像素的边长画一张正方形图片。</summary>
    public static void Scaled(ImTextureID handle, float logicalSize)
    {
        var size = logicalSize * ImGuiHelpers.GlobalScale;
        ImGui.Image(handle, new Vector2(size, size));
    }
}
