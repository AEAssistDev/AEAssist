using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;

namespace AEAssist4.Framework.Windows;

// 界面用的两套小字号字体：正文字体缩小着画会发虚，所以按 13 号、11 号各单独烘焙一套，交给界面库原尺寸绘制。
// 13 号覆盖正文的全部字形（说明文字、热键格标签）；11 号只烘焙英文与数字（键位角标），占用很小。
// 字体图集由 Dalamud 在后台烘焙，烘焙好之前界面库自动退回缩小绘制；离线模拟器没有字体图集，直接不注册。
internal sealed class UiFontHandles : IDisposable
{
    // 基本拉丁字符：空格到波浪号；以 0 结尾。
    [System.Diagnostics.CodeAnalysis.SuppressMessage("AEAssist4", "AEAS0011", Justification = "Immutable Dalamud FontAtlas glyph range table; never mutated.")]
    private static readonly ushort[] LatinRange = [0x20, 0x7E, 0];

    private readonly IFontHandle _small;
    private readonly IFontHandle _tiny;

    private UiFontHandles(IFontHandle small, IFontHandle tiny)
    {
        _small = small;
        _tiny = tiny;
        UiFont.UseHandles(small, tiny);
    }

    public static UiFontHandles? TryCreate(IUiBuilder uiBuilder)
    {
        var atlas = uiBuilder.FontAtlas;
        if (atlas is null)
            return null;

        var small = atlas.NewDelegateFontHandle(static toolkit =>
            toolkit.OnPreBuild(static build => build.AddDalamudDefaultFont(UiFont.SmallLogicalSize)));
        IFontHandle tiny;
        try
        {
            tiny = atlas.NewDelegateFontHandle(static toolkit =>
                toolkit.OnPreBuild(static build => build.AddDalamudDefaultFont(UiFont.TinyLogicalSize, LatinRange)));
        }
        catch
        {
            small.Dispose();
            throw;
        }
        return new UiFontHandles(small, tiny);
    }

    public void Dispose()
    {
        UiFont.UseHandles(null, null);
        _small.Dispose();
        _tiny.Dispose();
    }
}
