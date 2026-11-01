using System.Globalization;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// M0：机制 profile 的可追溯性。研究资料可以进仓库，但必须把"未确认"写成机读清单；
// 只有显式 --allow-research 才允许拿它跑训练器，而哈希对不上连研究模式都不放行——
// 那种情况说明 profile 描述的是另一张技能表。
public class MechanicsProfileManifestTests
{
    private static readonly string ProfilePath =
        Path.Combine(FindRepositoryRoot(), "test", "AEAssist4.Simulation", "Profiles", "brd-research-7x-l100.json");

    [Fact]
    public void TheProfileIsDeployableAndResolvesEveryMechanicQuestion()
    {
        var manifest = MechanicsProfileManifest.Load(ProfilePath);

        Assert.Equal("brd-research-7x-l100", manifest.Id);
        Assert.Equal(3, manifest.SchemaVersion);
        Assert.Equal(MechanicsProfileManifest.CurrentSchemaVersion, manifest.SchemaVersion);
        Assert.Equal(MechanicsProfileManifest.CurrentFactsHash, manifest.FactsHash);
        Assert.Equal(40, manifest.FactActions);
        Assert.Equal(15, manifest.FactStatuses);
        Assert.True(manifest.Deployable);
        Assert.Empty(manifest.Unresolved);
        Assert.Equal(6, manifest.Evidence.Count(item => item.Kind == "owner"));
        Assert.Equal(3, manifest.Evidence.Count(item => item.Kind == "log"));
        // 没有真机探针就不许写 probe：B7 的证据只能落在 owner + log 上。
        Assert.DoesNotContain(manifest.Evidence, item => item.Kind == "probe");
        Assert.All(
            manifest.Evidence.Where(item => item.Kind == "owner"),
            item => Assert.True(item.Claim.StartsWith("owner:", StringComparison.Ordinal), $"owner claim must start with 'owner:': {item.Claim}"));

        // B7：每条曾挂起的机制问题都要在证据里留下可审计的去向，而不是被静默删掉。
        var text = string.Join('\n', manifest.Evidence.Select(item => item.Reference + " " + item.Claim));
        foreach (var id in new[]
                 {
                     "song-judgement-count", "song-proc-rolls", "dot-tick-phase", "cast-end-application",
                     "self-buff-ordering", "auto-attack-excluded", "input-queue-depth"
                 })
            Assert.Contains(id, text, StringComparison.Ordinal);
    }

    [Fact]
    public void TheTableHashMatchesTheDeclaredActionTable()
    {
        var manifest = MechanicsProfileManifest.Load(ProfilePath);

        Assert.Equal(manifest.TableHash, MechanicsProfileHash.Compute(SimulatedActionSpecs.BardDefaults));
    }

    [Fact]
    public void TheHashIsOrderIndependentAndStable()
    {
        var forward = MechanicsProfileHash.Compute(SimulatedActionSpecs.BardDefaults);
        var reversed = SimulatedActionSpecs.BardDefaults.Reverse().ToArray();

        Assert.Equal(forward, MechanicsProfileHash.Compute(reversed));
        Assert.Equal(forward, MechanicsProfileHash.Compute(SimulatedActionSpecs.BardDefaults));
        Assert.Equal(64, forward.Length);
    }

    // `sv-SE` 的负号是 U+2212：整数按 CurrentCulture 格式化会让同一张表算出两个哈希，
    // 于是 json 里的 `-1` 哨兵与灵魂之声 `-100` 这两个负数成为不确定性来源（复核意见 P2）。
    [Fact]
    public void TheHashDoesNotDependOnTheCurrentCulture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var invariant = MechanicsProfileHash.Compute(SimulatedActionSpecs.BardDefaults);

            CultureInfo.CurrentCulture = new CultureInfo("sv-SE");
            var swedish = MechanicsProfileHash.Compute(SimulatedActionSpecs.BardDefaults);

