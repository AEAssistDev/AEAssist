using System.Globalization;
using System.Text;
using AEAssist4.CombatRoutine.DataPipeline.Scoring;
using AEAssist4.CombatRoutine.DataPipeline.Top20;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// R0.3 的计分尺子：手算小样本、恰好相等样本、重复 seed 不增加有效 n、参考均值容差在同一份
/// 重采样样本上重算、0.98 / 1.00 边界与多重校正。全部走临时目录里的合成清单与结果，
/// 不读真实 artifacts、不碰缓存、不联网。
/// </summary>
public sealed class Top20ScoreTests
{
    [Fact]
    public void HandComputedRatioOfMeansMatchesEqualWeightArithmetic()
    {
        // 两份 parse：110/100 与 90/100 → R = (110 + 90) / (100 + 100) = 1.0
        var report = Fixture.Create()
            .Row("p1", "r1", "lindwurm", 100d, [110d])
            .Row("p2", "r2", "lindwurm", 100d, [90d])
            .Run();

        Assert.Equal(1d, report.Damage.Point, 12);
        Assert.Equal(2, report.Damage.Parses);
        Assert.Equal(2, report.Damage.Clusters);
        Assert.Equal(1.1d, report.Parses.Single(row => row.ParseId == "p1").Ratio, 12);
        Assert.Equal(0.9d, report.Parses.Single(row => row.ParseId == "p2").Ratio, 12);
        Assert.Equal(report.Damage.Point, report.DurationNormalized, 12);
    }

    [Fact]
    public void ExactlyEqualSamplesAreNotSuperiorAndStayAtOne()
    {
        var report = Fixture.Create()
            .Row("p1", "r1", "lindwurm", 100d, [100d])
            .Row("p2", "r2", "lindwurm", 100d, [100d])
            .Run();

        Assert.Equal(1d, report.Damage.Point, 12);
        // 全等时每一轮重采样都恰好 1.0：不是"优效证据"，p 值给 1.0。
        Assert.Equal(1d, report.Damage.LowerOneSided, 12);
        Assert.Equal(1d, report.Fights.Single().SuperiorityPValue, 12);
        Assert.False(report.Fights.Single().SuperioritySignificant);
        Assert.Equal("not-established", report.Claims.SuperiorityClaim);
    }

    [Fact]
    public void DuplicatedSeedsDoNotIncreaseTheEffectiveSampleCount()
    {
        var oneSeed = Fixture.Create()
            .Row("p1", "r1", "lindwurm", 100d, [120d])
            .Row("p2", "r1", "lindwurm", 100d, [120d])
            .Run();

        var manySeeds = Fixture.Create()
            .Row("p1", "r1", "lindwurm", 100d, Repeated(120d, 32))
            .Row("p2", "r1", "lindwurm", 100d, Repeated(120d, 32))
            .Run();

        // 同一个 report 的两份 parse：seed 从 1 加到 32，点估计与聚类数都不变——
        // 多 seed 是同一环境的 Monte Carlo 重复，不是新样本。
        Assert.Equal(oneSeed.Damage.Point, manySeeds.Damage.Point, 12);
        Assert.Equal(1, manySeeds.Damage.Clusters);
        Assert.Equal(1, oneSeed.Damage.Clusters);
        Assert.Equal(32, manySeeds.Parses[0].Seeds);
        Assert.Equal(oneSeed.Parses[0].AiMean, manySeeds.Parses[0].AiMean, 12);
    }

    [Fact]
    public void TheSeedLadderCannotShrinkTheReportClusteredInterval()
    {
        var report = Fixture.Create()
            .Row("p1", "r1", "lindwurm", 100d, Repeated(80d, 8))
            .Row("p2", "r2", "lindwurm", 100d, Repeated(130d, 8))
            .Row("p3", "r3", "lindwurm", 100d, Repeated(105d, 8))
            .Run();

        var ladder = report.Precision.Where(row => row.Fight == "lindwurm").ToList();
        Assert.True(ladder.Count >= 2);
        Assert.Equal(3, report.Damage.Clusters);
        // 每份 parse 的 seed 值全等 ⇒ 加 seed 只是重复同一个数：半宽一格都不该变。
        Assert.All(ladder, row => Assert.Equal(ladder[0].HalfWidth, row.HalfWidth, 9));
        Assert.All(ladder, row => Assert.Equal(report.Damage.Point, row.R, 12));
    }

