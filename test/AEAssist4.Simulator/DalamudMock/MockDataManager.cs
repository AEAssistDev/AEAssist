using Dalamud.Game;
using Dalamud.Plugin.Services;
using Lumina;
using Lumina.Data;
using Lumina.Data.Files;
using Lumina.Excel;

namespace AEAssist4.Simulator.DalamudMock;

// IDataManager 的模拟实现。
public class MockDataManager : IDataManager
{
    public ExcelModule Excel => null!;
    public GameData GameData => null!;
    public bool HasModifiedGameDataFiles => false;
    public ClientLanguage Language => ClientLanguage.English;

    public bool FileExists(string path) => false;
    public FileResource GetFile(string path) => throw new NotImplementedException();
    public T GetFile<T>(string path) where T : FileResource => throw new NotImplementedException();
    public Task<T> GetFileAsync<T>(string path, CancellationToken cancellationToken) where T : FileResource => throw new NotImplementedException();
    public ExcelSheet<T> GetExcelSheet<T>(ClientLanguage? language = null, string? name = null) where T : struct, IExcelRow<T> => throw new NotImplementedException();
    public SubrowExcelSheet<T> GetSubrowExcelSheet<T>(ClientLanguage? language = null, string? name = null) where T : struct, IExcelSubrow<T> => throw new NotImplementedException();
}
