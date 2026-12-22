using System.Numerics;
using AEAssist4.Framework.MemApi;
using AEAssist4.Simulator.Mocks;
using AEAssist4.TrustReplay;
using AEAssist4.TrustReplay.Data;
using AEAssist4.TrustReplay.Waymarks;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// 验证 <c>Em-Six/FFXIVWaymarkPresets</c> 纯 JSON 标点导入、分层解析与无标点降级、
/// <see cref="MockMemApiFieldMarkers"/>、自动坐标标定（含 100x 缩放）及稀疏轨迹重建。
/// </summary>
public sealed class WaymarkPresetAndCalibrationTests
{
    [Fact]
    public void WaymarkPresetCodecParsesSingleAndArrayAndConvertsToFieldMarkerStates()
    {
        const string singleJson = """
            {
              "Name": "UCOB - Game8",
              "MapID": 733,
              "A": { "X": 0.0, "Y": 0.0, "Z": -18.5, "ID": 0, "Active": true },
              "B": { "X": 18.5, "Y": 0.0, "Z": 0.0, "ID": 1, "Active": true },
              "Four": { "X": 0.0, "Y": 0.0, "Z": 0.0, "ID": 7, "Active": false }
            }
            """;

        var preset = WaymarkPresetCodec.ParseSingle(singleJson);
        Assert.Equal("UCOB - Game8", preset.Name);
        Assert.Equal(733u, preset.MapId);
        Assert.True(preset.HasAnyActive);

        var markers = preset.ToFieldMarkerStates();
        Assert.Equal(IMemApiFieldMarkers.SlotCount, markers.Length);
        Assert.True(markers[0].Active);
        Assert.Equal(-18500, markers[0].ZMm);
        Assert.True(markers[1].Active);
        Assert.Equal(18500, markers[1].XMm);
        Assert.False(markers[7].Active);

        // Array form (common on Em-Six wiki pages)
        var arrayJson = $"[{singleJson}, {{\"Name\":\"Alt\",\"MapID\":777,\"A\":{{\"X\":100,\"Y\":0,\"Z\":89,\"ID\":0,\"Active\":true}}}}]";
        var list = WaymarkPresetCodec.ParseMany(arrayJson);
        Assert.Equal(2, list.Count);
        Assert.Equal(777u, list[1].MapId);

        // Round-trip serialization
        var serialized = WaymarkPresetCodec.Serialize(WaymarkPresetCodec.FromFieldMarkerStates("RT", 733u, markers));
        var roundTrip = WaymarkPresetCodec.ParseSingle(serialized);
        Assert.Equal("RT", roundTrip.Name);
        Assert.Equal(18500, roundTrip.ToFieldMarkerStates()[1].XMm);

        // Empty / null input never throws
        Assert.False(WaymarkPresetCodec.ParseSingle("").HasAnyActive);
        Assert.False(WaymarkPresetCodec.ParseSingle(null).HasAnyActive);
    }

    [Fact]
    public void MockMemApiFieldMarkersDefaultsEmptyAndSupportsLoadAndClear()
    {
        var mock = new MockMemApiFieldMarkers();
        Assert.False(mock.HasAnyActive);

        Span<FieldMarkerState> buf = stackalloc FieldMarkerState[IMemApiFieldMarkers.SlotCount];
        Assert.True(mock.TryReadAll(buf));
        for (var i = 0; i < buf.Length; i++)
            Assert.False(buf[i].Active);

        Assert.True(mock.Place(0, 1000, 0, -2000));
        Assert.True(mock.HasAnyActive);
        Assert.True(mock.TryReadAll(buf));
        Assert.Equal(new FieldMarkerState(true, 1000, 0, -2000), buf[0]);

        Assert.True(mock.Clear(0));
        Assert.False(mock.HasAnyActive);

        mock.Load([new FieldMarkerState(true, 5000, 0, 5000)]);
        Assert.True(mock.HasAnyActive);
        mock.ClearAll();
        Assert.False(mock.HasAnyActive);
    }

