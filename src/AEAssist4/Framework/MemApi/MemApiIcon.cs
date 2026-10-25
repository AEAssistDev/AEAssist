using AEAssist4.Framework.Di;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;

namespace AEAssist4.Framework.MemApi;

// 图标 MemApi 适配器。
[Service(typeof(IMemApiIcon))]
internal sealed class MemApiIcon : IMemApiIcon
{
    private readonly IDataManager _dataManager;
    private readonly ITextureProvider _textureProvider;

    public MemApiIcon(IDataManager dataManager, ITextureProvider textureProvider)
    {
        _dataManager = dataManager;
        _textureProvider = textureProvider;
    }

    public bool GetActionTexture(uint spellId, out IDalamudTextureWrap? textureWrap)
    {
        textureWrap = null;

        var action = _dataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>()?.GetRow(spellId);
        if (action == null) return false;

        if (!_textureProvider.TryGetFromGameIcon(
                new GameIconLookup(action.Value.Icon, false, true), out var texture))
            return false;

        textureWrap = texture.GetWrapOrDefault();
        return textureWrap != null;
    }

    public bool GetIconTexture(int iconId, out IDalamudTextureWrap? textureWrap, bool hq = true)
    {
        if (!_textureProvider.TryGetFromGameIcon(new GameIconLookup((uint)iconId, hq), out var texture))
        {
            textureWrap = null;
            return false;
        }

        textureWrap = texture.GetWrapOrDefault();
        return textureWrap != null;
    }

    public bool TryGetTexture(string path, out IDalamudTextureWrap? textureWrap)
    {
        textureWrap = null;
        if (string.IsNullOrWhiteSpace(path)) return false;

        var texture = Path.IsPathRooted(path)
            ? _textureProvider.GetFromFileAbsolute(path)
            : _textureProvider.GetFromFile(path);

        textureWrap = texture.GetWrapOrDefault();
        return textureWrap != null;
    }

    public uint GetJobIconIdByJob(byte jobId) => (uint)jobId + 62000;

    public int GetPotionIconId(uint itemId)
    {
        var item = _dataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>()?.GetRow(itemId);
        return item != null ? (int)item.Value.Icon : 0;
    }
}
