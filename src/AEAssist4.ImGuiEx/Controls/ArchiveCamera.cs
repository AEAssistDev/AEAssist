using System.Numerics;

namespace AEAssist4.ImGuiEx.Controls;

/// <summary>档案架透视相机。世界坐标 Y 向上、Z 沿槽位递增，取景面为 940×540。</summary>
public readonly struct ArchiveCamera
{
    private const float Distance = 2440;
    private readonly Matrix4x4 _viewProjection;
    private readonly Vector3 _right, _up, _back;
    private readonly float _focal;
    private readonly Vector3 _eye;

    /// <summary>围绕注视点旋转并调整焦距。</summary>
    public ArchiveCamera(Vector3 target, float yaw, float pitch, float zoom)
    {
        _back = new(-MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));
        _right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, _back));
        _up = Vector3.Cross(_back, _right);
        _eye = target + Distance * _back;
        _focal = Distance * zoom;
        _viewProjection = Matrix4x4.CreateLookAt(_eye, target, Vector3.UnitY)
            * Matrix4x4.CreatePerspectiveFieldOfView(2 * MathF.Atan(270 / _focal), 940f / 540, 10, 6000);
    }

    /// <summary>把三维顶点投影到绘图坐标。</summary>
    public Vector2 Project(Vector3 v)
    {
        var clip = Vector4.Transform(new Vector4(v, 1), _viewProjection);
        return new(470 + 470 * clip.X / clip.W, 270 - 270 * clip.Y / clip.W);
    }

    /// <summary>鼠标射线与未抬升时的架顶相交，避免波浪造成选中槽位抖动。</summary>
    public float PickDepth(Vector2 p)
    {
        var ray = (p.X - 470) * _right + (270 - p.Y) * _up - _focal * _back;
        return _eye.Z - ray.Z * (_eye.Y / ray.Y);
    }

    /// <summary>由视线、表面法线和左上方柔光源计算高光。</summary>
    public float Shine(Vector3 normal)
    {
        var half = Vector3.Normalize(_back + new Vector3(-0.49f, 0.82f, 0.30f));
        return MathF.Pow(MathF.Max(0, Vector3.Dot(normal, half)), 14);
    }
}
