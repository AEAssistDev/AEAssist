using System.Globalization;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 纯整数有理数：分子分母都是 long，加减乘除与取整全部走整数运算（中间量用 Int128 防溢出），
/// 不做浮点累加，所以同一输入在任何机器、任何运行时上都得到同一结果。
/// <para>
/// 所有实例都必须经 <see cref="Create(long, long)"/> 或 <see cref="FromDecimal"/> 构造：分母恒正且已约分；
/// <c>default(Fraction)</c> 的分母是 0，不是合法值。
/// </para>
/// </summary>
internal readonly record struct Fraction
{
    private Fraction(long numerator, long denominator)
    {
        Numerator = numerator;
        Denominator = denominator;
    }

    /// <summary>约分后的分子（符号跟着它走）。</summary>
    public long Numerator { get; }

    /// <summary>约分后的分母（恒为正）。</summary>
    public long Denominator { get; }

    /// <summary>零（0/1）。</summary>
    public static Fraction Zero { get; } = new(0, 1);

    /// <summary>构造并约分；分母为 0 直接抛，避免把 0/0 带进后续比较。</summary>
    public static Fraction Create(long numerator, long denominator)
    {
        if (denominator == 0)
            throw new DivideByZeroException("A fraction denominator must not be zero.");
        return Create((Int128)numerator, denominator);
    }

    /// <summary>把十进制数转成精确分数：按小数位逐位放大到整数，再约分。</summary>
    public static Fraction FromDecimal(decimal value)
    {
        var scaled = value;
        long denominator = 1;
        while (scaled != decimal.Truncate(scaled))
        {
            scaled *= 10m;
            denominator = checked(denominator * 10);
            if (denominator > 1_000_000_000_000_000_000L)
                throw new OverflowException("A decimal value with more than 18 fractional digits is not supported.");
        }

        if (scaled < long.MinValue || scaled > long.MaxValue)
            throw new OverflowException("A decimal value outside the Int64 range is not supported.");
        return Create((long)scaled, denominator);
    }

    /// <summary>向下取整（不是向零截断）：-1/2 的 Floor 是 -1。</summary>
    public long Floor()
    {
        var quotient = Numerator / Denominator;
        if (Numerator < 0 && Numerator % Denominator != 0)
            quotient--;
        return quotient;
    }

    /// <summary>是否为零。</summary>
    public bool IsZero => Numerator == 0;

    /// <summary>与另一个分数比较：小于返回负、相等返回 0、大于返回正。</summary>
    public int CompareTo(Fraction other)
    {
        var left = (Int128)Numerator * other.Denominator;
        var right = (Int128)other.Numerator * Denominator;
        return left.CompareTo(right);
    }

    /// <summary>按固定小数位输出，四舍五入远离零；位数固定，所以同一分数每次得到同一个字符串。</summary>
    public decimal ToDecimal(int fractionalDigits)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(fractionalDigits);

        Int128 scale = 1;
        for (var index = 0; index < fractionalDigits; index++)
            scale *= 10;

        var scaled = (Int128)Numerator * scale;
        var quotient = scaled / Denominator;
        var remainder = scaled % Denominator;
        if (remainder != 0)
        {
            var twice = remainder < 0 ? -remainder * 2 : remainder * 2;
            if (twice >= Denominator)
                quotient += scaled < 0 ? -1 : 1;
        }

        return (decimal)quotient / (decimal)scale;
    }

    /// <summary>固定小数位的文本（不随当前区域设置变）。</summary>
    public string ToInvariant(int fractionalDigits) =>
        ToDecimal(fractionalDigits).ToString(
            "F" + fractionalDigits.ToString(CultureInfo.InvariantCulture),
            CultureInfo.InvariantCulture);

    public static Fraction operator +(Fraction left, Fraction right) =>
        Create(
            (Int128)left.Numerator * right.Denominator + (Int128)right.Numerator * left.Denominator,
            (Int128)left.Denominator * right.Denominator);

    public static Fraction operator -(Fraction left, Fraction right) =>
        Create(
            (Int128)left.Numerator * right.Denominator - (Int128)right.Numerator * left.Denominator,
            (Int128)left.Denominator * right.Denominator);

    public static Fraction operator *(Fraction left, Fraction right) =>
        Create(
            (Int128)left.Numerator * right.Numerator,
            (Int128)left.Denominator * right.Denominator);

    public static Fraction operator *(Fraction value, long factor) =>
        Create((Int128)value.Numerator * factor, value.Denominator);

    public static Fraction operator /(Fraction left, Fraction right)
    {
        if (right.Numerator == 0)
            throw new DivideByZeroException("Cannot divide a fraction by zero.");
        return Create(
            (Int128)left.Numerator * right.Denominator,
            (Int128)left.Denominator * right.Numerator);
    }

    private static Fraction Create(Int128 numerator, Int128 denominator)
    {
        if (denominator == 0)
            throw new DivideByZeroException("A fraction denominator must not be zero.");
        if (denominator < 0)
        {
            numerator = -numerator;
            denominator = -denominator;
        }

        var divisor = Gcd(numerator, denominator);
        numerator /= divisor;
        denominator /= divisor;

        if (numerator < long.MinValue || numerator > long.MaxValue)
            throw new OverflowException("The reduced fraction numerator does not fit in Int64.");
        if (denominator > long.MaxValue)
            throw new OverflowException("The reduced fraction denominator does not fit in Int64.");
        return new Fraction((long)numerator, (long)denominator);
    }

    private static Int128 Gcd(Int128 left, Int128 right)
    {
        if (left < 0)
            left = -left;
        if (right < 0)
            right = -right;

        while (right != 0)
        {
            var remainder = left % right;
            left = right;
            right = remainder;
        }

        return left;
    }
}
