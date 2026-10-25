using AEAssist4.Framework.MemApi;
using Dalamud.Game.ClientState.Objects.Types;

namespace AEAssist4.Framework.Extension;

// IBattleChara 的纯扩展方法集合。
public static class IBattleCharaExtensions
{
    public static bool IsDead(this IBattleChara? chara) =>
        chara is not null && chara.CurrentHp <= 0;

    public static bool IsBoss(this IBattleChara? chara) =>
        App.Resolve<IMemApiCombat>().IsBoss(chara);

    // 判定本体在 `MemApiCombat.IsDummy`（连同训练假人的 NameId 541）——这里只转发。
    // 以前这个 541 在本文件与 `MemApiCombat.IsBoss` 里各硬编码了一份，改一处改不到另一处。
    public static bool IsDummy(this IBattleChara? chara) =>
        App.Resolve<IMemApiCombat>().IsDummy(chara);
}