    [Fact]
    public void TheGatewayIsJudgedOnTheClusteredLowerBoundNotThePointEstimate()
    {
        // 两个 report 撑起点估计 0.99：按 report 重采样时会出现"两个都抽到低的那份"，
        // 5 % 分位因此是 0.90，必守门 FAIL——点估计接近门槛不算通过。
        var below = Fixture.Create()
            .Row("p1", "r1", "lindwurm", 100d, [90d])
            .Row("p2", "r2", "lindwurm", 100d, [108d])
            .Run();

        Assert.Equal(0.99d, below.Damage.Point, 12);
        Assert.True(below.Damage.LowerOneSided < 0.98d);
        Assert.Equal(Top20GateStatus.Fail, below.Gates.Single(item => item.Id == "damage-lower-bound").Status);
        Assert.Equal("below-gate", below.Claims.DamageGateClaim);

        // 同样两根 parse 抬到 1.20：下界 1.14 已过 0.98，但没证书仍只发 in-model。
        var good = Fixture.Create()
            .Row("p1", "r1", "lindwurm", 100d, [114d])
            .Row("p2", "r2", "lindwurm", 100d, [126d])
            .Run();
        Assert.Equal(1.2d, good.Damage.Point, 12);
        Assert.Equal(Top20GateStatus.Pass, good.Gates.Single(item => item.Id == "damage-lower-bound").Status);
        Assert.Equal("in-model-only", good.Claims.DamageGateClaim);
    }

    [Fact]
    public void UnroundedThresholdRejectsAValueJustUnderTheGate()
    {
        // 0.979999 不许因为显示取整成 0.98 而通过。
        var report = Fixture.Create()
            .Row("p1", "r1", "lindwurm", 100_000d, [97_999.8d])
            .Row("p2", "r2", "lindwurm", 100_000d, [98_000d])
            .Run();

        Assert.Equal(0.979999d, report.Damage.Point, 9);
        Assert.True(report.Damage.Point < 0.98d);
        Assert.Equal(Top20GateStatus.Fail, report.Gates.Single(item => item.Id == "damage-lower-bound").Status);
    }

    [Fact]
    public void KiplowerBoundIsUsedForAtLeastAndUpperBoundForAtMost()
    {
        // 参考对齐率 0.80、AI 0.76 → 差值恒定 -0.04。
        var fixture = Fixture.Create()
            .Row("p1", "r1", "lindwurm", 100d, [100d], ("alignment", 0.80d, 0.76d))
            .Row("p2", "r2", "lindwurm", 100d, [100d], ("alignment", 0.80d, 0.76d));

        var atLeast = fixture.Run(kpis: Declarations(
            ("alignment", Top20ScoreDirections.AtLeast, Top20ScoreToleranceKinds.Absolute, 0.05d)));
        var kpi = atLeast.Kpis.Single();
        Assert.Equal(-0.04d, kpi.PointDifference, 12);
        Assert.True(kpi.Pass);

        // 同一份数据、容差收到 0.02：下界变成 -0.02，必守门必须 FAIL。
        var tight = fixture.Run(kpis: Declarations(
            ("alignment", Top20ScoreDirections.AtLeast, Top20ScoreToleranceKinds.Absolute, 0.02d)));
        Assert.False(tight.Kpis.Single().Pass);

        // 方向改成 atMost 用上界判：-0.04 的差值在任何非负容差下都通过，但界不是同一个数。
        var flipped = fixture.Run(kpis: Declarations(
            ("alignment", Top20ScoreDirections.AtMost, Top20ScoreToleranceKinds.Absolute, 0.05d)));
        Assert.True(flipped.Kpis.Single().Pass);
        Assert.NotEqual(kpi.Bound, flipped.Kpis.Single().Bound);
    }