            Assert.Equal(invariant, swedish);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    // 覆盖每一个行为字段：删掉/漏掉一列时，这条会红，而不是靠"重算 json 就绿了"。
    [Fact]
    public void TheHashChangesWhenABehaviourBearingFieldChanges()
    {
        var baseline = MechanicsProfileHash.Compute(SimulatedActionSpecs.BardDefaults);
        var source = SimulatedActionSpecs.BardDefaults.ToArray();

        Assert.NotEqual(baseline, MechanicsProfileHash.Compute(
            Mutate(source, 36977, spec => spec with { Potency = 701 })));

        Assert.NotEqual(baseline, MechanicsProfileHash.Compute(
            Mutate(source, 36977, spec => spec with
            {
                AppliedStatuses = [new SimulatedAppliedStatus(3863, 29_999, Side: SimulatedStatusSide.Self)]
            })));

        Assert.NotEqual(baseline, MechanicsProfileHash.Compute(
            Mutate(source, 97, spec => spec with
            {
                GaugeEffects = [SimulatedGaugeEffect.Add(SimulatedGaugeField.SoulVoice, 5)]
            })));

        Assert.NotEqual(baseline, MechanicsProfileHash.Compute(
            Mutate(source, 36977, spec => spec with { ConsumedStatuses = [] })));

        Assert.NotEqual(baseline, MechanicsProfileHash.Compute(
            Mutate(source, 7409, spec => spec with { ConsumeOnlyFirstAvailableStatus = false })));

        // 择一消耗按顺序裁决，不能把状态集合排序后当成相同机制。
        Assert.NotEqual(baseline, MechanicsProfileHash.Compute(
            Mutate(source, 7409, spec => spec with { ConsumedStatuses = [3861, 128] })));
    }

    [Fact]
    public void AResearchProfileStillNeedsAnExplicitOptIn()
    {
        var hash = MechanicsProfileHash.Compute(SimulatedActionSpecs.BardDefaults);
        var manifest = MechanicsProfileManifest.Parse(
            Json(evidence: Evidence(), unresolved: Unresolved("still-open"), tableHash: hash));

        var exception = Assert.Throws<ProfileNotCalibratedException>(() => manifest.RequireDeployable(hash));
        Assert.Contains("still-open", exception.Message);

        // 显式研究模式放行"未确认"，但仍然要求同一张表。
        manifest.RequireDeployable(hash, allowResearch: true);
    }

    [Fact]
    public void AStaleTableHashIsRejectedEvenInResearchMode()
    {
        var manifest = MechanicsProfileManifest.Load(ProfilePath);

        var exception = Assert.Throws<ProfileNotCalibratedException>(
            () => manifest.RequireDeployable(new string('0', 64), allowResearch: true));
        Assert.Contains("hashes to", exception.Message);
    }

    [Fact]
    public void ADeployableProfileIsAcceptedWithoutTheResearchOptIn()
    {
        var manifest = MechanicsProfileManifest.Parse(Json(evidence: ProbeEvidence(), unresolved: "[]", deployable: true));

        Assert.True(manifest.Deployable);
        manifest.RequireDeployable(manifest.TableHash);
    }

    [Fact]
    public void AProfileWithoutEvidenceIsRejected()
    {
        var exception = Assert.Throws<ProfileNotCalibratedException>(
            () => MechanicsProfileManifest.Parse(Json(evidence: "[]", unresolved: Unresolved("still-open"))));

        Assert.Contains("no evidence", exception.Message);
    }

    [Fact]
    public void ADeployableProfileMayUseOwnerAndLogWithoutProbe()
    {
        var manifest = MechanicsProfileManifest.Parse(
            Json(evidence: OwnerAndLogEvidence(), unresolved: "[]", deployable: true));

        Assert.True(manifest.Deployable);
        manifest.RequireDeployable(manifest.TableHash);
    }

    [Fact]
    public void ADeployableProfileNeedsProbeOrOwnerAndLog()
    {
        var exception = Assert.Throws<ProfileNotCalibratedException>(
            () => MechanicsProfileManifest.Parse(Json(evidence: Evidence(), unresolved: "[]", deployable: true)));
        Assert.Contains("owner+log", exception.Message);

        var ownerOnly = Assert.Throws<ProfileNotCalibratedException>(
            () => MechanicsProfileManifest.Parse(Json(evidence: OwnerEvidence(), unresolved: "[]", deployable: true)));
        Assert.Contains("owner+log", ownerOnly.Message);

        var logOnly = Assert.Throws<ProfileNotCalibratedException>(
            () => MechanicsProfileManifest.Parse(Json(evidence: LogEvidence(), unresolved: "[]", deployable: true)));
        Assert.Contains("owner+log", logOnly.Message);
    }

