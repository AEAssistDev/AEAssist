using AEAssist4.Framework.Di;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;

namespace AEAssist4.Framework.MemApi;

// 纹理集合 MemApi 适配器。
[Service(typeof(IMemApiTextures))]
internal sealed class MemApiTextures : IMemApiTextures
{
    private readonly ITextureProvider _textureProvider;

    public MemApiTextures(ITextureProvider textureProvider)
    {
        _textureProvider = textureProvider;
    }

    public IMemApiTexture? GetIcon(uint iconId, bool hiRes = true)
    {
        var shared = _textureProvider.GetFromGameIcon(new GameIconLookup(iconId, hiRes));
        return new MemApiTexture(shared.GetWrapOrEmpty());
    }
}
