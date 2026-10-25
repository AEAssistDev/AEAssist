using AEAssist4.Framework.MemApi;
using Dalamud.Interface.Textures.TextureWraps;

namespace AEAssist4.Simulator.DalamudMock;

// IMemApiIcon 的模拟实现：所有取图/取 id 的路径一律报"取不到"。
//
// **为什么这里不能给它编一个值。** 真实的 `MemApiIcon` 背后是 `IDataManager`（Lumina 的 Excel 表，
// `MemApiIcon.cs:25`、`:65`），模拟环境下没有数据源，`MockDataManager` 一被读就抛（`MockDataManager.cs:13-23`）。
// 编一个 id 出来比返回 0 更坏：调用方会拿着一个不存在的图标去查表，然后在更远的地方炸，
// 而"取不到"是调用方本来就要处理的分支（与 `MockTextureProvider` 给 0×0 空白纹理同一套做法：
// 形状对、语义诚实，调用方看不出"有东西"）。
//
// 它修掉的具体断面：展开宿主设置窗口的爆发药下拉时 `ConfigWindow.cs:100` → `:129` 的
// `_icons.GetPotionIconId` 会走到真实实现并抛 `NotImplementedException`，异常被 `SimulatorWindow` 的
// 帧级 catch 吞掉，那一块界面直接断在半截——看起来像"界面空白"，实际是一条被吞掉的错误。
//
// 职业图标 id 是唯一能真实回答的一项：它就是 `jobId + 62000`（`MemApiIcon.cs:61`），不查表。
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
