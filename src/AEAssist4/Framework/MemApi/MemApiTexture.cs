using Dalamud.Interface.Textures.TextureWraps;

namespace AEAssist4.Framework.MemApi;

// 纹理 MemApi 适配器。
internal sealed class MemApiTexture : IMemApiTexture
{
    private readonly IDalamudTextureWrap _wrap;

    internal MemApiTexture(IDalamudTextureWrap wrap)
    {
        _wrap = wrap;
    }

    public nint ImGuiHandle => (nint)_wrap.Handle.Handle;

    public int Width => _wrap.Width;

    public int Height => _wrap.Height;

    public void Dispose()
    {
        // ISharedImmediateTexture.GetWrapOrEmpty() 返回的是共享缓存 wrap，调用方不持有所有权，因此这里不释放底层。
    }
}
