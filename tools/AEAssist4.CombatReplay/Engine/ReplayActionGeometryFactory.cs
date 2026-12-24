using AEAssist4.Framework.MemApi;
using AEAssist4.Mechanics;
using AEAssist4.Simulator.Mocks;

namespace AEAssist4.CombatReplay.Engine;

/// <summary>
/// 离线动作几何表填充器：
/// 旧版声明式 <c>mechanics/*.mechanics.json</c> 已由 C# <c>IEncounterScript</c> 取代；
/// 保留目录解析与无操作填充接口，离线回放回退至 Lumina / 录制几何。
/// </summary>
internal static class ReplayActionGeometryFactory
{
    /// <summary>解析默认 <c>data/duties</c> 或运行目录 <c>Duties</c> 路径。</summary>
    public static string? ResolveDutiesDirectory(string? explicitDir = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitDir))
            return Path.GetFullPath(explicitDir);

        string[] startDirs = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (var start in startDirs)
        {
            var cursor = new DirectoryInfo(start);
            for (var depth = 0; depth < 8 && cursor is not null; depth++, cursor = cursor.Parent)
            {
                var dataCandidate = Path.Combine(cursor.FullName, "data", "duties");
                if (File.Exists(Path.Combine(dataCandidate, "manifest.json")))
                    return dataCandidate;

                var runtimeCandidate = Path.Combine(cursor.FullName, "Duties");
                if (File.Exists(Path.Combine(runtimeCandidate, "manifest.json")))
                    return runtimeCandidate;
            }
        }

        return null;
    }

    /// <summary>
    /// 声明式机制 JSON 已移除，此方法返回 0；离线回放使用脚本自身注册或录制/Lumina 动作几何。
    /// </summary>
    public static int PopulateFromCatalog(MockMemApiData data, DutyDataCatalog catalog, uint territoryId = 0u)
    {
        _ = data;
        _ = catalog;
        _ = territoryId;
        return 0;
    }
}
