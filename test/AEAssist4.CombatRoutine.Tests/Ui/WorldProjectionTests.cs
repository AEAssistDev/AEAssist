using System.Numerics;
using AEAssist4.Framework.MemApi;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 验证游戏视口坐标和不可见世界坐标的处理。
public sealed class WorldProjectionTests
{
    [Fact]
    public void MapsNormalizedCoordinatesIntoViewportPixels()
    {
        var projection = new WorldProjection(Matrix4x4.Identity, new Vector2(800, 600));

        Assert.True(projection.TryProject(new Vector3(0.5f, -0.5f, 0.5f), out var screen));
        Assert.Equal(new Vector2(600, 450), screen);
    }

    [Fact]
    public void RejectsPointsBehindTheCamera()
    {
        var matrix = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2, 1f, 0.1f, 10f);
        var projection = new WorldProjection(matrix, new Vector2(800, 600));

        Assert.True(projection.TryProject(new Vector3(0f, 0f, -1f), out var screen));
        Assert.Equal(new Vector2(400, 300), screen);
        Assert.False(projection.TryProject(new Vector3(0f, 0f, 1f), out _));
    }

    [Theory]
    [InlineData(2f, 0f, 0.5f)]
    [InlineData(0f, -2f, 0.5f)]
    [InlineData(0f, 0f, 2f)]
    [InlineData(float.NaN, 0f, 0.5f)]
    public void RejectsOffscreenAndInvalidPoints(float x, float y, float z)
    {
        var projection = new WorldProjection(Matrix4x4.Identity, new Vector2(800, 600));

        Assert.False(projection.TryProject(new Vector3(x, y, z), out _));
    }

    [Fact]
    public void RejectsInvalidViewport()
    {
        var projection = new WorldProjection(Matrix4x4.Identity, Vector2.Zero);

        Assert.False(projection.TryProject(new Vector3(0f, 0f, 0.5f), out _));
    }
}
