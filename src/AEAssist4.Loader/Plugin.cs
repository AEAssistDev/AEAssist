using System;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace AEAssist4.Loader;

// IDalamudPlugin 入口：构造注入 Dalamud 服务，转交 CoreBridge 完成纯反射加载。
// 个数与顺序必须与 CoreBridge.EntrySignature 一致。
public sealed class Plugin : IDalamudPlugin
{
    private readonly CoreBridge _coreBridge;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commandManager,
        IFramework framework,
        IClientState clientState,
        IPlayerState playerState,
        IDataManager dataManager,
        ITextureProvider textureProvider,
        IPluginLog log,
        IObjectTable objectTable,
        IPartyList partyList,
        ITargetManager targetManager,
        ICondition condition,
        IJobGauges jobGauges,
        IChatGui chatGui,
        IToastGui toastGui,
        IBuddyList buddyList,
        IKeyState keyState,
        IGameInteropProvider gameInteropProvider,
        IDutyState dutyState,
        IDtrBar dtrBar)
    {
        _coreBridge = new CoreBridge(
            pluginInterface,
            commandManager,
            framework,
            clientState,
            playerState,
            dataManager,
            textureProvider,
            log,
            objectTable,
            partyList,
            targetManager,
            condition,
            jobGauges,
            chatGui,
            toastGui,
            buddyList,
            keyState,
            gameInteropProvider,
            dutyState,
            dtrBar);
        _coreBridge.Load();
    }

    public void Dispose()
    {
        _coreBridge.Unload();
    }
}
