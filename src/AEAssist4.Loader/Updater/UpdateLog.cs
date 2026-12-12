using System;
using System.IO;
using System.Text;

namespace AEAssist4.Loader.Updater;

// 更新器诊断日志：`{pluginConfigDir}/Updater.log`，超过 2 MB 时裁到最近 1 MB。
// 不写任何凭据；清单地址与路径属于可公开信息。
internal sealed class UpdateLog
{
    private const long MaxLogBytes = 2L * 1024 * 1024;
    private const long KeepLogBytes = 1L * 1024 * 1024;

    private readonly string _path;

    public UpdateLog(string configDirectory)
    {
        _path = Path.Combine(configDirectory, "Updater.log");
    }

    public string LogPath => _path;

    public void Info(string message) => Write("INFO", message);

    public void Warn(string message) => Write("WARN", message);

    public void Error(string message) => Write("ERROR", message);

    private void Write(string level, string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path) ?? ".");
            var line = $"{UpdateClock.LocalDateTime:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}";
            File.AppendAllText(_path, line, Encoding.UTF8);
            TrimIfNeeded();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 日志失败不能影响更新/加载。
        }
    }

    private void TrimIfNeeded()
    {
        var info = new FileInfo(_path);
        if (!info.Exists || info.Length <= MaxLogBytes)
            return;

        var bytes = File.ReadAllBytes(_path);
        var start = Math.Max(0, bytes.Length - (int)KeepLogBytes);
        var trimmed = new byte[bytes.Length - start];
        Array.Copy(bytes, start, trimmed, 0, trimmed.Length);
        File.WriteAllBytes(_path, trimmed);
    }
}
