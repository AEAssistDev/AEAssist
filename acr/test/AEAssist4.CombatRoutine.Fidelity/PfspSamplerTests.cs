using AEAssist.ACR.BardAI.Policy;

using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.BardAI.Trainer.Search;

using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

// PFSP 采样（自对弈 R2）：权重口径、可复现、无放回。
//
// 钉的是"对手选择"这件事本身：没赢过的成员权重要更高；同一 tag+轮次必须抽到同一组；
// 一轮里不能让同一个成员出现两次；同一联赛里出现两个相同指纹必须报错。
public sealed class PfspSamplerTests
{
    private const string Tag = "unit";

    [Fact]
    public void WeightsFavorMembersTheCandidateKeepsLosingTo()
    {
        var members = new[] { Member(8_000), Member(12_000), Member(16_000) };
        var rates = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            [members[0].Fingerprint] = 1.0,
            [members[1].Fingerprint] = 0.5,
            [members[2].Fingerprint] = 0.0,
        };

        var weights = PfspSampler.Weights(members, rates);

        Assert.Equal(1d, weights.Sum(), 12);
        Assert.Equal(0d, weights[0], 12);
        Assert.True(weights[2] > weights[1], $"expected the never-beaten member to dominate: {weights[2]} vs {weights[1]}");
    }

    [Fact]
    public void AnAllWinLeagueFallsBackToUniformWeights()
    {
        var members = new[] { Member(8_000), Member(12_000), Member(16_000) };
        var rates = members.ToDictionary(member => member.Fingerprint, _ => 1.0, StringComparer.Ordinal);

        var weights = PfspSampler.Weights(members, rates);

        foreach (var weight in weights)
            Assert.Equal(1d / 3d, weight, 12);
    }

    [Fact]
    public void SamplingIsDeterministicForTheSameTagAndRound()
    {
        var members = new[] { Member(8_000), Member(12_000), Member(16_000), Member(20_000) };
        var rates = new Dictionary<string, double>(StringComparer.Ordinal);

        var first = PfspSampler.Pick(members, rates, 2, new Random(PfspSampler.SeedFor(Tag, 1)));
        var second = PfspSampler.Pick(members, rates, 2, new Random(PfspSampler.SeedFor(Tag, 1)));

        Assert.Equal(
            first.Select(member => member.Fingerprint),
            second.Select(member => member.Fingerprint));
    }

    [Fact]
    public void SamplingIsWithoutReplacement()
    {
        var members = new[] { Member(8_000), Member(12_000), Member(16_000), Member(20_000), Member(24_000) };
        var rates = new Dictionary<string, double>(StringComparer.Ordinal);

        var picks = PfspSampler.Pick(members, rates, 3, new Random(PfspSampler.SeedFor(Tag, 2)));

        Assert.Equal(3, picks.Count);
        Assert.Equal(3, picks.Select(member => member.Fingerprint).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void TheNeverBeatenMemberIsPickedMoreOftenThanTheBeatenOne()
    {
        var members = new[] { Member(8_000), Member(12_000), Member(16_000) };
        var rates = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            [members[0].Fingerprint] = 1.0,
            [members[1].Fingerprint] = 0.5,
            [members[2].Fingerprint] = 0.0,
        };

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < 500; i++)
        {
            var pick = Assert.Single(PfspSampler.Pick(members, rates, 1, new Random(PfspSampler.SeedFor(Tag, i))));
            counts[pick.Fingerprint] = counts.GetValueOrDefault(pick.Fingerprint) + 1;
        }

        var never = counts.GetValueOrDefault(members[2].Fingerprint);
        var half = counts.GetValueOrDefault(members[1].Fingerprint);
        var beaten = counts.GetValueOrDefault(members[0].Fingerprint);
        Assert.True(never > half, $"never-beaten={never} half={half}");
        Assert.True(half > beaten, $"half={half} beaten={beaten}");
    }

    [Fact]
    public void ADuplicateMemberIsRejected()
    {
        var member = Member(8_000);
        var error = Assert.Throws<InvalidDataException>(() =>
            PfspSampler.Weights([member, member], new Dictionary<string, double>()));

        Assert.Contains("twice", error.Message, StringComparison.Ordinal);
    }

    private static LeagueSnapshot Member(int apexRagingRemainingMs)
    {
        var start = PolicyAssembly.Default;
        var point = SearchPoint.From(start, SearchKnobs.All, out _)
            .With(SearchKnob.ApexRagingRemainingMs, apexRagingRemainingMs);
        var assembly = point.Apply(start, $"member-{apexRagingRemainingMs}");
        return LeagueSnapshot.Create(
            "2026-11-20",
            Tag,
            assembly,
            point,
            [new SearchEval("reference", 1, PairedDelta.Of([0.001]), PairedDelta.Of([1d]), PairedDelta.Of([1000d]), 0)]);
    }
}
