using AEAssist4.BardAI.Trainer.Learned;

namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>
/// 按 parse 的随机留出划分：Fisher–Yates 打乱 0..count-1（<see cref="LearnedScenarioRandom"/>，固定种子），
/// 前 <c>count·trainPercent/100</c> 个为训练，其余为验证。两个下标数组都升序返回。
/// </summary>
public static class Pi0ParseSplit
{
    /// <summary>划分。</summary>
    public static (int[] Train, int[] Validation) Split(int count, ulong seed, int trainPercent)
    {
        if (count <= 0)
            throw new ArgumentOutOfRangeException(nameof(count));
        if (trainPercent is <= 0 or >= 100)
            throw new ArgumentOutOfRangeException(nameof(trainPercent));

        var order = new int[count];
        for (var i = 0; i < count; i++)
            order[i] = i;
        var rng = new LearnedScenarioRandom(seed);
        for (var i = count - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }

        var trainCount = count * trainPercent / 100;
        var train = order.Take(trainCount).OrderBy(static value => value).ToArray();
        var validation = order.Skip(trainCount).OrderBy(static value => value).ToArray();
        return (train, validation);
    }
}
