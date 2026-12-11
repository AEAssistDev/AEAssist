namespace AEAssist4.Framework.Di;

// 标记 DI 单例服务，由源生成器（ServiceRegistrationGenerator）自动注册：
// 无参 [Service] 按自身类型注册；[Service(typeof(IXxx))] 注册为指定服务接口。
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