    [Fact]
    public void ReferenceRelativeToleranceIsRecomputedAgainstTheResampledReferenceMean()
    {
        // 参考均值 0.40、容差 5 % → 实际容差 0.02；差值 -0.04 因此必须 FAIL。
        var fixture = Fixture.Create()
            .Row("p1", "r1", "lindwurm", 100d, [100d], ("alignment", 0.40d, 0.36d))
            .Row("p2", "r2", "lindwurm", 100d, [100d], ("alignment", 0.40d, 0.36d));

        var relative = fixture.Run(kpis: Declarations(
            ("alignment", Top20ScoreDirections.AtLeast, Top20ScoreToleranceKinds.ReferenceRelative, 0.05d)));
        Assert.Equal(0.40d, relative.Kpis.Single().ReferenceMean, 12);
        Assert.False(relative.Kpis.Single().Pass);

        // 同样 5 % 写成绝对量（0.05 > 0.04）就通过：两种口径不能混用。
        var absolute = fixture.Run(kpis: Declarations(
            ("alignment", Top20ScoreDirections.AtLeast, Top20ScoreToleranceKinds.Absolute, 0.05d)));
        Assert.True(absolute.Kpis.Single().Pass);
    }

    [Fact]
    public void HolmAdjustmentIsMonotoneAndThePrimaryFightSkipsIt()
    {
        var fixture = Fixture.Create()
            .Row("a1", "ra", "lindwurm", 100d, [110d])
            .Row("b1", "rb", "m1s", 100d, [104d])
            .Row("c1", "rc", "m2s", 100d, [101d]);

        var holm = fixture.Run();
        Assert.Equal(3, holm.Fights.Count);
        Assert.All(holm.Fights, fight => Assert.True(fight.SuperiorityAdjustedPValue >= fight.SuperiorityPValue - 1e-12));

        var primary = fixture.Run(settings => settings with { PrimarySuperiorityFight = "m2s" });
        var m2s = primary.Fights.Single(fight => fight.Fight == "m2s");
        Assert.Equal(m2s.SuperiorityPValue, m2s.SuperiorityAdjustedPValue, 12);
        Assert.All(primary.Fights.Where(fight => fight.Fight != "m2s"),
            fight => Assert.Equal(1d, fight.SuperiorityAdjustedPValue, 12));

        // 预注册的主战斗必须真的在结果里：不存在就是输入错误，不是静默回落。
        Assert.Throws<ArgumentException>(() => fixture.Run(settings => settings with { PrimarySuperiorityFight = "nope" }));
    }

    [Fact]
    public void AParseWithOneMissingSideIsExcludedInsteadOfBeingFilled()
    {
        var fixture = Fixture.Create()
            .Row("p1", "r1", "lindwurm", 100d, [120d])
            .Row("p2", "r2", "lindwurm", 100d, [120d])
            .AiOnly("p2");

        var report = fixture.Run();

        var exclusion = Assert.Single(report.Exclusions, item => item.ParseId == "p2");
        Assert.Equal("no-reference-side", exclusion.Reason);
        Assert.Single(report.Parses);
    }

    [Fact]
    public void EnvironmentMismatchFailsThePairedIdentityGate()
    {
        var report = Fixture.Create()
            .Row("p1", "r1", "lindwurm", 100d, [120d])
            .Environment("p1", "deadbeef")
            .Run();

        Assert.Equal(Top20GateStatus.Fail, report.Gates.Single(item => item.Id == "paired-identity").Status);
        Assert.Equal("environment-mismatch", Assert.Single(report.Exclusions).Reason);
        Assert.Empty(report.Parses);
    }

