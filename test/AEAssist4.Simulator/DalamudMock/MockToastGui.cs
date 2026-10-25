using Dalamud.Game.Gui.Toast;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin.Services;

namespace AEAssist4.Simulator.DalamudMock;

// IToastGui 的模拟实现。
public class MockToastGui : IToastGui
{
    public void ShowNormal(string message, ToastOptions? options = null) { }
    public void ShowNormal(SeString message, ToastOptions? options = null) { }
    public void ShowQuest(string message, QuestToastOptions? options = null) { }
    public void ShowQuest(SeString message, QuestToastOptions? options = null) { }
    public void ShowError(string message) { }
    public void ShowError(SeString message) { }

    public event IToastGui.OnNormalToastDelegate? Toast;
    public event IToastGui.OnQuestToastDelegate? QuestToast;
    public event IToastGui.OnErrorToastDelegate? ErrorToast;
}
