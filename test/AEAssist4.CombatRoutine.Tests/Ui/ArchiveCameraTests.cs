using System.Numerics;
using AEAssist4.ImGuiEx.Controls;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 三维档案的投影和拾取必须互逆，避免透视角度导致悬停错位。
public sealed class ArchiveCameraTests
{
    [Fact]
    public void PointerRayRecoversEverySlotAcrossTheShelf()
    {
        var camera = new ArchiveCamera(new Vector3(12, 0, 0), 1.02f, 0.39f, 1);
        for (int i = -11; i <= 11; i++)
        {
            foreach (int x in new[] { -213, 0, 213 })
            {
                var point = new Vector3(x, 0, i * 40);
                Assert.InRange(MathF.Abs(camera.PickDepth(camera.Project(point)) - point.Z), 0, 0.005f);
            }
        }
    }

    [Fact]
    public void FrontCameraCentersTheFileAndMagnifiesNearObjects()
    {
        var camera = new ArchiveCamera(Vector3.Zero, 0, 0.15f, 1);
        Assert.True(Vector2.Distance(new(470, 270), camera.Project(Vector3.Zero)) < 0.01f);
        Assert.True(camera.Project(new(100, 0, 200)).X > camera.Project(new(100, 0, -200)).X);
    }
}
