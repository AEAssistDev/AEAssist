using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 候选空间 schema 的规范哈希：动作表的下标、key、规范 id、种类、目标兼容性与标签。
/// <para>
/// 它回答的是"这份数据集是在哪一个候选空间上采的"。动作枚举追加、lane 标签改动或 catalog
/// 换表之后哈希都会变；价值模型若按旧下标解释新特征，症状是静默的排序退化，不是异常。
/// </para>
/// </summary>
public static class CandidateSchemaHash
{
    /// <summary>对当前 `BardActions` 的候选空间算哈希（小写十六进制，64 字符）。</summary>
    public static string Compute()
    {
        var builder = new StringBuilder(64 * BardActions.Defs.Length);
        builder.Append("actions=").Append(BardActions.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
        for (var index = 0; index < BardActions.Defs.Length; index++)
        {
            ref readonly var def = ref BardActions.Of((BardAction)index);
            builder.Append(index.ToString(CultureInfo.InvariantCulture)).Append('\t')
                .Append(def.Key.Value).Append('\t')
                .Append(def.CanonicalId.ToString(CultureInfo.InvariantCulture)).Append('\t')
                .Append(((byte)def.Kind).ToString(CultureInfo.InvariantCulture)).Append('\t')
                .Append(((byte)def.Target).ToString(CultureInfo.InvariantCulture)).Append('\t')
                .Append(((ushort)def.Tags).ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }
}
