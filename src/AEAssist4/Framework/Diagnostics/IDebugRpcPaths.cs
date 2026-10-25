namespace AEAssist4.Framework.Diagnostics;

// 调试服务器需要的目录。
//
// 抽这一层只有一个理由：**DI 解析不了 `string`**。而把 `IDalamudPluginInterface` 塞进服务器
// 再自己拼一遍路径，会让"日志目录在哪"变成两处各算一遍——那份路径已经由 `App.Initialize` 算好了
// （`App.LogDirectory`）。顺带的好处是测试能把发现文件的落点指到一个临时目录或一个写不进去的目录。
internal interface IDebugRpcPaths
{
    // 日志目录（发现文件 `debug-rpc.json` 的落点）。
    string LogDirectory { get; }
}
