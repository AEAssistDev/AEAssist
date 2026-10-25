namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>ACR 聊天指令回调；参数是指令名之后的完整参数字符串（可为空字符串）。</summary>
public delegate void ChatCommandHandler(string arguments);

/// <summary>ACR 跨插件消息回调；参数是来源插件通道名与消息体。</summary>
public delegate void IpcMessageHandler(string sourceChannel, string message);

// 宿主服务访问门面：ACR 可按类型获取宿主 DI 容器中的 Dalamud 服务。
// T 必须来自宿主与 ACR 共享的程序集（Dalamud/Lumina 等），否则类型身份不一致，Get 返回 null。
public interface ICombatRoutineHostServices
{
    // 按类型获取一个宿主服务；未注册或类型身份不一致时返回 null。
    T? Get<T>() where T : class;
    // 按 Type 获取一个宿主服务；未注册时返回 null。
    object? Get(Type serviceType);
}

// 宿主提供给 ACR 的原生能力门面。宿主为每个包会话创建一个实例：
// ACR 在 ICombatRoutinePackageHost.Start(host) 中拿到它并注册能力，
// 会话关闭时宿主先调用 Stop()、再释放本门面（兜底清理所有注册），
// 最后才卸载包 ALC——因此 ACR 无需担心注册泄漏阻塞卸载。
public interface ICombatRoutineHostAbilities
{
    // 宿主服务访问门面（如 IClientState / IFramework / IDataManager）。
    ICombatRoutineHostServices Services { get; }
    // 聊天指令注册（如 /acr 触发 ACR 内部命令）。
    IChatCommandHost Commands { get; }
    // 跨插件消息（Dalamud IPC）收发。
    IInterPluginHost Ipc { get; }
    // 游戏内聊天与提示输出。
    IGameChatHost Chat { get; }
    // 落盘日志输出。
    IGameLogHost Log { get; }
}

// 聊天指令注册门面。所有方法只接受纯值，可安全跨 ALC 边界调用。
public interface IChatCommandHost
{
    // 注册聊天指令；同一指令重复注册会替换旧回调。
    ChatCommandRegistration Register(string command, ChatCommandHandler handler);
    // 注销聊天指令；未注册的指令为无操作。
    void Unregister(string command);
}

// 聊天指令注册句柄。Dispose 即注销；宿主在会话关闭时会兜底释放。
public abstract class ChatCommandRegistration : IDisposable
{
    // 注册的指令原文（含前导斜杠，如 "/acr"）。
    public abstract string Command { get; }
    /// <summary>注销该聊天指令注册。</summary>
    public abstract void Dispose();
}

// 跨插件消息门面。通道名是稳定字符串约定，由 ACR 自行命名。
public interface IInterPluginHost
{
    // 订阅一个接收通道；宿主把消息派发给 handler。
    IpcSubscription Subscribe(string channel, IpcMessageHandler handler);
    // 注销订阅。
    void Unsubscribe(IpcSubscription subscription);
    // 向目标通道发送消息。
    void Send(string channel, string message);
}

// IPC 订阅句柄。Dispose 即注销；宿主在会话关闭时会兜底释放。
public abstract class IpcSubscription : IDisposable
{
    // 订阅的通道名。
    public abstract string Channel { get; }
    /// <summary>注销该 IPC 订阅。</summary>
    public abstract void Dispose();
}

// 日志输出门面：ACR 把自己的运行过程写进宿主日志文件（`<插件目录>/Log/Log-*.log`）。
//
// 两条要知道的：
//
// - 消息会带包名前缀（`ACR[<目录名>]`），事后按来源 grep 得出来；
// - **`Debug` 只在 Debug 构建、或用户打开了"详细日志"开关时才会落盘**。要让一条信息在
//   用户交回来的日志里一定出现，就用 Info / Warning / Error。
//
// 宿主会按包限流：超出配额的条数会被折叠成下一条消息里的一个计数，而不是把日志灌满
// ——主日志的写入队列满了之后是**静默丢行**的，真灌满了连宿主自己的日志一起没。
// 所以别在每帧回调里打日志；真要打，也请自己在包内先收敛。
public interface IGameLogHost
{
    // 调试细节；Release 构建默认收不到。
    void Debug(string message);
    // 常规事件。
    void Info(string message);
    // 异常但可继续的情况。
    void Warning(string message);
    // 出错。
    void Error(string message);
}

// 游戏内聊天与提示输出门面（等价于宿主聊天窗 / toast）。
public interface IGameChatHost
{
    // 以 Echo 样式向聊天窗打印普通文本。
    void Print(string message);
    // 以错误样式向聊天窗打印文本。
    void ShowError(string message);
    // 显示一条屏幕 toast 提示。
    void ShowToast(string message);
}

// ACR 包可选实现的生命周期接口。宿主加载包后若入口实现本接口，
// 会在 rotation 创建前调用 Start(host) 注入能力门面，并在会话关闭时调用 Stop()。
public interface ICombatRoutinePackageHost
{
    // 会话开始：注入宿主能力门面。此时应完成指令/IPC 注册并保存句柄。
    void Start(ICombatRoutineHostAbilities host);
    // 会话结束：释放 Start 中获取的句柄。宿主随后会兜底清理并卸载 ALC。
    void Stop();
}
