using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.Simulation;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>把包内动作目录的动作翻译成模拟技能表的游戏技能 id。</summary>
internal static class BardGameIds
{
    /// <summary>表外返回 false。</summary>
    public static bool TryGameId(BardAction action, out uint gameId)
    {
        ref readonly var def = ref BardActions.Of(action);
        return BardActionTable.TryGetBardActionId(def.Key.Value, out gameId);
    }
}