    [Fact]
    public void WithoutAModelErrorCertificateOnlyInModelResultsArePublished()
    {
        var fixture = Fixture.Create()
            .Row("p1", "r1", "lindwurm", 100d, [126d])
            .Row("p2", "r2", "lindwurm", 100d, [134d]);

        var uncertified = fixture.Run();
        Assert.Equal(Top20GateStatus.Untested, uncertified.Gates.Single(item => item.Id == "model-error-certificate").Status);
        Assert.Equal("in-model-only", uncertified.Claims.DamageGateClaim);

        var certificate = new Top20ModelErrorCertificate("single-target-deterministic-formula", 0.01d, 0.01d, "synthetic");
        var certified = fixture.Run(certificate: certificate);
        Assert.Equal(Top20GateStatus.Pass, certified.Gates.Single(item => item.Id == "model-error-certificate").Status);
        Assert.Equal("near", certified.Claims.DamageGateClaim);

        // 误差上界太宽：in-model 过门，但含误差的下界跌破 0.98 → below-gate-after-error。
        var loose = new Top20ModelErrorCertificate("wide-domain", 0.30d, 0.30d, "synthetic");
        var afterError = Fixture.Create()
            .Row("p1", "r1", "lindwurm", 100d, [99d])
            .Row("p2", "r2", "lindwurm", 100d, [111d])
            .Run(certificate: loose);
        Assert.Equal(Top20GateStatus.Pass, afterError.Gates.Single(item => item.Id == "damage-lower-bound").Status);
        Assert.Equal("below-gate-after-error", afterError.Claims.DamageGateClaim);
        Assert.Equal(Top20GateStatus.Fail, afterError.Gates.Single(item => item.Id == "model-error-certificate").Status);
    }

    [Fact]
    public void TwoRunsProduceTheSameSettingsHash()
    {
        var fixture = Fixture.Create()
            .Row("p1", "r1", "lindwurm", 100d, Repeated(110d, 4))
            .Row("p2", "r2", "m1s", 100d, Repeated(104d, 4));

        var first = fixture.Run();
        var second = fixture.Run();
        Assert.Equal(first.SettingsHash, second.SettingsHash);
        Assert.Equal(first.Damage.Point, second.Damage.Point, 12);
        Assert.Equal(first.Damage.LowerOneSided, second.Damage.LowerOneSided, 12);
    }

    [Fact]
    public void TheOneSidedBoundIsNotTheRenamedTwoSidedLowerEnd()
    {
        var report = Fixture.Create()
            .Row("p1", "r1", "lindwurm", 100d, [70d])
            .Row("p2", "r2", "lindwurm", 100d, [140d])
            .Row("p3", "r3", "lindwurm", 100d, [95d])
            .Run();

        // 单侧 95 % 下界取 5 % 分位，必须严格大于双侧 95 % 区间的下端（2.5 % 分位）。
        Assert.True(report.Damage.LowerOneSided > report.Damage.LowerTwoSided);
        Assert.True(report.Damage.LowerOneSided < report.Damage.Point);
        Assert.Equal(Top20GateStatus.Pass, report.Gates.Single(item => item.Id == "one-sided-quantile").Status);
    }

    [Fact]
    public void TheCommandRejectsUsageErrorsWithExitTwo()
    {
        var fixture = Fixture.Create().Row("p1", "r1", "lindwurm", 100d, [110d]);
        var manifest = fixture.BuildManifest();
        var results = fixture.BuildResults();

        Assert.Equal(2, Top20ScoreCommand.Run([]));
        Assert.Equal(2, Top20ScoreCommand.Run([$"--results={results}"]));
        Assert.Equal(2, Top20ScoreCommand.Run([$"--results={results}", "--generated-on=not-a-date"]));
        Assert.Equal(2, Top20ScoreCommand.Run([$"--results={results}", "--generated-on=2026-10-30", $"--manifest={manifest}", "--bogus"]));
        Assert.Equal(2, Top20ScoreCommand.Run([$"--results={results}", "--generated-on=2026-10-30", "--manifest=missing.json"]));
        Assert.Equal(2, Top20ScoreCommand.Run([$"--results=missing.jsonl", "--generated-on=2026-10-30", $"--manifest={manifest}"]));
    }

    [Fact]
    public void TheCommandWritesTheReportAndFailsClosedOnRequiredGates()
    {
        var root = Fixture.NewRoot();
        try
        {
            var fixture = Fixture.Create(root)
                .Row("p1", "r1", "lindwurm", 100d, [90d])
                .Row("p2", "r2", "lindwurm", 100d, [108d]);
            var manifest = fixture.BuildManifest();
            var results = fixture.BuildResults();
            var outPath = Path.Combine(root, "out", "score.json");

            // 点估计 0.99、下界 0.90：必守门失败 → 退出码 1，但报告仍然落盘（不静默丢结果）。
            var exit = Top20ScoreCommand.Run(
            [
                $"--manifest={manifest}",
                $"--results={results}",
                $"--out={outPath}",
                "--generated-on=2026-10-30",
            ]);

            Assert.Equal(1, exit);
            Assert.False(File.Exists(outPath + ".staging"));
            var written = File.ReadAllText(outPath);
            Assert.Contains("brd-top20-score-v1", written, StringComparison.Ordinal);
            Assert.Contains("\"damage-lower-bound\"", written, StringComparison.Ordinal);
            Assert.Contains("\"below-gate\"", written, StringComparison.Ordinal);
        }
        finally
        {
            Fixture.Delete(root);
        }
    }

