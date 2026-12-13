using Dalamud.Interface.Textures.TextureWraps;

namespace AEAssist4.Framework.MemApi;
// 图标 MemApi 接口。

public interface IMemApiIcon
{
    /// <summary>获取当前绘制帧的技能图标纹理；不可用返回 false/null，wrap 与句柄均不得跨帧缓存或释放。</summary>
    bool GetActionTexture(uint spellId, out IDalamudTextureWrap? textureWrap);
    /// <summary>获取当前绘制帧的指定 ID 图标纹理；不可用返回 false/null，wrap 与句柄均不得跨帧缓存或释放。</summary>
    bool GetIconTexture(int iconId, out IDalamudTextureWrap? textureWrap, bool hq = true);
    /// <summary>尝试按路径获取当前绘制帧的纹理；不可用返回 false/null，wrap 与句柄均不得跨帧缓存或释放。</summary>
    bool TryGetTexture(string path, out IDalamudTextureWrap? textureWrap);
    /// <summary>借用本帧的游戏图集；不提供游戏资源的离线环境使用原生绘制。</summary>
    bool TryGetGameTexture(string path, out IDalamudTextureWrap? textureWrap)
    {
        textureWrap = null;
        return false;
    }
    /// <summary>借用 Core 内嵌 Logo 的当前帧纹理。</summary>
    bool TryGetLogo(out IDalamudTextureWrap? textureWrap)
    {
        textureWrap = null;
        return false;
    }
    /// <summary>根据职业 ID 获取职业图标 ID</summary>
    uint GetJobIconIdByJob(byte jobId);
    /// <summary>获取药水图标 ID</summary>
    int GetPotionIconId(uint itemId);
}
