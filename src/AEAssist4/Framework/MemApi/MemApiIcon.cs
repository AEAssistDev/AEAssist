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

        if (_dataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>() is not { } sheet
            || !sheet.TryGetRow(spellId, out var action))
            return false;

        if (!_textureProvider.TryGetFromGameIcon(
                new GameIconLookup(action.Icon, false, true), out var texture))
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
        return _dataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>() is { } sheet
            && sheet.TryGetRow(itemId, out var item)
            ? (int)item.Icon
            : 0;
    }
}
