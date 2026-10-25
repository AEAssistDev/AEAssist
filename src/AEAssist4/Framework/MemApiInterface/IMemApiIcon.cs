using Dalamud.Interface.Textures.TextureWraps;

namespace AEAssist4.Framework.MemApi;
// 图标 MemApi 接口。

public interface IMemApiIcon
{
    /// <summary>获取技能图标纹理</summary>
    bool GetActionTexture(uint spellId, out IDalamudTextureWrap? textureWrap);
    /// <summary>获取指定 ID 图标纹理</summary>
    bool GetIconTexture(int iconId, out IDalamudTextureWrap? textureWrap, bool hq = true);
    /// <summary>尝试按路径获取纹理</summary>
    bool TryGetTexture(string path, out IDalamudTextureWrap? textureWrap);
    /// <summary>根据职业 ID 获取职业图标 ID</summary>
    uint GetJobIconIdByJob(byte jobId);
    /// <summary>获取药水图标 ID</summary>
    int GetPotionIconId(uint itemId);
}
