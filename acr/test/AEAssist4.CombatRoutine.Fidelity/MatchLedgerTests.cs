using AEAssist4.BardAI.Trainer.Search;
using AEAssist4.BardAI.Trainer.Scenario;

using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

// 自对弈账本与报告（R6）的读写纪律。
//
// 钉三件事：一行一场能往返；PFSP 胜率 = 成员赢（候选被拒）的比例；报告同输入逐字相同。
public sealed class MatchLedgerTests
{
    private const string Date = "2026-11-20";

    [Fact]
    public void LedgerRoundTripsAndComputesWinRates()
    {
        var directory = Directory.CreateTempSubdirectory("bard-match-ledger-");
        try
        {
            MatchLedger.Append(directory.FullName, Record("aaa", accepted: true));
            MatchLedger.Append(directory.FullName, Record("aaa", accepted: false));
            MatchLedger.Append(directory.FullName, Record("bbb", accepted: true));

            var rows = MatchLedger.Read(directory.FullName);
            Assert.Equal(3, rows.Count);
            Assert.Equal("aaa", rows[0].Opponent);
            Assert.True(rows[0].Accepted);
            Assert.Equal(7, rows[0].Copies);

            var rates = MatchLedger.WinRates(rows);
            Assert.Equal(0.5, rates["aaa"], 12);
            Assert.Equal(0d, rates["bbb"], 12);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void LedgerRejectsAMalformedLine()
    {
        var directory = Directory.CreateTempSubdirectory("bard-match-ledger-");
        try
        {
            MatchLedger.Append(directory.FullName, Record("aaa", accepted: true));
            File.AppendAllText(MatchLedger.PathFor(directory.FullName), "{not json}\n");

            var exception = Assert.Throws<InvalidDataException>(() => MatchLedger.Read(directory.FullName));
            Assert.Contains("line 2", exception.Message);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void ReportIsDeterministicAndCarriesTheVerdict()
    {
        var directory = Directory.CreateTempSubdirectory("bard-self-play-report-");
        try
        {
            var first = Path.Combine(directory.FullName, "a.md");
            var second = Path.Combine(directory.FullName, "b.md");
            var result = new SelfPlayRoundResult(
                Promoted: false,
                Champion: PolicyAssembly.Default,
                Matches: [],
                HardRows: [],
                Opponents: ["aaa"],
                LedgerPath: "artifacts/self-play/test/matches.jsonl",
                ReportPath: "artifacts/self-play/test/report.md",
                Reason: "rejected: 1/1 matches lost; champion reverts to the start");

            SelfPlayReport.Write(first, Date, "test", PolicyAssembly.Default, PolicyAssembly.Default, [], [], [], null, [], result);
            SelfPlayReport.Write(second, Date, "test", PolicyAssembly.Default, PolicyAssembly.Default, [], [], [], null, [], result);

            var text = File.ReadAllText(first);
            Assert.Equal(text, File.ReadAllText(second));
            Assert.Contains("# 自对弈报告 test (2026-11-20)", text);
            Assert.Contains("**rejected**", text);
            Assert.Contains("## 对阵", text);
            Assert.Contains("## 困难样本", text);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static MatchRecord Record(string opponent, bool accepted) =>
        new(Date, "test", 1, "challenger", opponent, "reference", 7, 2, accepted,
            PotencyPassed: true, DamagePassed: accepted, PrinciplesPassed: true,
            HardSetPassed: null, Detail: "potency: not worse");
}