    [Fact]
    public void AnOwnerClaimMustNameTheOwner()
    {
        var evidence = """[{"kind":"owner","reference":"docs/plans/x.md","claim":"a decision"}]""";

        var exception = Assert.Throws<ProfileNotCalibratedException>(
            () => MechanicsProfileManifest.Parse(Json(evidence: evidence, unresolved: Unresolved("still-open"))));

        Assert.Contains("owner:", exception.Message);
    }

    [Fact]
    public void ALogReferenceMustDeclareItsSampleCount()
    {
        var evidence = """[{"kind":"log","reference":"artifacts/fflogs/x","claim":"cached logs"}]""";

        var exception = Assert.Throws<ProfileNotCalibratedException>(
            () => MechanicsProfileManifest.Parse(Json(evidence: evidence, unresolved: Unresolved("still-open"))));

        Assert.Contains("n=<count>", exception.Message);
    }

    [Fact]
    public void ALogReferenceWithFewerThanTenSamplesIsRejected()
    {
        var exception = Assert.Throws<ProfileNotCalibratedException>(
            () => MechanicsProfileManifest.Parse(Json(evidence: LogEvidence(9), unresolved: Unresolved("still-open"))));

        Assert.Contains("n=<count>", exception.Message);
    }

    [Fact]
    public void ADeployableProfileMayNotCarryUnresolvedMechanics()
    {
        var exception = Assert.Throws<ProfileNotCalibratedException>(
            () => MechanicsProfileManifest.Parse(Json(evidence: ProbeEvidence(), unresolved: Unresolved("still-open"), deployable: true)));

        Assert.Contains("deployable", exception.Message);
    }

    [Fact]
    public void AResearchProfileMustSayWhyItIsNotDeployable()
    {
        var exception = Assert.Throws<ProfileNotCalibratedException>(
            () => MechanicsProfileManifest.Parse(Json(evidence: Evidence(), unresolved: "[]")));

        Assert.Contains("no unresolved mechanic", exception.Message);
    }

    [Fact]
    public void AnUnknownEvidenceKindIsRejected()
    {
        var evidence = """[{"kind":"vibes","reference":"x","claim":"y"}]""";

        var exception = Assert.Throws<ProfileNotCalibratedException>(
            () => MechanicsProfileManifest.Parse(Json(evidence: evidence, unresolved: Unresolved("still-open"))));

        Assert.Contains("vibes", exception.Message);
    }

    [Fact]
    public void DuplicateUnresolvedIdsAreRejected()
    {
        var exception = Assert.Throws<ProfileNotCalibratedException>(
            () => MechanicsProfileManifest.Parse(Json(evidence: Evidence(), unresolved: Unresolved("same", "same"))));

        Assert.Contains("twice", exception.Message);
    }

    [Fact]
    public void ASchemaVersionMismatchIsRejected()
    {
        var exception = Assert.Throws<ProfileNotCalibratedException>(
            () => MechanicsProfileManifest.Parse(Json(evidence: Evidence(), unresolved: Unresolved("still-open"), schemaVersion: 4)));

        Assert.Contains("schemaVersion", exception.Message);
    }

    [Fact]
    public void AMissingFactsSectionIsRejected()
    {
        var exception = Assert.Throws<ProfileNotCalibratedException>(
            () => MechanicsProfileManifest.Parse(Json(evidence: Evidence(), unresolved: Unresolved("still-open"), includeFacts: false)));

        Assert.Contains("facts", exception.Message);
    }

    [Fact]
    public void AFactsHashMismatchIsRejected()
    {
        var exception = Assert.Throws<ProfileNotCalibratedException>(
            () => MechanicsProfileManifest.Parse(Json(
                evidence: Evidence(),
                unresolved: Unresolved("still-open"),
                factsHash: new string('a', 64))));

        Assert.Contains("factsHash", exception.Message);
    }