    /// <summary>
    /// `--party-weight` 是判据的一部分，必须进 `settingsHash`。契约写着"本命令不允许中途换
    /// `--party-weight` 而不换 `settingsHash`"——回执里没有这个字段时，权重 0 与 1 会得到同一个哈希，
    /// 那句话就落空了。
    /// </summary>
    [Fact]
    public void ThePartyWeightIsPartOfTheSettingsHash()
    {
        var fixture = Fixture.Create()
            .PartyRow("p1", "r1", "lindwurm", 100d, [110d], referencePartyDelta: 4d, aiPartyDeltas: [3d]);

        var unweighted = fixture.Run(partyWeight: 0d);
        var weighted = fixture.Run(partyWeight: 1d);

        // 结果集与设置都"看起来一样"，只有权重不同。
        Assert.Equal(unweighted.Inputs.ParsesJoined, weighted.Inputs.ParsesJoined);
        Assert.Equal(0d, unweighted.Settings.PartyWeight);
        Assert.Equal(1d, weighted.Settings.PartyWeight);
        Assert.NotEqual(unweighted.SettingsHash, weighted.SettingsHash);

        // 权重真的进了主判据：0 时 R = 110/100，1 时 R = (110+3)/(100+4)。
        Assert.Equal(1.1d, unweighted.Damage.Point, 12);
        Assert.Equal(113d / 104d, weighted.Damage.Point, 12);

        // 同一份权重跑两次仍然逐位相同（否则"同输入同哈希"也不成立）。
        Assert.Equal(weighted.SettingsHash, fixture.Run(partyWeight: 1d).SettingsHash);
    }

    /// <summary>
    /// 合法的 `dPartyDelta: 0` 与"根本没写这个字段"是两件事：前者代表团辅贡献确实是 0、配对可比，
    /// 后者代表没测、加权下不可比。用一个 `0d` 填平缺席，就会把真缺失当成合法 0 放进来，
    /// 同时把合法 0 当成缺失踢出去——两个方向都反了。
    /// </summary>
    [Fact]
    public void ALegitimateZeroPartyDeltaIsNotTheSameAsAMissingOne()
    {
        // p1 写了 dPartyDelta: 0（合法 0），p2 没写这个键（缺失）。两边 dPersonal 相同。
        var fixture = Fixture.Create()
            .PartyRow("p1", "r1", "lindwurm", 100d, [110d], referencePartyDelta: 0d, aiPartyDeltas: [0d])
            .PartyRow("p2", "r2", "lindwurm", 100d, [110d], referencePartyDelta: null, aiPartyDeltas: [null]);

        // 权重为 0（默认）时团辅项根本不参与，两条都该在样本里。
        var unweighted = fixture.Run(partyWeight: 0d);
        Assert.Equal(2, unweighted.Damage.Parses);
        Assert.DoesNotContain(unweighted.Exclusions, row => string.Equals(row.Reason, "party-term-missing", StringComparison.Ordinal));

        // 权重非 0 时：合法 0 的那条留下（团辅贡献真是 0），没写字段的那条排除。
        var weighted = fixture.Run(partyWeight: 1d);
        Assert.Equal(1, weighted.Damage.Parses);
        var exclusion = Assert.Single(
            weighted.Exclusions,
            row => string.Equals(row.Reason, "party-term-missing", StringComparison.Ordinal));
        Assert.Equal("p2", exclusion.ParseId);
        Assert.DoesNotContain(weighted.Exclusions, row => string.Equals(row.ParseId, "p1", StringComparison.Ordinal));
    }

