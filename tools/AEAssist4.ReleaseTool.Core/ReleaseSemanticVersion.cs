using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AEAssist4.ReleaseTool.Core;

// 发布版本号：严格的 `major.minor.patch`（如 1.0.0、1.0.1），不接受前导零。
public readonly record struct ReleaseSemanticVersion(int Major, int Minor, int Patch)
    : IComparable<ReleaseSemanticVersion>
{
    private static readonly Regex Pattern = new(
        @"^(0|[1-9][0-9]{0,8})\.(0|[1-9][0-9]{0,8})\.(0|[1-9][0-9]{0,8})$",
        RegexOptions.CultureInvariant);

    public static bool TryParse(string? value, out ReleaseSemanticVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var match = Pattern.Match(value.Trim());
        if (!match.Success)
            return false;

        if (!int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            || !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var minor)
            || !int.TryParse(match.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var patch))
        {
            return false;
        }

        version = new ReleaseSemanticVersion(major, minor, patch);
        return true;
    }

    public static ReleaseSemanticVersion Parse(string value)
        => TryParse(value, out var version)
            ? version
            : throw new FormatException($"release version '{value}' must match major.minor.patch (e.g. 1.0.0).");

    public ReleaseSemanticVersion NextPatch()
    {
        if (Patch == int.MaxValue)
            throw new InvalidOperationException("Patch version overflow.");

        return new ReleaseSemanticVersion(Major, Minor, Patch + 1);
    }

    public int CompareTo(ReleaseSemanticVersion other)
    {
        var major = Major.CompareTo(other.Major);
        if (major != 0)
            return major;

        var minor = Minor.CompareTo(other.Minor);
        return minor != 0 ? minor : Patch.CompareTo(other.Patch);
    }

    public static bool operator <(ReleaseSemanticVersion left, ReleaseSemanticVersion right) => left.CompareTo(right) < 0;

    public static bool operator >(ReleaseSemanticVersion left, ReleaseSemanticVersion right) => left.CompareTo(right) > 0;

    public static bool operator <=(ReleaseSemanticVersion left, ReleaseSemanticVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >=(ReleaseSemanticVersion left, ReleaseSemanticVersion right) => left.CompareTo(right) >= 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}";
}
