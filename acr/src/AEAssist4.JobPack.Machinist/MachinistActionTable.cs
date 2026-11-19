namespace AEAssist4.JobPack.Machinist;

// 机工的动作规格表：世界按 `ActionId` 查行。过渡期直接沿用 `MachinistActionSpecs.ForLevel(100)` 的满级表，
// 保留 `Actions` / `Potion` 这两个成员名，P1-b 切换后由世界侧只读这一份。
public static class MachinistActionTable
{
    /// <summary>满级（100）动作表。</summary>
    public static IReadOnlyList<SimulatedActionSpec> Actions { get; } = MachinistActionSpecs.ForLevel(100);

    /// <summary>机工没有建模药水。</summary>
    public static SimulatedActionSpec? Potion => null;
}
