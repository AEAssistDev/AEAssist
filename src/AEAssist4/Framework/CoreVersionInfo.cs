using System.Reflection;

namespace AEAssist4.Framework;

// 只读取本次加载的 Core，不依赖 Loader 的清单版本或下载后改变的文件时间。
internal sealed record CoreVersionInfo(string DisplayText)
{
    public static CoreVersionInfo Create(string? releaseVersion)
    {
        var assembly = typeof(CoreVersionInfo).Assembly;
        var build = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        var date = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "BuildDate")?.Value;
#if DEBUG
        const bool debug = true;
#else
        const bool debug = false;
#endif
        return new(Format(build, releaseVersion, debug, date));
    }

    internal static string Format(string build, string? releaseVersion, bool debug, string? date)
    {
        var version = debug || string.IsNullOrWhiteSpace(releaseVersion) ? build : releaseVersion;
        var label = debug ? $"v{version} Debug" : $"v{version}";
        return string.IsNullOrEmpty(date) ? label : $"{label} · {date}";
    }
}