    /// <summary>
    /// AI 侧同一分界：多 seed 里只要有一个缺 `dPartyDelta`，这一对就不能加权——
    /// 一半 seed 按 0 算、一半按实测算，平均出来的数没有含义。缺的是参考侧还是 AI 侧都要排除。
    /// </summary>
    [Fact]
    public void AnAiSeedWithoutPartyDeltaExcludesThePairUnderANonZeroWeight()
    {
        // seed 0 有 0（合法），seed 1 缺字段（没测）：整对在加权下不可比。
        var fixture = Fixture.Create()
            .PartyRow("p1", "r1", "lindwurm", 100d, [110d, 110d], referencePartyDelta: 5d, aiPartyDeltas: [0d, null]);

        var weighted = fixture.Run(partyWeight: 1d);
        Assert.Equal(0, weighted.Damage.Parses);
        var exclusion = Assert.Single(
            weighted.Exclusions,
            row => string.Equals(row.Reason, "party-term-missing", StringComparison.Ordinal));
        Assert.Contains("ai seed 1", exclusion.Detail, StringComparison.Ordinal);

        // 权重为 0 时同一个配对没有这个问题。
        Assert.Equal(1, fixture.Run(partyWeight: 0d).Damage.Parses);
    }

    [Fact]
    public void SeedNoiseEntersTheIntervalInsteadOfBeingAZeroErrorConstant()
    {
        // 单个 report、AI 的 8 个 seed 在 80/120 间摆动：只有一个簇，簇重采样本身给不出任何宽度。
        // 旧实现把 seed 均值当常数 ⇒ 下界 == 点估计（假精度）；嵌套重采样后 seed 噪声必须让下界落到点估计之下。
        var report = Fixture.Create()
            .Row("p1", "r1", "lindwurm", 100d, [80d, 120d, 80d, 120d, 80d, 120d, 80d, 120d])
            .Run();

        Assert.Equal(1d, report.Damage.Point, 12);
        Assert.True(report.Damage.LowerOneSided < 1d, $"lower={report.Damage.LowerOneSided}");
        Assert.True(report.Damage.UpperTwoSided > 1d, $"upper={report.Damage.UpperTwoSided}");
    }

    [Fact]
    public void MoreSeedsNarrowTheIntervalWhenTheSeedsActuallyVary()
    {
        // 精度阶梯的另一面：seed 真有方差时，加 seed 应当（只通过 seed 噪声这一项）收窄半宽；
        // 前一条测试证明全等 seed 不收窄，这一条证明阶梯不是摆设。
        var report = Fixture.Create()
            .Row("p1", "r1", "lindwurm", 100d, [80d, 120d, 80d, 120d, 80d, 120d, 80d, 120d])
            .Run();

        var ladder = report.Precision.Where(row => row.Fight == "lindwurm").OrderBy(row => row.SeedCount).ToList();
        var two = ladder.First(row => row.SeedCount == 2);
        var eight = ladder.First(row => row.SeedCount == 8);
        Assert.True(eight.HalfWidth < two.HalfWidth, $"2 seeds={two.HalfWidth} 8 seeds={eight.HalfWidth}");
    }

    [Fact]
    public void AFightRatioDoesNotReadPairsOfAnotherFightSharingTheReportGroup()
    {
        // 同一个 report 簇里放两场战斗（现实里一份 report 可含多场）：逐战斗的 R 只该由本战斗的 pair 算。
        // 旧实现按簇 id 回取"全集的簇"，把别的战斗的 pair 一并带进重采样：lindwurm 的 R 被 m1s 的 2.0 污染。
        var report = Fixture.Create()
            .Row("p1", "r1", "lindwurm", 100d, [50d])
            .Row("p2", "r1", "m1s", 100d, [200d])
            .Run();

        var lindwurm = report.Fights.Single(fight => fight.Fight == "lindwurm").Ratio;
        var m1s = report.Fights.Single(fight => fight.Fight == "m1s").Ratio;
        Assert.Equal(0.5d, lindwurm.Point, 12);
        Assert.Equal(0.5d, lindwurm.LowerOneSided, 12);
        Assert.Equal(2d, m1s.Point, 12);
        Assert.Equal(2d, m1s.LowerOneSided, 12);
    }

