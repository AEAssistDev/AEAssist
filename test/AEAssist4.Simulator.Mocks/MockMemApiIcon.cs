using AEAssist4.Framework.MemApi;
using Dalamud.Interface.Textures.TextureWraps;

namespace AEAssist4.Simulator.DalamudMock;

// `IMemApiIcon` 模拟实现：图标纹理与道具图标 ID 一律返回取不到（纹理 null / ID 0），避免查表路径触发 `MockDataManager` 未实现异常并让 UI 走既定省略分支。
// 职业图标 ID 为纯算术 `jobId + 62000`（与 `MemApiIcon.GetJobIconIdByJob` 一致），无需查表可直接返回。
public sealed class MockMemApiIcon : IMemApiIcon
{
    public bool GetActionTexture(uint spellId, out IDalamudTextureWrap? textureWrap)
    {
        textureWrap = null;
        return false;
    }

    public bool GetIconTexture(int iconId, out IDalamudTextureWrap? textureWrap, bool hq = true)
    {
        textureWrap = null;
        return false;
    }

    public bool TryGetTexture(string path, out IDalamudTextureWrap? textureWrap)
    {
        textureWrap = null;
        return false;
    }

    // 与真实实现同一个算式：它是纯算术，不读游戏数据，没有理由在模拟环境下给出别的答案。
    public uint GetJobIconIdByJob(byte jobId) => (uint)jobId + 62000;

    // 0 = "没有图标 id"。UI 据此走省略图标的分支，而不是拿一个编造的 id 去取图。
    public int GetPotionIconId(uint itemId) => 0;
}
