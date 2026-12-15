// C# port of rcheevos src/runtime/rc_format.c (MIT licence - see LICENSE-rcheevos.txt).
// snprintf into a caller buffer becomes returning a string; callers truncate where C would.
#nullable disable
#pragma warning disable CS8981 // lower-case type names mirror rcheevos
using System.Globalization;

namespace NesCore.Achievements.Rcheevos;

public static partial class rc
{
    public static byte rc_parse_format(string format_str)
    {
        if (string.IsNullOrEmpty(format_str))
            return RC_FORMAT_VALUE;

        string rest = format_str.Substring(1);
        switch (format_str[0])
        {
            case 'F':
                if (rest == "RAMES")
                    return RC_FORMAT_FRAMES;
                if (rest.Length == 5 && rest.StartsWith("LOAT", StringComparison.Ordinal) && rest[4] >= '1' && rest[4] <= '6')
                    return (byte)(RC_FORMAT_FLOAT1 + (rest[4] - '1'));
                if (rest.Length == 5 && rest.StartsWith("IXED", StringComparison.Ordinal) && rest[4] >= '1' && rest[4] <= '3')
                    return (byte)(RC_FORMAT_FIXED1 + (rest[4] - '1'));
                break;

            case 'T':
                if (rest == "IME") return RC_FORMAT_FRAMES;
                if (rest == "IMESECS") return RC_FORMAT_SECONDS;
                if (rest == "HOUSANDS") return RC_FORMAT_THOUSANDS;
                if (rest == "ENS") return RC_FORMAT_TENS;
                break;

            case 'S':
                if (rest == "ECS") return RC_FORMAT_SECONDS;
                if (rest == "CORE") return RC_FORMAT_SCORE;
                if (rest == "ECS_AS_MINS") return RC_FORMAT_SECONDS_AS_MINUTES;
                break;

            case 'M':
                if (rest == "ILLISECS") return RC_FORMAT_CENTISECS;
                if (rest == "INUTES") return RC_FORMAT_MINUTES;
                break;

            case 'P':
                if (rest == "OINTS") return RC_FORMAT_SCORE;
                break;

            case 'V':
                if (rest == "ALUE") return RC_FORMAT_VALUE;
                break;

            case 'U':
                if (rest == "NSIGNED") return RC_FORMAT_UNSIGNED_VALUE;
                break;

            case 'O':
                if (rest == "THER") return RC_FORMAT_SCORE;
                break;

            case 'H':
                if (rest == "UNDREDS") return RC_FORMAT_HUNDREDS;
                break;
        }

        return RC_FORMAT_VALUE;
    }

    static readonly CultureInfo C = CultureInfo.InvariantCulture;

    static string rc_format_value_minutes(uint minutes)
    {
        uint hours = minutes / 60;
        minutes -= hours * 60;
        return string.Format(C, "{0}h{1:00}", hours, minutes);
    }

    static string rc_format_value_seconds(uint seconds)
    {
        /* apply modulus math to split the seconds into hours/minutes/seconds */
        uint minutes = seconds / 60;
        seconds -= minutes * 60;
        if (minutes < 60)
            return string.Format(C, "{0}:{1:00}", minutes, seconds);

        uint hours = minutes / 60;
        minutes -= hours * 60;
        return string.Format(C, "{0}h{1:00}:{2:00}", hours, minutes, seconds);
    }

    static string rc_format_value_centiseconds(uint centiseconds)
    {
        /* modulus off the centiseconds */
        uint seconds = centiseconds / 100;
        centiseconds -= seconds * 100;

        return rc_format_value_seconds(seconds) + string.Format(C, ".{0:00}", centiseconds);
    }

    static string rc_format_value_fixed(int digits, int value, int factor)
    {
        // "%d.%0Nu": C integer division truncates toward zero; the fraction uses the magnitude.
        int whole = value / factor;
        int frac = value >= 0 ? value % factor : unchecked(-value) % factor;
        return whole.ToString(C) + "." + ((uint)frac).ToString(new string('0', digits), C);
    }

    static string rc_format_value_padded(string suffix, int value)
    {
        if (value == 0)
            return "0";

        return value.ToString(C) + suffix;
    }

    static string rc_format_insert_commas(string buffer)
    {
        if (buffer.Length == 0)
            return buffer;

        int src = 0;
        /* ignore leading negative sign */
        if (buffer[src] == '-')
            src++;

        /* determine how many digits are present in the leading number */
        int ptr = src;
        while (ptr < buffer.Length && isdigit(buffer[ptr]))
            ++ptr;

        /* determine how many commas are needed */
        int to_insert = (ptr - src - 1) / 3;
        if (to_insert <= 0) /* no commas needed */
            return buffer;

        var sb = new System.Text.StringBuilder(buffer.Length + to_insert);
        sb.Append(buffer, 0, src);
        int digits = ptr - src;
        for (int i = 0; i < digits; i++)
        {
            if (i > 0 && (digits - i) % 3 == 0)
                sb.Append(',');
            sb.Append(buffer[src + i]);
        }
        sb.Append(buffer, ptr, buffer.Length - ptr);
        return sb.ToString();
    }

    static string fixed_float(float f, int decimals) => ((double)f).ToString("F" + decimals, C);

