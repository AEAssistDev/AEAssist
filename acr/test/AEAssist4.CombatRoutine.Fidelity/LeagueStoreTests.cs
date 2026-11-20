using AEAssist.ACR.BardAI.Policy;

using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.BardAI.Trainer.Search;

using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

// 联赛快照（自对弈 R1）的读写纪律。
//
// 钉四件事：同一份快照写两次只留一份、且字节相同；读回来能还原装配与读数；
// 同一指纹配不同内容必须报错（不能悄悄覆盖成另一个自己）；坏文件必须报错而不是被跳过。
public sealed class LeagueStoreTests
{
    private const string GeneratedOn = "2026-11-20";

    [Fact]
    public void AppendingTheSameSnapshotTwiceKeepsOneIdenticalFile()
    {
        using var directory = new TempDirectory();
        var snapshot = Snapshot(PolicyAssembly.Default, Eval("reference", 0.001, 0.002, -0.001));

        var first = LeagueStore.Append(directory.Path, snapshot);
        var firstText = File.ReadAllText(first);
        var second = LeagueStore.Append(directory.Path, snapshot);

        Assert.Equal(first, second);
        Assert.Equal(firstText, File.ReadAllText(second));
        Assert.Single(Directory.GetFiles(directory.Path, "*.json"));
    }

    [Fact]
    public void ASnapshotRoundTripsItsAssemblyKnobsAndReadings()
    {
        using var directory = new TempDirectory();
        var assembly = PolicyAssembly.Default;
        var snapshot = Snapshot(assembly, Eval("reference", 0.001, 0.002, -0.001));
        var path = LeagueStore.Append(directory.Path, snapshot);

        var parsed = LeagueStore.Parse(File.ReadAllText(path), path);

        Assert.Equal(snapshot.Fingerprint, parsed.Fingerprint);
        Assert.Equal(assembly.Hash, parsed.Assembly.Hash);
        Assert.Equal(snapshot.Knobs.Count, parsed.Knobs.Count);
        Assert.Equal(snapshot.Knobs.Select(knob => knob.Value), parsed.Knobs.Select(knob => knob.Value));
        var row = Assert.Single(parsed.Readings);
        Assert.Equal("reference", row.Set);
        Assert.Equal(3, row.Copies);
        Assert.Equal(snapshot.Readings[0].DeltaRatioMedian, row.DeltaRatioMedian, 12);
        Assert.Equal(snapshot.Readings[0].DeltaPotencyMedian, row.DeltaPotencyMedian, 12);
        Assert.Equal(snapshot.Readings[0].DeltaDamageMedian!.Value, row.DeltaDamageMedian!.Value, 12);
    }

    [Fact]
    public void KnobsAreWrittenInTheSearchOrder()
    {
        using var directory = new TempDirectory();
        var assembly = PolicyAssembly.Default;
        var snapshot = Snapshot(assembly, Eval("reference", 0.001));
        var path = LeagueStore.Append(directory.Path, snapshot);

        var parsed = LeagueStore.Parse(File.ReadAllText(path), path);
        Assert.Equal(SearchKnobs.All, parsed.Knobs.Select(knob => knob.Knob));
    }

    [Fact]
    public void AChangedPolicyBecomesASecondMember()
    {
        using var directory = new TempDirectory();
        var start = PolicyAssembly.Default;
        var changedPoint = SearchPoint.From(start, SearchKnobs.All, out _)
            .With(SearchKnob.ApexRagingRemainingMs, 16000);
        var changed = changedPoint.Apply(start, "league-member");

        LeagueStore.Append(directory.Path, Snapshot(start, Eval("reference", 0.001)));
        LeagueStore.Append(directory.Path, Snapshot(changed, Eval("reference", 0.002)));

        Assert.Equal(2, Directory.GetFiles(directory.Path, "*.json").Length);
        Assert.Equal(2, LeagueStore.LoadAll(directory.Path).Count);
    }

    [Fact]
    public void TheSameFingerprintWithDifferentReadingsIsRejected()
    {
        using var directory = new TempDirectory();
        var assembly = PolicyAssembly.Default;
        LeagueStore.Append(directory.Path, Snapshot(assembly, Eval("reference", 0.001)));

        var error = Assert.Throws<InvalidDataException>(() =>
            LeagueStore.Append(directory.Path, Snapshot(assembly, Eval("reference", 0.002))));

        Assert.Contains("different content", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ADamagedLeagueFileIsReportedInsteadOfSkipped()
    {
        using var directory = new TempDirectory();
        File.WriteAllText(Path.Combine(directory.Path, "deadbeef.json"), "{ not json");

        var error = Assert.Throws<InvalidDataException>(() => LeagueStore.LoadAll(directory.Path));

        Assert.Contains("deadbeef.json", error.Message, StringComparison.Ordinal);
        Assert.Contains("not valid JSON", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AMissingLeagueDirectoryIsAnEmptyLeague()
    {
        using var directory = new TempDirectory();
        var missing = Path.Combine(directory.Path, "nope");

        Assert.Empty(LeagueStore.LoadAll(missing));
    }

    private static LeagueSnapshot Snapshot(PolicyAssembly assembly, params SearchEval[] readings) =>
        LeagueSnapshot.Create(
            GeneratedOn,
            "default",
            assembly,
            SearchPoint.From(assembly, SearchKnobs.All, out _),
            readings);

    private static SearchEval Eval(string set, params double[] deltas) =>
        new(
            set,
            deltas.Length,
            PairedDelta.Of(deltas),
            PairedDelta.Of(deltas.Select(delta => delta * 100d).ToList()),
            PairedDelta.Of(deltas.Select(delta => delta * 1000d).ToList()),
            0);

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "AEAssist4.CombatRoutine.Fidelity",
                "league-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
                // 临时目录删不掉不影响断言。
            }
        }
    }
}
