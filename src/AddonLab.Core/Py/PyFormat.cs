using System.Globalization;
using System.Numerics;
using System.Text;

namespace AddonLab.Core.Py;

/// <summary>
/// Python 3 number formatting, byte for byte (spec pyformat.md §3–§5): <c>repr(float)</c>, <c>round(x, n)</c>,
/// <c>'%.Nf'</c>, <c>'%g'</c>. Rounding works on the <b>exact</b> binary value with ties to even, like CPython's dtoa.
/// </summary>
public static class PyFormat
{
    /// <summary><c>repr(x)</c> / <c>str(x)</c> of a Python float: <c>1.0</c>, <c>-0.0</c>, <c>1e-05</c>, <c>1e+16</c>.</summary>
    public static string Repr(double x)
    {
        if (double.IsNaN(x))
        {
            return "nan";
        }

        if (double.IsInfinity(x))
        {
            return x > 0 ? "inf" : "-inf";
        }

        var sign = double.IsNegative(x) ? "-" : string.Empty;
        if (x == 0)
        {
            return sign + "0.0";
        }

        // Shortest round-trip digits (same choice as CPython's dtoa mode 0), then Python's layout.
        var (digits, decpt) = ShortestDigits(Math.Abs(x));
        string body;
        if (decpt > -4 && decpt <= 16)
        {
            body = FixedLayout(digits, decpt);
            if (!body.Contains('.', StringComparison.Ordinal))
            {
                body += ".0";
            }
        }
        else
        {
            body = ExponentLayout(digits, decpt);
        }

        return sign + body;
    }

    /// <summary>Python <c>round(x, n)</c> for a float: correctly rounded, ties to even, sign of zero kept.</summary>
    public static double Round(double x, int ndigits)
    {
        if (!double.IsFinite(x) || x == 0)
        {
            return x;
        }

        var n = RoundToFraction(Math.Abs(x), ndigits);
        var text = n.ToString(CultureInfo.InvariantCulture) + "E" + (-ndigits).ToString(CultureInfo.InvariantCulture);
        var r = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        return double.IsNegative(x) ? -r : r;
    }

    /// <summary>Python <c>round(x)</c> without digits: nearest integer, ties to even.</summary>
    public static long RoundToLong(double x) => (long)Math.Round(x, MidpointRounding.ToEven);

    /// <summary><c>'%.Nf' % x</c>: exact value rounded to N decimals, ties to even; <c>-0</c> keeps its sign.</summary>
    public static string Fixed(double x, int decimals)
    {
        if (double.IsNaN(x))
        {
            return "nan";
        }

        if (double.IsInfinity(x))
        {
            return x > 0 ? "inf" : "-inf";
        }

        var n = RoundToFraction(Math.Abs(x), decimals);
        var digits = n.ToString(CultureInfo.InvariantCulture);
        string body;
        if (decimals == 0)
        {
            body = digits;
        }
        else
        {
            digits = digits.PadLeft(decimals + 1, '0');
            body = digits[..^decimals] + "." + digits[^decimals..];
        }

        return (double.IsNegative(x) ? "-" : string.Empty) + body;
    }

    /// <summary><c>'%g' % x</c> (precision 6 by default): trailing zeros removed, exponent below 1e-4 or from 1e+P.</summary>
    public static string G(double x, int precision = 6)
    {
        if (double.IsNaN(x))
        {
            return "nan";
        }

        if (double.IsInfinity(x))
        {
            return x > 0 ? "inf" : "-inf";
        }

        var p = precision == 0 ? 1 : precision;
        var sign = double.IsNegative(x) ? "-" : string.Empty;
        if (x == 0)
        {
            return sign + "0";
        }

        var (digits, decpt) = RoundToSignificant(Math.Abs(x), p);
        var exp = decpt - 1;
        string body;
        if (exp >= -4 && exp < p)
        {
            body = FixedLayout(digits.TrimEnd('0'), decpt);
        }
        else
        {
            body = ExponentLayout(digits.TrimEnd('0'), decpt);
        }

        return sign + body;
    }

    /// <summary>Python <c>'%d' % x</c> of a float: truncation toward zero.</summary>
    public static string D(double x) => ((long)Math.Truncate(x)).ToString(CultureInfo.InvariantCulture);

