using System.Numerics;

namespace AEAssist4.Framework.MemApi;

// 返回由渲染器持有的本帧纹理；跨窗口复用，设备更换或服务销毁时释放。
public interface IArchiveRenderer
{
    nint Render(ReadOnlySpan<Vector4> parameters);
    // 关闭后允许下次打开时重试失败的初始化。
    void OnWindowClosed();
    // 原生窗口读上一帧的 BGRA 结果，GPU 忙时沿用上一张图。
    bool RenderPixels(ReadOnlySpan<Vector4> parameters, Span<uint> pixels);
}

// 只有独立模拟器需要跨 D3D / GL 搬运；游戏直接使用原生纹理。
public interface IArchivePreview
{
    nint Upload(int width, int height, int stride, nint rgba);
    void ReleasePreview();
}
