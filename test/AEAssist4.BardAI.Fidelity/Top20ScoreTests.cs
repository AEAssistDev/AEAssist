using System.Globalization;
using System.Text;
using AEAssist4.BardAI.Data.Scoring;
using AEAssist4.BardAI.Data.Top20;
using Xunit;

namespace AEAssist4.BardAI.Fidelity;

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
            _samples.Add(new Sample(parseId, reportGroup, fight, reference, aiValues, metrics));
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
                    lines.Add(Json(sample.ParseId, Top20ScoreSides.Reference, 0, environment, sample.Reference, sample.Metrics, aiSide: false));
                for (var seed = 0; seed < sample.Ai.Count; seed++)
                    lines.Add(Json(sample.ParseId, Top20ScoreSides.Ai, seed, environment, sample.Ai[seed], sample.Metrics, aiSide: true));
            }

            File.WriteAllLines(path, lines);
            return path;
        }

        public Top20ScoreReport Run(
            Func<Top20ScoreSettings, Top20ScoreSettings>? settings = null,
            Top20ModelErrorCertificate? certificate = null,
            Top20ScoreKpiDeclarations? kpis = null)
        {
            var baseSettings = new Top20ScoreSettings(Repetitions: 1_000);
            return Top20ScoreCalculator.Run(new Top20ScoreRequest(
                ManifestPath: BuildManifest(),
                ResultsPath: BuildResults(),
                GeneratedOn: "2026-10-30",
                Settings: settings is null ? baseSettings : settings(baseSettings),
                ModelErrorCertificate: certificate,
                KpiDeclarations: kpis));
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
            bool aiSide)
        {
            var builder = new StringBuilder();
            builder.Append("{\"parseId\":\"").Append(parseId).Append('"')
                .Append(",\"side\":\"").Append(side).Append('"')
                .Append(",\"seed\":").Append(seed)
                .Append(",\"environmentHash\":\"").Append(environment).Append('"')
                .Append(",\"modelHash\":\"model\"")
                .Append(",\"dPersonal\":").Append(personal.ToString("R", CultureInfo.InvariantCulture));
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
            IReadOnlyList<(string Id, double Reference, double Ai)> Metrics);
    }
}
