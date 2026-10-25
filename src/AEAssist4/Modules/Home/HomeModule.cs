using AEAssist4.Config;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.Modules;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;

namespace AEAssist4.Home;

// Home 模块：验证密钥 → 显示状态。
// [Module] 标在 IModule 实现类上 → 源生成器自动注册 AddSingleton<IModule, HomeModule>()。
[Module]
public class HomeModule : IModule
{
    // 当前阶段只做本机占位校验：设置里存的密钥等于这个常量就视为通过。
    // 换成正式鉴权时只改这一处（读写两个调用点都引用它）。
    private const string PlaceholderAuthKey = "123456";

    private readonly Configuration _config;
    private readonly IDalamudPluginInterface _pluginInterface;

    private string _inputKey = string.Empty;
    private string _statusMessage = string.Empty;

    public ModuleInfo Info { get; } = new("home", "module.home", ModuleOrder.Home, "");

    public AuthState State { get; private set; } = AuthState.Unverified;

    public HomeModule(
        Configuration config,
        IDalamudPluginInterface pluginInterface)
    {
        _config = config;
        _pluginInterface = pluginInterface;

        if (!string.IsNullOrEmpty(_config.AuthKey) && _config.AuthKey == PlaceholderAuthKey)
        {
            State = AuthState.Verified;
        }
    }

    public void DrawContent()
    {
        switch (State)
        {
            case AuthState.Unverified:
                DrawUnverified();
                break;
            case AuthState.Verified:
                DrawVerified();
                break;
        }
    }

    public void OnSelected() { }
    public void OnDeselected() { }

    private void DrawUnverified()
    {
        UiText.Wrapped(App.Loc("home.verify_prompt")); // 请输入验证密钥以解锁全部功能：

        UiLayout.Spacer();

        // 回车即提交。以前这里套着一层 `unsafe { }`：InputText 的 `ref string` 重载在别的绑定版本里
        // 需要 unsafe 上下文，而 ImGuiEx 里已经把那层封掉了，调用点不再需要。
        var input = _inputKey;
        if (UiInput.Text("##AuthKeyInput", ref input, 256, ImGuiInputTextFlags.EnterReturnsTrue))
        {
            _inputKey = input;
            Verify();
            return;
        }
        _inputKey = input;

        UiLayout.Spacer();

        if (ScaledButton.Draw(App.Loc("home.verify"), widthLogical: 100)) // 验证
            Verify();

        if (!string.IsNullOrEmpty(_statusMessage))
            UiLayout.SameLine(() => StatusBadge.Error(_statusMessage));
    }

    private void DrawVerified()
    {
        StatusBadge.Success(App.Loc("home.verified")); // ✓ 已通过验证
    }

    private void Verify()
    {
        if (string.IsNullOrWhiteSpace(_inputKey))
        {
            _statusMessage = App.Loc("home.err_empty_key"); // 请输入密钥
            return;
        }

        _statusMessage = string.Empty;

        if (_inputKey == PlaceholderAuthKey)
        {
            _config.AuthKey = _inputKey;
            _config.Save(_pluginInterface);
            State = AuthState.Verified;
            CoreLogger.Info("HomeModule: verification passed");
        }
        else
        {
            _statusMessage = App.Loc("home.err_wrong_key"); // 密钥错误，请重试
        }
    }
}
