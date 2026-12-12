namespace AEAssist4.ReleaseTool.Services;

// 发布工具文件日志：%LOCALAPPDATA%\AEAssist4\release-tool.log，出问题时可随工单附上。
public static class FileLog
{
    private static readonly object Gate = new();

    public static string LogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AEAssist4",
        "release-tool.log");

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // 日志失败不影响发布。
        }
    }
}