    public static string rc_format_typed_value(in rc_typed_value_t value, int format)
    {
        string chars;
        rc_typed_value_t converted_value = value;

        switch (format)
        {
            default:
            case RC_FORMAT_VALUE:
                rc_typed_value_convert(ref converted_value, RC_VALUE_TYPE_SIGNED);
                chars = converted_value.value.i32.ToString(C);
                break;

            case RC_FORMAT_FRAMES:
                /* 60 frames per second = 100 centiseconds / 60 frames; multiply frames by 100 / 60 */
                rc_typed_value_convert(ref converted_value, RC_VALUE_TYPE_UNSIGNED);
                chars = rc_format_value_centiseconds(unchecked(converted_value.value.u32 * 10) / 6);
                break;

            case RC_FORMAT_CENTISECS:
                rc_typed_value_convert(ref converted_value, RC_VALUE_TYPE_UNSIGNED);
                chars = rc_format_value_centiseconds(converted_value.value.u32);
                break;

            case RC_FORMAT_SECONDS:
                rc_typed_value_convert(ref converted_value, RC_VALUE_TYPE_UNSIGNED);
                chars = rc_format_value_seconds(converted_value.value.u32);
                break;

            case RC_FORMAT_SECONDS_AS_MINUTES:
                rc_typed_value_convert(ref converted_value, RC_VALUE_TYPE_UNSIGNED);
                chars = rc_format_value_minutes(converted_value.value.u32 / 60);
                break;

            case RC_FORMAT_MINUTES:
                rc_typed_value_convert(ref converted_value, RC_VALUE_TYPE_UNSIGNED);
                chars = rc_format_value_minutes(converted_value.value.u32);
                break;

            case RC_FORMAT_SCORE:
                rc_typed_value_convert(ref converted_value, RC_VALUE_TYPE_SIGNED);
                return converted_value.value.i32 < 0
                    ? "-" + ((long)-(long)converted_value.value.i32).ToString("00000", C) /* %06d: width includes the sign */
                    : converted_value.value.i32.ToString("000000", C);

            case RC_FORMAT_FLOAT1:
            case RC_FORMAT_FLOAT2:
            case RC_FORMAT_FLOAT3:
            case RC_FORMAT_FLOAT4:
            case RC_FORMAT_FLOAT5:
            case RC_FORMAT_FLOAT6:
                rc_typed_value_convert(ref converted_value, RC_VALUE_TYPE_FLOAT);
                chars = fixed_float(converted_value.value.f32, format - RC_FORMAT_FLOAT1 + 1);
                break;

            case RC_FORMAT_FIXED1:
                rc_typed_value_convert(ref converted_value, RC_VALUE_TYPE_SIGNED);
                chars = rc_format_value_fixed(1, converted_value.value.i32, 10);
                break;

            case RC_FORMAT_FIXED2:
                rc_typed_value_convert(ref converted_value, RC_VALUE_TYPE_SIGNED);
                chars = rc_format_value_fixed(2, converted_value.value.i32, 100);
                break;

            case RC_FORMAT_FIXED3:
                rc_typed_value_convert(ref converted_value, RC_VALUE_TYPE_SIGNED);
                chars = rc_format_value_fixed(3, converted_value.value.i32, 1000);
                break;

            case RC_FORMAT_TENS:
                rc_typed_value_convert(ref converted_value, RC_VALUE_TYPE_SIGNED);
                chars = rc_format_value_padded("0", converted_value.value.i32);
                break;

            case RC_FORMAT_HUNDREDS:
                rc_typed_value_convert(ref converted_value, RC_VALUE_TYPE_SIGNED);
                chars = rc_format_value_padded("00", converted_value.value.i32);
                break;

            case RC_FORMAT_THOUSANDS:
                rc_typed_value_convert(ref converted_value, RC_VALUE_TYPE_SIGNED);
                chars = rc_format_value_padded("000", converted_value.value.i32);
                break;

            case RC_FORMAT_UNSIGNED_VALUE:
                rc_typed_value_convert(ref converted_value, RC_VALUE_TYPE_UNSIGNED);
                chars = converted_value.value.u32.ToString(C);
                break;

            case RC_FORMAT_UNFORMATTED:
                rc_typed_value_convert(ref converted_value, RC_VALUE_TYPE_UNSIGNED);
                return converted_value.value.u32.ToString(C);
        }

        return rc_format_insert_commas(chars);
    }

    public static string rc_format_value(int value, int format)
    {
        rc_typed_value_t typed_value = default;

        typed_value.value.i32 = value;
        typed_value.type = RC_VALUE_TYPE_SIGNED;

        return rc_format_typed_value(typed_value, format);
    }

    /// <summary>snprintf-style wrapper: writes at most buffer_size-1 characters, returns the full length.</summary>
    public static int rc_format_value(char[] buffer, int buffer_size, int value, int format)
        => copy_c_string(rc_format_value(value, format), buffer, buffer_size);

    internal static int copy_c_string(string s, char[] buffer, int buffer_size)
    {
        if (buffer != null && buffer_size > 0)
        {
            int n = Math.Min(s.Length, buffer_size - 1);
            s.CopyTo(0, buffer, 0, n);
            buffer[n] = '\0';
        }
        return s.Length;
    }
}
