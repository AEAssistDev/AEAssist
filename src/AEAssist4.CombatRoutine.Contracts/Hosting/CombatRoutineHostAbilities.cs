namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>ACR 聊天指令回调；参数是指令名之后的完整参数字符串（可为空字符串）。</summary>
public delegate void ChatCommandHandler(string arguments);

/// <summary>ACR 跨插件消息回调；参数是来源插件通道名与消息体。</summary>
public delegate void IpcMessageHandler(string sourceChannel, string message);

/// <summary>宿主服务访问门面：按类型获取宿主 DI 容器中的共享程序集服务（如 Dalamud/Lumina）。</summary>
public interface ICombatRoutineHostServices
{
    /// <summary>按类型获取宿主服务；未注册或类型身份不一致时返回 null。</summary>
    T? Get<T>() where T : class;
    /// <summary>按 <see cref="Type"/> 获取宿主服务；未注册时返回 null。</summary>
    object? Get(Type serviceType);
}

/// <summary>宿主提供给 ACR 的原生能力门面；会话关闭时由宿主统一释放并清理注册。</summary>
public interface ICombatRoutineHostAbilities
{
    /// <summary>宿主服务访问门面。</summary>
    ICombatRoutineHostServices Services { get; }
    /// <summary>聊天指令注册门面。</summary>
    IChatCommandHost Commands { get; }
    /// <summary>跨插件消息（IPC）收发门面。</summary>
    IInterPluginHost Ipc { get; }
    /// <summary>游戏内聊天与提示输出门面。</summary>
    IGameChatHost Chat { get; }
    /// <summary>落盘日志输出门面。</summary>
    IGameLogHost Log { get; }
}

/// <summary>聊天指令注册门面；所有方法只接受纯值，可安全跨 ALC 调用。</summary>
public interface IChatCommandHost
{
    /// <summary>注册聊天指令；同一指令重复注册将替换前者。</summary>
    ChatCommandRegistration Register(string command, ChatCommandHandler handler);
    /// <summary>注销聊天指令；未注册时为无操作。</summary>
    void Unregister(string command);
}

/// <summary>聊天指令注册句柄；释放即注销，会话关闭时由宿主兜底释放。</summary>
public abstract class ChatCommandRegistration : IDisposable
{
    /// <summary>已注册的指令原文（含前导斜杠，如 <c>/acr</c>）。</summary>
    public abstract string Command { get; }
    /// <summary>注销该聊天指令注册。</summary>
    public abstract void Dispose();
}

/// <summary>跨插件消息门面；通道名为稳定字符串约定。</summary>
public interface IInterPluginHost
{
    /// <summary>订阅接收通道并绑定消息回调。</summary>
    IpcSubscription Subscribe(string channel, IpcMessageHandler handler);
    /// <summary>注销订阅。</summary>
    void Unsubscribe(IpcSubscription subscription);
    /// <summary>向目标通道发送消息。</summary>
    void Send(string channel, string message);
}

/// <summary>IPC 订阅句柄；释放即注销，会话关闭时由宿主兜底释放。</summary>
public abstract class IpcSubscription : IDisposable
{
    /// <summary>订阅的通道名。</summary>
    public abstract string Channel { get; }
    /// <summary>注销该 IPC 订阅。</summary>
    public abstract void Dispose();
}

/// <summary>
/// 日志输出门面：按包限流写入宿主日志文件（<c>Debug</c> 仅在 Debug 构建或开启详细日志时落盘）；
/// 请勿在每帧回调内高频写入，避免占满主日志队列。
/// </summary>
public interface IGameLogHost
{
    /// <summary>输出调试日志（Release 默认不落盘）。</summary>
    void Debug(string message);
    /// <summary>输出常规信息日志。</summary>
    void Info(string message);
    /// <summary>输出警告日志。</summary>
    void Warning(string message);
    /// <summary>输出错误日志。</summary>
    void Error(string message);
}

/// <summary>游戏内聊天与屏幕提示输出门面。</summary>
public interface IGameChatHost
{
    /// <summary>以 Echo 样式向聊天窗输出文本。</summary>
    void Print(string message);
    /// <summary>以错误样式向聊天窗输出文本。</summary>
    void ShowError(string message);
    /// <summary>显示一条屏幕 toast 提示。</summary>
    void ShowToast(string message);
}

/// <summary>ACR 包可选生命周期接口：宿主在创建 rotation 前调用 <see cref="Start"/>，关闭会话时调用 <see cref="Stop"/>。</summary>
public interface ICombatRoutinePackageHost
{
    /// <summary>会话开始时注入宿主能力门面，用于注册指令与 IPC 句柄。</summary>
    void Start(ICombatRoutineHostAbilities host);
    /// <summary>会话结束时释放注册句柄，随后宿主兜底清理并卸载 ALC。</summary>
    void Stop();
}
