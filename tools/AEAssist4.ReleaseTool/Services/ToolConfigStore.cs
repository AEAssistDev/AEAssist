using AEAssist4.ReleaseTool.Core;

namespace AEAssist4.ReleaseTool.Services;

// 配置读写入口：CLI 与界面共用 `config/local/release.json`（含 COS 目标与凭据）。
public static class ToolConfigStore
{
    public static string ResolvePath() => ToolPaths.ResolveConfigPath(null);

    public static ReleaseToolConfig Load(out string path)
    {
        path = ResolvePath();
        try
        {
            return ReleaseToolConfig.Load(path);
        }
        catch (Exception ex)
        {
            FileLog.Write($"Failed to load config '{path}': {ex}");
            return new ReleaseToolConfig();
        }
    }

    public static void Save(ReleaseToolConfig config, string path)
    {
        try
        {
            config.Save(path);
        }
        catch (Exception ex)
        {
            FileLog.Write($"Failed to save config '{path}': {ex}");
        }
    }
}
