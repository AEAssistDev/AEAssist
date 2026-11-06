using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 交付单元的门禁（P6）：bundle 必须**可拒绝**——候选空间变了、权重长度变了，
/// 都要在"打得出一套看起来变笨的循环"之前炸掉。P2 那次换权重事故就没有这道闸。
/// </summary>
public class PolicyBundleTests
{
    // 固定时间戳：bundle 的哈希必须只取决于内容，不取决于导出时刻。
    private const string Stamp = "2026-10-21T01:00:00.0000000Z";

    [Fact]
    public void ARoundTripKeepsTheHashAndTheWeights()
    {
        var bundle = PolicyBundle.Create(Prior(), "train --generations=180", createdUtc: Stamp);

        var again = PolicyBundle.FromJson(bundle.ToJson());

        Assert.Equal(bundle.Hash, again.Hash);
        Assert.Equal(BardTuning.Count, again.PolicyWeights.Count);
        Assert.Equal(bundle.PolicyWeights, again.PolicyWeights);
        Assert.Equal(CandidateSchemaHash.Compute(), again.CatalogHash);
    }

    [Fact]
    public void TheHashIsSensitiveToASingleWeight()
    {
        // 内容敏感：改一个权重（同一个时间戳、同一个 source）哈希就必须变。
        // 传进来的数组在构造时被拷贝，所以改入参不会污染已经建好的 bundle。
        var original = Prior();
        var first = PolicyBundle.Create(original, "train", createdUtc: Stamp);
        var changed = (float[])original.Clone();
        changed[0] += 1f;
        var second = PolicyBundle.Create(changed, "train", createdUtc: Stamp);

        Assert.NotEqual(first.Hash, second.Hash);
        Assert.Equal(original[0], first.PolicyWeights[0]);
    }

    [Fact]
    public void AnotherCandidateSpaceIsRefused()
    {
        var bundle = PolicyBundle.Create(Prior(), "train", createdUtc: Stamp);

        bundle.RequireCompatible(bundle.CatalogHash);

        var changed = new string('0', 64);
        Assert.Throws<InvalidDataException>(() => bundle.RequireCompatible(changed));
    }

    [Fact]
    public void AWrongWeightCountIsRefused()
    {
        var shortWeights = new float[BardTuning.Count - 1];

        var exception = Assert.Throws<InvalidDataException>(
            () => PolicyBundle.Create(shortWeights, "train", createdUtc: Stamp));
        Assert.Contains(BardTuning.Count.ToString(), exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void APinnedHashMismatchIsRefused()
    {
        var bundle = PolicyBundle.Create(Prior(), "train", createdUtc: Stamp);

        bundle.RequireHash(bundle.Hash);
        Assert.Throws<InvalidDataException>(() => bundle.RequireHash(new string('f', 64)));
    }

    // 先验基因组就是"当前这一版能跑"的那一份（10 维 `BardTuning`）。
    private static float[] Prior() => BardTuning.Prior.ToWeights();
}