    private static double[] Repeated(double value, int count)
    {
        var values = new double[count];
        Array.Fill(values, value);
        return values;
    }

    private static Top20ScoreKpiDeclarations Declarations(
        params (string Id, string Direction, string ToleranceKind, double Tolerance)[] kpis) =>
        new(kpis.Select(kpi => new Top20ScoreKpiDeclaration(kpi.Id, kpi.Direction, kpi.ToleranceKind, kpi.Tolerance)).ToList());

    private sealed class Fixture
    {
        private readonly string _root;
        private readonly List<Sample> _samples = [];
        private readonly Dictionary<string, string> _environment = new(StringComparer.Ordinal);
        private readonly HashSet<string> _aiOnly = new(StringComparer.Ordinal);

        private Fixture(string root) => _root = root;

        public static string NewRoot()
        {
            var root = Path.Combine(Path.GetTempPath(), "dsh-top20-score", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            return root;
        }

        public static Fixture Create() => Create(NewRoot());

        public static Fixture Create(string root) => new(root);

        public static void Delete(string root)
        {
            try
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // 临时目录清不掉不影响断言。
            }
        }

        public Fixture Row(
            string parseId,
            string reportGroup,
            string fight,
            double reference,
            IReadOnlyList<double> aiValues,
            params (string Id, double Reference, double Ai)[] metrics)
        {
            _samples.Add(new Sample(parseId, reportGroup, fight, reference, aiValues, metrics, null, null));
            return this;
        }

        /// <summary>
        /// 带团辅项的一对样本。两侧的 `dPartyDelta` 各自可空：`null` = 那一侧根本没写这个字段，
        /// `0` = 写了且确实是 0。`--party-weight≠0` 时前者排除、后者可比——两条新用例钉的就是这个分界。
        /// </summary>
        public Fixture PartyRow(
            string parseId,
            string reportGroup,
            string fight,
            double reference,
            IReadOnlyList<double> aiValues,
            double? referencePartyDelta,
            IReadOnlyList<double?> aiPartyDeltas)
        {
            _samples.Add(new Sample(
                parseId, reportGroup, fight, reference, aiValues, [], referencePartyDelta, aiPartyDeltas));
            return this;
        }

        /// <summary>这份 parse 只有 AI 侧：用来验证"缺参考侧 → 排除，不补 0"。</summary>
        public Fixture AiOnly(string parseId)
        {
            _aiOnly.Add(parseId);
            return this;
        }

        /// <summary>只改结果文件这一侧的 environmentHash（清单仍写 <c>env-&lt;parseId&gt;</c>），用来构造对不上的配对。</summary>
        public Fixture Environment(string parseId, string hash)
        {
            _environment[parseId] = hash;
            return this;
        }

        public string BuildManifest()
        {
            var path = Path.Combine(_root, "manifest.json");
            File.WriteAllText(path, BuildManifestJson());
            return path;
        }

        private string BuildManifestJson()
        {
            var fights = _samples.Select(sample => sample.Fight).Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal).ToList();
            var setNameByFight = fights.Select((fight, index) => (fight, set: $"set-{index}")).ToList();
            var builder = new StringBuilder();
            builder.Append("{\"schema\":\"brd-top20-manifest\",\"version\":1,\"datasetHash\":\"hash\",")
                .Append("\"splits\":{\"sealedAvailable\":false},\"sets\":[");
            for (var index = 0; index < setNameByFight.Count; index++)
            {
                if (index > 0)
                    builder.Append(',');
                builder.Append("{\"set\":\"").Append(setNameByFight[index].set)
                    .Append("\",\"fight\":\"").Append(setNameByFight[index].fight).Append("\"}");
            }

            builder.Append("],\"rows\":[");
            for (var index = 0; index < _samples.Count; index++)
            {
                if (index > 0)
                    builder.Append(',');
                var sample = _samples[index];
                var set = setNameByFight.Single(item => string.Equals(item.fight, sample.Fight, StringComparison.Ordinal)).set;
                builder.Append("{\"identity\":{\"parseId\":\"").Append(sample.ParseId)
                    .Append("\",\"set\":\"").Append(set)
                    .Append("\",\"fightName\":\"").Append(sample.Fight).Append("\"}")
                    .Append(",\"reportGroup\":\"").Append(sample.ReportGroup).Append('"')
                    .Append(",\"split\":\"train\"")
                    .Append(",\"fight\":{\"durationMs\":120000}")
                    .Append(",\"environment\":{\"hash\":\"").Append("env-").Append(sample.ParseId).Append("\"}}");
            }