    [Fact]
    public void AMalformedTableHashIsRejected()
    {
        var exception = Assert.Throws<ProfileNotCalibratedException>(
            () => MechanicsProfileManifest.Parse(Json(evidence: Evidence(), unresolved: Unresolved("still-open"), tableHash: "not-a-hash")));

        Assert.Contains("tableHash", exception.Message);
    }

    [Fact]
    public void InvalidJsonIsRejected()
    {
        Assert.Throws<ProfileNotCalibratedException>(() => MechanicsProfileManifest.Parse("{"));
    }

    [Fact]
    public void ANonStringTitleIsRejected()
    {
        var exception = Assert.Throws<ProfileNotCalibratedException>(
            () => MechanicsProfileManifest.Parse(Json(evidence: Evidence(), unresolved: Unresolved("still-open"), extra: ",\"title\":42")));

        Assert.Contains("title", exception.Message);
    }

    [Fact]
    public void ResonantArrowAndRadiantEncoreAreGcds()
    {
        Assert.Equal(SimulatedActionKind.Gcd, Spec(36976).Kind); // resonant-arrow
        Assert.Equal(SimulatedActionKind.Gcd, Spec(36977).Kind); // radiant-encore
        Assert.Equal(700f, Spec(36977).Potency);
    }

    [Fact]
    public void RadiantFinaleRecastIs110Seconds()
    {
        var finale = Spec(25785);

        Assert.Equal(SimulatedActionKind.Ogcd, finale.Kind);
        Assert.Equal(110_000f, finale.RecastMs);
    }

    private static SimulatedActionSpec Spec(uint actionId) =>
        Assert.Single(SimulatedActionSpecs.BardDefaults, spec => spec.ActionId == actionId);

    private static SimulatedActionSpec[] Mutate(
        SimulatedActionSpec[] source,
        uint actionId,
        Func<SimulatedActionSpec, SimulatedActionSpec> mutate)
    {
        var copy = source.ToArray();
        var index = Array.FindIndex(copy, spec => spec.ActionId == actionId);
        copy[index] = mutate(copy[index]);
        return copy;
    }

    private static string Evidence() =>
        """[{"kind":"code","reference":"test/AEAssist4.Simulation/SimulatedActionSpec.cs:180","claim":"the table under test"}]""";

    private static string ProbeEvidence() =>
        """[{"kind":"probe","reference":"docs/world-probe.md","claim":"real-machine probe"}]""";

    private static string OwnerEvidence() =>
        """[{"kind":"owner","reference":"docs/plans/x.md (B0)","claim":"owner: a recorded decision"}]""";

    private static string LogEvidence(int samples = 20) =>
        $$"""[{"kind":"log","reference":"artifacts/fflogs/x n={{samples}}","claim":"cached log review"}]""";

    private static string OwnerAndLogEvidence() =>
        "[" + OwnerEvidence()[1..^1] + "," + LogEvidence()[1..^1] + "]";

    private static string Unresolved(params string[] ids) =>
        "[" + string.Join(",", ids.Select(id => $$"""{"id":"{{id}}","question":"q","currentDefault":"d","probe":"p"}""")) + "]";

    private static string Json(
        string evidence,
        string unresolved,
        bool deployable = false,
        int schemaVersion = 3,
        string? tableHash = null,
        string? factsHash = null,
        bool includeFacts = true,
        string extra = "")
    {
        var hash = tableHash ?? new string('0', 64);
        var facts = includeFacts
            ? $$""", "facts": {"factsHash": "{{factsHash ?? MechanicsProfileManifest.CurrentFactsHash}}", "actions": 40, "statuses": 15}"""
            : string.Empty;
        return $$"""
            {
              "id": "inline-test",
              "schemaVersion": {{schemaVersion}},
              "tableHash": "{{hash}}"{{facts}},
              "deployable": {{(deployable ? "true" : "false")}}{{extra}},
              "evidence": {{evidence}},
              "unresolved": {{unresolved}}
            }
            """;
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AEAssist4.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException();
    }
}
