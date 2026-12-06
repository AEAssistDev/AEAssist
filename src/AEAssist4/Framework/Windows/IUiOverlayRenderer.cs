namespace AEAssist4.Framework.Windows;

// 运行期动态浮层渲染接口：由各业务模块实现并通过容器注册（IEnumerable<IUiOverlayRenderer>），
// 由 CoreEntry 在 IUiBuilder.Draw 上统一订阅驱动，避免 Framework 反向依赖具体模块实现。
public interface IUiOverlayRenderer
{
    /// <summary>在当前 ImGui 绘制帧内渲染浮层内容。</summary>
    void Draw();
}
