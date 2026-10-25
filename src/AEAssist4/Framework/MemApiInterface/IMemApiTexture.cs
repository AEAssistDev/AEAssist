namespace AEAssist4.Framework.MemApi;
// 纹理 MemApi 接口。

public interface IMemApiTexture : IDisposable
{
    /// <summary>ImGui 纹理句柄</summary>
    nint ImGuiHandle { get; }

    /// <summary>纹理宽度</summary>
    int Width { get; }

    /// <summary>纹理高度</summary>
    int Height { get; }
}
