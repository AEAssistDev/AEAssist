namespace AEAssist4.Framework.Lifecycle;

// 框架生命周期：每帧更新。实现本接口的类会被 App 自动收集进 Update 管线（单 IFramework.Update 入口）。
// Priority 参考 Config/UpdatePriorities 集中常量，编译器强制每个实现者显式声明，消除 [Update] 属性。
public interface IFrameworkUpdate
{
    int Priority { get; }
    void OnFrameworkUpdate();
}