    [Fact]
    public void WaymarkLibraryResolvesBuiltInOverridesAndDegradesCleanlyWhenMissing()
    {
        var tempOverride = Path.Combine(Path.GetTempPath(), "ae-wm-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var lib = new WaymarkLibrary(builtInRoot: null, userOverrideRoot: tempOverride);
            var missing = lib.Resolve("nonexistent_encounter", "game8");
            Assert.False(missing.HasWaymarks);
            Assert.Equal("none", missing.Source);

            var builtIn = lib.Resolve("ucob", "game8");
            Assert.True(builtIn.HasWaymarks);
            Assert.Equal(733u, builtIn.Preset.MapId);
            Assert.Equal("built-in", builtIn.Source);

            var disabled = lib.Resolve("ucob", "game8", disableWaymarks: true);
            Assert.False(disabled.HasWaymarks);

            // User override takes precedence
            var custom = new WaymarkPresetDocument
            {
                Name = "Custom UCOB",
                MapId = 733u,
                A = new WaymarkSlotJson { X = 0f, Y = 0f, Z = -15f, Id = 0, Active = true },
            };
            lib.SaveUserOverride("ucob", "custom-test", custom);
            var resolved = lib.Resolve("ucob", "custom-test");
            Assert.True(resolved.HasWaymarks);
            Assert.Equal("user-override", resolved.Source);
            Assert.Equal("Custom UCOB", resolved.Preset.Name);
        }
        finally
        {
            if (Directory.Exists(tempOverride))
                Directory.Delete(tempOverride, recursive: true);
        }
    }

    [Fact]
    public void ArenaCoordinateCalibratorScales100xAndRecentersWithoutRequiringWaymarks()
    {
        var raw = new ReplayFightTimeline
        {
            FightKey = "TEST_100X",
            TerritoryId = 777u,
            ModuleKeyHint = "uwu",
            DurationMs = 10_000L,
            Actors =
            [
                new ReplayActorTrack
                {
                    ActorId = 1,
                    ObjectId = 0x10001UL,
                    Kind = ReplayEntityKind.Player,
                    Waypoints =
                    [
                        new ReplayActorWaypoint(0, 0f, -500f, 0f),
                        new ReplayActorWaypoint(2_000, 1000f, 500f, 0f),
                        new ReplayActorWaypoint(4_000, -1000f, 0f, 0f),
                    ],
                },
            ],
        };

        var (calibrated, report) = ArenaCoordinateCalibrator.Calibrate(raw, "uwu", optionalWaymarks: null);
        Assert.Equal(0.01f, report.CoordScale);
        Assert.Null(report.WaymarkCrossCheckErrorYalms);
        Assert.True(report.Confidence > 0.3f);

        // UWU standard center is (100, 100), so calibrated poses must land near (100, 100).
        var wps = calibrated.Actors[0].Waypoints;
        Assert.InRange(wps[0].X, 85f, 115f);
        Assert.InRange(wps[0].Z, 85f, 115f);
    }

    [Fact]
    public void SparseTrajectoryReconstructorSnapsTeleportsAndSmoothsNormalMovement()
    {
        var track = new ReplayActorTrack
        {
            ActorId = 1,
            ObjectId = 1UL,
            Kind = ReplayEntityKind.Player,
            Waypoints =
            [
                new ReplayActorWaypoint(0L, 0f, 0f, 0f),
                new ReplayActorWaypoint(1_000L, 5f, 0f, 0f),      // 5 y/s -> smooth lerp
                new ReplayActorWaypoint(1_200L, 25f, 0f, 0f),     // 20y in 0.2s (100 y/s) -> teleport snap
            ],
        };

        SparseTrajectoryReconstructor.SamplePoseClamped(track, 500L, out var midPos, out _, out var midMoving, out _, out var midTeleport);
        Assert.False(midTeleport);
        Assert.True(midMoving);
        Assert.InRange(midPos.X, 2.4f, 2.6f);

        SparseTrajectoryReconstructor.SamplePoseClamped(track, 1_050L, out var snapEarly, out _, out _, out _, out var earlyTeleport);
        Assert.True(earlyTeleport);
        Assert.Equal(5f, snapEarly.X);

        SparseTrajectoryReconstructor.SamplePoseClamped(track, 1_150L, out var snapLate, out _, out _, out _, out var lateTeleport);
        Assert.True(lateTeleport);
        Assert.Equal(25f, snapLate.X);
    }
}