            builder.Append("]}");
            return builder.ToString();
        }

        public string BuildResults()
        {
            var path = Path.Combine(_root, "results.jsonl");
            var lines = new List<string>();
            foreach (var sample in _samples)
            {
                var environment = EnvironmentOf(sample.ParseId);
                if (!_aiOnly.Contains(sample.ParseId))
                {
                    lines.Add(Json(
                        sample.ParseId, Top20ScoreSides.Reference, 0, environment, sample.Reference,
                        sample.Metrics, aiSide: false, partyDelta: sample.ReferencePartyDelta));
                }

                for (var seed = 0; seed < sample.Ai.Count; seed++)
                {
                    var seedDelta = sample.AiPartyDeltas is not null && seed < sample.AiPartyDeltas.Count
                        ? sample.AiPartyDeltas[seed]
                        : null;
                    lines.Add(Json(
                        sample.ParseId, Top20ScoreSides.Ai, seed, environment, sample.Ai[seed],
                        sample.Metrics, aiSide: true, partyDelta: seedDelta));
                }
            }

            File.WriteAllLines(path, lines);
            return path;
        }

        public Top20ScoreReport Run(
            Func<Top20ScoreSettings, Top20ScoreSettings>? settings = null,
            Top20ModelErrorCertificate? certificate = null,
            Top20ScoreKpiDeclarations? kpis = null,
            double partyWeight = 0d)
        {
            var baseSettings = new Top20ScoreSettings(Repetitions: 1_000);
            return Top20ScoreCalculator.Run(new Top20ScoreRequest(
                ManifestPath: BuildManifest(),
                ResultsPath: BuildResults(),
                GeneratedOn: "2026-10-30",
                Settings: settings is null ? baseSettings : settings(baseSettings),
                ModelErrorCertificate: certificate,
                KpiDeclarations: kpis,
                PartyWeight: partyWeight));
        }

        private string EnvironmentOf(string parseId) =>
            _environment.TryGetValue(parseId, out var hash) ? hash : "env-" + parseId;

        private static string Json(
            string parseId,
            string side,
            int seed,
            string environment,
            double personal,
            IReadOnlyList<(string Id, double Reference, double Ai)> metrics,
            bool aiSide,
            double? partyDelta)
        {
            var builder = new StringBuilder();
            builder.Append("{\"parseId\":\"").Append(parseId).Append('"')
                .Append(",\"side\":\"").Append(side).Append('"')
                .Append(",\"seed\":").Append(seed)
                .Append(",\"environmentHash\":\"").Append(environment).Append('"')
                .Append(",\"modelHash\":\"model\"")
                .Append(",\"dPersonal\":").Append(personal.ToString("R", CultureInfo.InvariantCulture));
            // 缺席就不写这个键——不是写 0。读取器靠"键在不在"区分合法 0 与没测。
            if (partyDelta is { } delta)
                builder.Append(",\"dPartyDelta\":").Append(delta.ToString("R", CultureInfo.InvariantCulture));

            if (metrics.Count > 0)
            {
                builder.Append(",\"metrics\":{");
                for (var index = 0; index < metrics.Count; index++)
                {
                    if (index > 0)
                        builder.Append(',');
                    var value = aiSide ? metrics[index].Ai : metrics[index].Reference;
                    builder.Append('"').Append(metrics[index].Id).Append("\":")
                        .Append(value.ToString("R", CultureInfo.InvariantCulture));
                }

                builder.Append('}');
            }

            builder.Append('}');
            return builder.ToString();
        }

        private sealed record Sample(
            string ParseId,
            string ReportGroup,
            string Fight,
            double Reference,
            IReadOnlyList<double> Ai,
            IReadOnlyList<(string Id, double Reference, double Ai)> Metrics,
            double? ReferencePartyDelta,
            IReadOnlyList<double?>? AiPartyDeltas);
    }
}
