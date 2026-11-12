namespace AEAssist4.BardAI.Trainer;

/// <summary>FFLogs 重放里运气脚本的来源：从记录推导、用世界内置节拍、读单份 JSON 文件、或按 parse 读脚本目录。</summary>
internal enum BenchmarkProcScriptMode
{
    Derived,
    Off,
    File,
    Directory,
}
