namespace AEAssist4.BardAI.Trainer;

/// <summary>FFLogs 重放里运气脚本的三种来源：从记录推导、用世界内置节拍、或读显式 JSON 文件。</summary>
internal enum BenchmarkProcScriptMode
{
    Derived,
    Off,
    File,
}
