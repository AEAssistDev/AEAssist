using AEAssist4.CombatRoutine.DataPipeline;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>验证 DataPipeline 的通用职业档案加载：诗人旧格式向后兼容派生，以及非诗人通用 JSON 无需填写诗人专属字段。</summary>
public sealed class JobProfileTests
{
    [Fact]
    public void LegacyBardProfileLoadsAndAutoDerivesGenericCollections()
    {
        var profile = JobProfile.Load("brd");

        Assert.Equal("brd", profile.Id);
        Assert.Equal(23u, profile.JobId);
        Assert.Equal(1_001_200u, profile.Statuses.CausticBiteDot);
        Assert.Equal(1_001_201u, profile.Statuses.StormbiteDot);
        Assert.Equal([1_001_200u, 1_001_201u], profile.Statuses.DotStatuses);
        Assert.True(profile.Statuses.IsDot(1_001_200u));
        Assert.True(profile.Statuses.IsDot(1_001_201u));
        Assert.False(profile.Statuses.IsDot(1_000_125u));
        Assert.Contains(1_000_125u, profile.Statuses.SelfBuffStatuses);
        Assert.Contains(1_001_932u, profile.Statuses.SelfBuffStatuses);
        Assert.Contains(1_000_049u, profile.Statuses.SelfBuffStatuses);
        Assert.Equal([1_002_964u, 1_000_786u, 1_001_185u], profile.Statuses.PartyBuffStatuses);
        Assert.Equal([7_406u, 7_407u], profile.Actions.DotApplyActions);
        Assert.Equal([3_560u], profile.Actions.DotRefreshActions);
    }

    [Fact]
    public void NonBardGenericProfileLoadsWithoutBardNamedFields()
    {
        const string whiteMageJson = """
            {
              "schemaVersion": 2,
              "id": "whm",
              "jobId": 24,
              "statuses": {
                "dotStatuses": [1001871],
                "selfBuffStatuses": [1000157, 1003879],
                "partyBuffStatuses": [1000786]
              },
              "actions": {
                "dotApplyActions": [16532],
                "dotRefreshActions": [16532],
                "burstActions": [136, 3571]
              },
              "timing": {
                "dotDurationMs": 30000,
                "globalTickMs": 3000,
                "gcdNominalMs": 2500
              },
              "thresholds": {
                "tickToleranceMs": 50,
                "minSamples": 20
              }
            }
            """;

        var profile = JobProfile.LoadFromJson(whiteMageJson, expectedId: "whm");

        Assert.Equal("whm", profile.Id);
        Assert.Equal(24u, profile.JobId);
        Assert.Equal([1_001_871u], profile.Statuses.DotStatuses);
        Assert.Equal([1_000_157u, 1_003_879u], profile.Statuses.SelfBuffStatuses);
        Assert.Equal([1_000_786u], profile.Statuses.PartyBuffStatuses);
        Assert.True(profile.Statuses.IsDot(1_001_871u));
        Assert.Equal(0u, profile.Statuses.Muse);
        Assert.Equal(0u, profile.Statuses.CausticBiteDot);
        Assert.Equal([16_532u], profile.Actions.DotApplyActions);
        Assert.Equal([16_532u], profile.Actions.DotRefreshActions);
        Assert.Equal([136u, 3_571u], profile.Actions.BurstActions);
        Assert.Equal(0u, profile.Actions.CausticBite);
        Assert.Equal(0u, profile.Actions.IronJaws);
    }

    [Fact]
    public void ZeroDotJobProfileAllowsOmittingDotFieldsAndDuration()
    {
        const string machinistJson = """
            {
              "schemaVersion": 2,
              "id": "mch",
              "jobId": 31,
              "statuses": {
                "selfBuffStatuses": [1000851, 1003866],
                "partyBuffStatuses": [1000786]
              },
              "actions": {
                "burstActions": [2878, 17209]
              },
              "timing": {
                "globalTickMs": 3000,
                "gcdNominalMs": 2500
              },
              "thresholds": {
                "tickToleranceMs": 50,
                "minSamples": 20
              }
            }
            """;

        var profile = JobProfile.LoadFromJson(machinistJson, expectedId: "mch");

        Assert.Empty(profile.Statuses.DotStatuses);
        Assert.Empty(profile.Actions.DotApplyActions);
        Assert.Empty(profile.Actions.DotRefreshActions);
        Assert.Equal([1_000_851u, 1_003_866u], profile.Statuses.SelfBuffStatuses);
        Assert.Equal([2_878u, 17_209u], profile.Actions.BurstActions);
        Assert.Equal(0L, profile.Timing.DotDurationMs);
    }
}
