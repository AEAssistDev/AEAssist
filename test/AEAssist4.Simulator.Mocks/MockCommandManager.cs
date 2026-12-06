using System.Collections.ObjectModel;
using Dalamud.Game.Command;
using Dalamud.Plugin.Services;

namespace AEAssist4.Simulator.DalamudMock;

// ICommandManager 的模拟实现。
public class MockCommandManager : ICommandManager
{
    private readonly Dictionary<string, CommandInfo> _handlers = new();

    public ReadOnlyDictionary<string, IReadOnlyCommandInfo> Commands =>
        new(_handlers.ToDictionary<KeyValuePair<string, CommandInfo>, string, IReadOnlyCommandInfo>(
            kvp => kvp.Key, kvp => kvp.Value));

    public bool AddHandler(string command, CommandInfo info)
    {
        _handlers[command] = info;
        return true;
    }

    public bool RemoveHandler(string command) => _handlers.Remove(command);

    public void DispatchCommand(string command, string argument, IReadOnlyCommandInfo info)
    {
        if (_handlers.TryGetValue(command, out var handler))
            handler.Handler?.Invoke(command, argument);
    }

    public bool ProcessCommand(string content)
    {
        var parts = content.Split(' ', 2);
        var command = parts[0];
        var argument = parts.Length > 1 ? parts[1] : "";
        if (_handlers.TryGetValue(command, out var info))
        {
            DispatchCommand(command, argument, info);
            return true;
        }
        return false;
    }
}
