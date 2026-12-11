using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Simulation;

namespace AEAssist4.CombatRoutine.Tests;

// 量谱读数的 ACR 侧 helper：`SimulatedCombatWorld` 只留中立的 `TryReadGaugeField`，
// 职业枚举（`BardSong`）的解释归测试这一侧。
internal static class WorldGaugeReads
{
    internal static BardSong ReadActiveSong(this SimulatedCombatWorld world) =>
        world.TryReadGaugeField(SimulatedGaugeFieldId.ActiveSong, out var value) ? (BardSong)value : BardSong.None;

    internal static byte ReadRepertoire(this SimulatedCombatWorld world) =>
        world.TryReadGaugeField(SimulatedGaugeFieldId.Repertoire, out var value) ? (byte)value : (byte)0;

    internal static byte ReadSoulVoice(this SimulatedCombatWorld world) =>
        world.TryReadGaugeField(SimulatedGaugeFieldId.SoulVoice, out var value) ? (byte)value : (byte)0;
}
