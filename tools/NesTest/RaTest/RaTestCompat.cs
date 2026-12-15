// C-signature shims so the translated rcheevos tests can call the port the way the C tests call rcheevos
// (caller-supplied char buffers, "const char**" cursors). Test-only.
#nullable disable
#pragma warning disable CS8981
using NesCore.Achievements.Rcheevos;
using static NesCore.Achievements.Rcheevos.rc;

namespace NesTest;

static class RaTestCompat
{
    public static int rc_get_richpresence_display_string(rc_richpresence_t richpresence, char[] buffer, int buffer_size, rc_eval_state_t eval_state)
        => copy(rc.rc_get_richpresence_display_string(richpresence, eval_state), buffer, buffer_size);

    public static int rc_runtime_get_richpresence(rc_runtime_t runtime, char[] buffer, int buffer_size, rc_read_memory_func_t read_memory, object ud, object L)
        => copy(rc.rc_runtime_get_richpresence(runtime, read_memory, ud), buffer, buffer_size);

    public static int rc_runtime_format_achievement_measured(rc_runtime_t runtime, uint id, char[] buffer, int buffer_size)
        => copy(rc.rc_runtime_format_achievement_measured(runtime, id), buffer, buffer_size);

    public static int rc_runtime_format_lboard_value(char[] buffer, int buffer_size, int value, int format)
        => copy(rc.rc_format_value(value, format), buffer, buffer_size);


    public static int rc_runtime_get_achievement_measured(rc_runtime_t runtime, uint id, ref uint value, ref uint target)
    {
        bool ok = rc.rc_runtime_get_achievement_measured(runtime, id, out value, out target);
        return ok ? 1 : 0;
    }

    public static void rc_runtime_init(rc_runtime_t runtime) { }
    public static void rc_runtime_destroy(rc_runtime_t runtime) { }

    // ---- "const char**" cursors: the string is replaced by its unparsed remainder ----
    public static int rc_parse_operand(ref rc_operand_t self, ref string memaddr, rc_parse_state_t parse)
    {
        int pos = 0;
        int ret = rc.rc_parse_operand(ref self, memaddr, ref pos, parse);
        memaddr = memaddr.Substring(Math.Min(pos, memaddr.Length));
        return ret;
    }

    public static rc_condition_t rc_parse_condition(ref string memaddr, rc_parse_state_t parse)
    {
        var self = new rc_condition_t();
        int pos = 0;
        rc_parse_condition_internal(self, memaddr, ref pos, parse);
        memaddr = memaddr.Substring(Math.Min(pos, memaddr.Length));
        return (parse.offset < 0) ? null : self;
    }

    public static rc_condset_t rc_parse_condset(ref string memaddr, rc_parse_state_t parse)
    {
        int pos = 0;
        var ret = rc.rc_parse_condset(memaddr, ref pos, parse);
        memaddr = memaddr.Substring(Math.Min(pos, memaddr.Length));
        return ret;
    }

    public static rc_condset_t rc_parse_condset(string memaddr, rc_parse_state_t parse) => rc_parse_condset(ref memaddr, parse);

    public static char ch0(string s) => s.Length > 0 ? s[0] : '\0';

    // ---- rc_preparse_state_t: a parse state with its own throwaway memrefs ----
    public sealed class rc_preparse_state_t
    {
        public rc_parse_state_t parse = new rc_parse_state_t(new rc_memrefs_t());
    }
    public static void rc_init_preparse_state(rc_preparse_state_t preparse) => preparse.parse = new rc_parse_state_t(new rc_memrefs_t());
    public static void rc_destroy_preparse_state(rc_preparse_state_t preparse) { }

    // ---- misc upstream signatures ----
    public static int rc_richpresence_size_lines(string script, ref int lines_read)
        => rc.rc_richpresence_size_lines(script, out lines_read);
    public static int rc_richpresence_size_lines(string script, object lines_read_null)
        => rc.rc_richpresence_size_lines(script, out _);

    public static void rc_runtime_do_frame(rc_runtime_t runtime, rc_runtime_event_handler_t handler, rc_read_memory_func_t read_memory, object ud, object L)
        => rc.rc_runtime_do_frame(runtime, handler, read_memory, ud);

    public static void rc_runtime_validate_addresses(rc_runtime_t runtime, rc_runtime_event_handler_t handler, Func<uint, int> validate)
        => rc.rc_runtime_validate_addresses(runtime, handler, a => validate(a) != 0);

    public static double floor(double d) => Math.Floor(d);
    public static double fabs(double d) => Math.Abs(d);
    public static double pow(double a, double b) => Math.Pow(a, b);
    public static double log10(double d) => Math.Log10(d);
    public const float FLT_MAX = float.MaxValue;

    /// <summary>Tiny snprintf for the formats the tests use (%s, %d, %u, %x, %04x).</summary>
    public static int snprintf(char[] buffer, int size, string format, params object[] args)
    {
        var sb = new System.Text.StringBuilder();
        int ai = 0;
        for (int i = 0; i < format.Length; i++)
        {
            char c = format[i];
            if (c != '%') { sb.Append(c); continue; }
            int j = i + 1;
            string width = "";
            while (j < format.Length && char.IsDigit(format[j])) width += format[j++];
            char t = format[j];
            object a = args[ai++];
            string v = t switch
            {
                's' => a is char[] ca ? RaTestFramework.cstr(ca) : (string)a,
                'd' => Convert.ToInt64(a).ToString(),
                'u' => Convert.ToUInt32(a).ToString(),
                'x' => Convert.ToUInt32(a).ToString("x"),
                'X' => Convert.ToUInt32(a).ToString("X"),
                _ => throw new NotSupportedException("%" + t),
            };
            if (width.Length > 0)
            {
                int w = int.Parse(width);
                v = width[0] == '0' ? v.PadLeft(w, '0') : v.PadLeft(w);
            }
            sb.Append(v);
            i = j;
        }
        return copy(sb.ToString(), buffer, size);
    }

    static int copy(string s, char[] buffer, int buffer_size)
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
