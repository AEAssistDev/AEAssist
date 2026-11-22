using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace AEAssist4.CombatRoutine.DataPipeline.Top20;

/// <summary>
/// 冻结的划分规则：先算 report，再算行——同一 report 的所有行永远落在同一个 split。
/// 规则只看 report code 的 SHA256，与排名、成绩、AI 结果都无关，所以事后无法按难度挑样本。
/// </summary>
public static class Top20SplitPlanner
{
    /// <summary>桶数。</summary>
    public const int Modulus = 10;

    /// <summary>清单里写出的规则原文（改规则必须改这里，清单原样收录这段文本）。</summary>
    public const string Rule =
        "bucket = big-endian uint32 of SHA256(utf8(reportCode))[0..4] % 10; 0-5 train, 6-7 validation, 8-9 calibration; per report, never per row";

    /// <summary>report code 的桶号。</summary>
    public static int Bucket(string reportCode)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(reportCode));
        var value = BinaryPrimitives.ReadUInt32BigEndian(digest);
        return (int)(value % (uint)Modulus);
    }

    /// <summary>桶号对应的 split 名。</summary>
    public static string SplitFor(int bucket) =>
        bucket switch
        {
            < 6 => Train,
            < 8 => Validation,
            _ => Calibration,
        };

    /// <summary>训练名。</summary>
    public const string Train = "train";

    /// <summary>验证名。</summary>
    public const string Validation = "validation";

    /// <summary>标定名（也是被碰过的数据，不能当最终认证）。</summary>
    public const string Calibration = "calibration";
}
