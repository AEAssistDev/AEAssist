namespace AEAssist4.Framework.Di;

// 标记一个类为 DI 服务，由源生成器（AEAssist4.Analyzers 的 ServiceRegistrationGenerator）
// 自动生成对应注册，免去手写 services.AddXxx。
//
// 用法：
//   [Service]                              → services.AddSingleton<Self>()
//   [Service(typeof(IXxx))]                → services.AddSingleton<IXxx, Self>()
// [Service] 标记特性（声明服务的注册接口）。
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class ServiceAttribute : Attribute
{
    public ServiceAttribute() { }

    public ServiceAttribute(Type serviceType)
    {
        ServiceType = serviceType;
    }

    public Type? ServiceType { get; }
}