    // ---------------------------------------------------------------- exact decimal arithmetic

    /// <summary>Exact value of a positive finite double as <c>numerator / 10^scale</c>.</summary>
    private static (BigInteger Numerator, int Scale) Exact(double x)
    {
        var bits = BitConverter.DoubleToInt64Bits(x);
        var exponent = (int)((bits >> 52) & 0x7FF);
        var mantissa = bits & 0xFFFFFFFFFFFFFL;
        if (exponent == 0)
        {
            exponent = 1; // subnormal
        }
        else
        {
            mantissa |= 1L << 52;
        }

        var e = exponent - 1075; // value = mantissa * 2^e
        if (e >= 0)
        {
            return (new BigInteger(mantissa) << e, 0);
        }

        // mantissa / 2^k = mantissa * 5^k / 10^k
        return (new BigInteger(mantissa) * BigInteger.Pow(5, -e), -e);
    }

    /// <summary>round_half_even(x * 10^decimals) as an integer.</summary>
    private static BigInteger RoundToFraction(double x, int decimals)
    {
        var (num, scale) = Exact(x);
        return ShiftRoundHalfEven(num, decimals - scale);
    }

    /// <summary><c>num * 10^shift</c> rounded half to even (shift may be negative).</summary>
    private static BigInteger ShiftRoundHalfEven(BigInteger num, int shift)
    {
        if (shift >= 0)
        {
            return num * BigInteger.Pow(10, shift);
        }

        var div = BigInteger.Pow(10, -shift);
        var q = BigInteger.DivRem(num, div, out var r);
        var twice = r * 2;
        if (twice > div || (twice == div && !q.IsEven))
        {
            q += 1;
        }

        return q;
    }

    /// <summary>Digits rounded to <paramref name="p"/> significant digits and the decimal point position.</summary>
    private static (string Digits, int DecPt) RoundToSignificant(double x, int p)
    {
        var (num, scale) = Exact(x);
        var allDigits = num.ToString(CultureInfo.InvariantCulture).Length;
        var decpt = allDigits - scale; // x = 0.d1d2... * 10^decpt
        var rounded = ShiftRoundHalfEven(num, p - allDigits);
        var s = rounded.ToString(CultureInfo.InvariantCulture);
        if (s.Length > p)
        {
            // carry: 9.999995 -> 10.0000
            decpt++;
            s = s[..p];
        }

        return (s, decpt);
    }

    /// <summary>Shortest round-trip digits of a positive double and the decimal point position.</summary>
    private static (string Digits, int DecPt) ShortestDigits(double x)
    {
        var s = x.ToString("R", CultureInfo.InvariantCulture);
        var e = 0;
        var ei = s.IndexOfAny(['E', 'e']);
        if (ei >= 0)
        {
            e = int.Parse(s.AsSpan(ei + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            s = s[..ei];
        }

        var dot = s.IndexOf('.', StringComparison.Ordinal);
        var intPart = dot >= 0 ? s[..dot] : s;
        var frac = dot >= 0 ? s[(dot + 1)..] : string.Empty;
        var digits = (intPart + frac).TrimStart('0');
        var leadingZeros = (intPart + frac).Length - digits.Length;
        var decpt = intPart.Length - leadingZeros + e;
        digits = digits.TrimEnd('0');
        return (digits.Length == 0 ? "0" : digits, decpt);
    }

    private static string FixedLayout(string digits, int decpt)
    {
        if (decpt <= 0)
        {
            return "0." + new string('0', -decpt) + digits;
        }

        if (decpt >= digits.Length)
        {
            return digits + new string('0', decpt - digits.Length);
        }

        return digits[..decpt] + "." + digits[decpt..];
    }

    private static string ExponentLayout(string digits, int decpt)
    {
        var sb = new StringBuilder();
        sb.Append(digits[0]);
        if (digits.Length > 1)
        {
            sb.Append('.').Append(digits.AsSpan(1));
        }

        var exp = decpt - 1;
        sb.Append(exp < 0 ? "e-" : "e+");
        sb.Append(Math.Abs(exp).ToString("00", CultureInfo.InvariantCulture));
        return sb.ToString();
    }
}
