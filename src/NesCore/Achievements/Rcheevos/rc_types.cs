// C# port of rcheevos (https://github.com/RetroAchievements/rcheevos), MIT licence - see LICENSE-rcheevos.txt.
// Types and constants from rc_error.h, rc_memref.h, rc_operand.h, rc_operator.h, rc_typed_value.h, rc_condition.h,
// rc_condset.h, rc_eval_state.h, rc_parse_state.h, rc_trigger.h, rc_value.h, rc_lboard.h, rc_richpresence.h, rc_format.h.
//
// Porting notes (applies to every file in this folder):
//  * Names mirror the C sources (snake_case on purpose) so the port can be compared with upstream line by line.
//  * The arena allocator (rc_alloc.c, preparse/size passes) is replaced by ordinary objects: a parse always behaves as
//    the second ("buffer != NULL") pass. Pointer chains (next/conditions) are object references.
//  * memaddr strings are parsed with (string, ref int position); reading past the end yields '\0' like the C terminator.
//  * rc_typed_value_t is a struct with an explicit-layout union; rc_operand_t is a struct (copied like memcpy in C).
#nullable disable
#pragma warning disable CS8981 // lower-case type names mirror rcheevos
using System.Runtime.InteropServices;

namespace NesCore.Achievements.Rcheevos;

public static partial class rc
{
    // ===== rc_error.h =====
    public const int RC_OK = 0;
    public const int RC_INVALID_FUNC_OPERAND = -1;
    public const int RC_INVALID_MEMORY_OPERAND = -2;
    public const int RC_INVALID_CONST_OPERAND = -3;
    public const int RC_INVALID_FP_OPERAND = -4;
    public const int RC_INVALID_CONDITION_TYPE = -5;
    public const int RC_INVALID_OPERATOR = -6;
    public const int RC_INVALID_REQUIRED_HITS = -7;
    public const int RC_DUPLICATED_START = -8;
    public const int RC_DUPLICATED_CANCEL = -9;
    public const int RC_DUPLICATED_SUBMIT = -10;
    public const int RC_DUPLICATED_VALUE = -11;
    public const int RC_DUPLICATED_PROGRESS = -12;
    public const int RC_MISSING_START = -13;
    public const int RC_MISSING_CANCEL = -14;
    public const int RC_MISSING_SUBMIT = -15;
    public const int RC_MISSING_VALUE = -16;
    public const int RC_INVALID_LBOARD_FIELD = -17;
    public const int RC_MISSING_DISPLAY_STRING = -18;
    public const int RC_OUT_OF_MEMORY = -19;
    public const int RC_INVALID_VALUE_FLAG = -20;
    public const int RC_MISSING_VALUE_MEASURED = -21;
    public const int RC_MULTIPLE_MEASURED = -22;
    public const int RC_INVALID_MEASURED_TARGET = -23;
    public const int RC_INVALID_COMPARISON = -24;
    public const int RC_INVALID_STATE = -25;
    public const int RC_INVALID_JSON = -26;
    public const int RC_API_FAILURE = -27;
    public const int RC_LOGIN_REQUIRED = -28;
    public const int RC_NO_GAME_LOADED = -29;
    public const int RC_HARDCORE_DISABLED = -30;
    public const int RC_ABORTED = -31;
    public const int RC_NO_RESPONSE = -32;
    public const int RC_ACCESS_DENIED = -33;
    public const int RC_INVALID_CREDENTIALS = -34;
    public const int RC_EXPIRED_TOKEN = -35;
    public const int RC_INSUFFICIENT_BUFFER = -36;
    public const int RC_INVALID_VARIABLE_NAME = -37;
    public const int RC_UNKNOWN_VARIABLE_NAME = -38;
    public const int RC_NOT_FOUND = -39;
    public const int RC_INVALID_VALUE = -40;

    public static string rc_error_str(int ret) => ret switch
    {
        RC_OK => "OK",
        RC_INVALID_FUNC_OPERAND => "Invalid function operand",
        RC_INVALID_MEMORY_OPERAND => "Invalid memory operand",
        RC_INVALID_CONST_OPERAND => "Invalid constant operand",
        RC_INVALID_FP_OPERAND => "Invalid floating-point operand",
        RC_INVALID_CONDITION_TYPE => "Invalid condition type",
        RC_INVALID_OPERATOR => "Invalid operator",
        RC_INVALID_REQUIRED_HITS => "Invalid required hits",
        RC_DUPLICATED_START => "Duplicated start condition",
        RC_DUPLICATED_CANCEL => "Duplicated cancel condition",
        RC_DUPLICATED_SUBMIT => "Duplicated submit condition",
        RC_DUPLICATED_VALUE => "Duplicated value expression",
        RC_DUPLICATED_PROGRESS => "Duplicated progress expression",
        RC_MISSING_START => "Missing start condition",
        RC_MISSING_CANCEL => "Missing cancel condition",
        RC_MISSING_SUBMIT => "Missing submit condition",
        RC_MISSING_VALUE => "Missing value expression",
        RC_INVALID_LBOARD_FIELD => "Invalid field in leaderboard",
        RC_MISSING_DISPLAY_STRING => "Missing display string",
        RC_OUT_OF_MEMORY => "Out of memory",
        RC_INVALID_VALUE_FLAG => "Invalid flag in value expression",
        RC_MISSING_VALUE_MEASURED => "Missing measured flag in value expression",
        RC_MULTIPLE_MEASURED => "Multiple measured targets",
        RC_INVALID_MEASURED_TARGET => "Invalid measured target",
        RC_INVALID_COMPARISON => "Invalid comparison",
        RC_INVALID_STATE => "Invalid state",
        RC_INVALID_JSON => "Invalid JSON",
        RC_API_FAILURE => "API call failed",
        RC_LOGIN_REQUIRED => "Login required",
        RC_NO_GAME_LOADED => "No game loaded",
        RC_HARDCORE_DISABLED => "Hardcore disabled",
        RC_ABORTED => "Aborted",
        RC_NO_RESPONSE => "No response",
        RC_ACCESS_DENIED => "Access denied",
        RC_INVALID_CREDENTIALS => "Invalid credentials",
        RC_EXPIRED_TOKEN => "Expired token",
        RC_INSUFFICIENT_BUFFER => "Buffer not large enough",
        RC_INVALID_VARIABLE_NAME => "Invalid variable name",
        RC_UNKNOWN_VARIABLE_NAME => "Unknown variable name",
        RC_NOT_FOUND => "Not found",
        RC_INVALID_VALUE => "Invalid value expression",
        _ => "Unknown error",
    };

    // ===== rc_memref.h =====
    public const byte RC_MEMSIZE_8_BITS = 0;
    public const byte RC_MEMSIZE_16_BITS = 1;
    public const byte RC_MEMSIZE_24_BITS = 2;
    public const byte RC_MEMSIZE_32_BITS = 3;
    public const byte RC_MEMSIZE_LOW = 4;
    public const byte RC_MEMSIZE_HIGH = 5;
    public const byte RC_MEMSIZE_BIT_0 = 6;
    public const byte RC_MEMSIZE_BIT_1 = 7;
    public const byte RC_MEMSIZE_BIT_2 = 8;
    public const byte RC_MEMSIZE_BIT_3 = 9;
    public const byte RC_MEMSIZE_BIT_4 = 10;
    public const byte RC_MEMSIZE_BIT_5 = 11;
    public const byte RC_MEMSIZE_BIT_6 = 12;
    public const byte RC_MEMSIZE_BIT_7 = 13;
    public const byte RC_MEMSIZE_BITCOUNT = 14;
    public const byte RC_MEMSIZE_16_BITS_BE = 15;
    public const byte RC_MEMSIZE_24_BITS_BE = 16;
    public const byte RC_MEMSIZE_32_BITS_BE = 17;
    public const byte RC_MEMSIZE_FLOAT = 18;
    public const byte RC_MEMSIZE_MBF32 = 19;
    public const byte RC_MEMSIZE_MBF32_LE = 20;
    public const byte RC_MEMSIZE_FLOAT_BE = 21;
    public const byte RC_MEMSIZE_DOUBLE32 = 22;
    public const byte RC_MEMSIZE_DOUBLE32_BE = 23;
    public const byte RC_MEMSIZE_VARIABLE = 24;

    public const byte RC_MEMREF_TYPE_MEMREF = 0;
    public const byte RC_MEMREF_TYPE_MODIFIED_MEMREF = 1;
    public const byte RC_MEMREF_TYPE_VALUE = 2;

    // ===== rc_operand.h =====
    public const byte RC_OPERAND_NONE = 0;
    public const byte RC_OPERAND_ADDRESS = 1;
    public const byte RC_OPERAND_DELTA = 2;
    public const byte RC_OPERAND_CONST = 3;
    public const byte RC_OPERAND_FP = 4;
    public const byte RC_OPERAND_FUNC = 5;
    public const byte RC_OPERAND_PRIOR = 6;
    public const byte RC_OPERAND_BCD = 7;
    public const byte RC_OPERAND_INVERTED = 8;
    public const byte RC_OPERAND_RECALL = 9;

    // ===== rc_operator.h =====
    public const byte RC_OPERATOR_EQ = 0;
    public const byte RC_OPERATOR_LT = 1;
    public const byte RC_OPERATOR_LE = 2;
    public const byte RC_OPERATOR_GT = 3;
    public const byte RC_OPERATOR_GE = 4;
    public const byte RC_OPERATOR_NE = 5;
    public const byte RC_OPERATOR_NONE = 6;
    public const byte RC_OPERATOR_MULT = 7;
    public const byte RC_OPERATOR_DIV = 8;
    public const byte RC_OPERATOR_AND = 9;
    public const byte RC_OPERATOR_XOR = 10;
    public const byte RC_OPERATOR_MOD = 11;
    public const byte RC_OPERATOR_ADD = 12;
    public const byte RC_OPERATOR_SUB = 13;
    public const byte RC_OPERATOR_SUB_PARENT = 14; /* internal use */
    public const byte RC_OPERATOR_ADD_ACCUMULATOR = 15; /* internal use */
    public const byte RC_OPERATOR_SUB_ACCUMULATOR = 16; /* internal use */
    public const byte RC_OPERATOR_INDIRECT_READ = 17; /* internal use */

    // ===== rc_typed_value.h =====
    public const byte RC_VALUE_TYPE_NONE = 0;
    public const byte RC_VALUE_TYPE_UNSIGNED = 1;
    public const byte RC_VALUE_TYPE_SIGNED = 2;
    public const byte RC_VALUE_TYPE_FLOAT = 3;

    // ===== rc_condition.h =====
    public const byte RC_CONDITION_STANDARD = 0;
    public const byte RC_CONDITION_PAUSE_IF = 1;
    public const byte RC_CONDITION_RESET_IF = 2;
    public const byte RC_CONDITION_MEASURED_IF = 3;
    public const byte RC_CONDITION_TRIGGER = 4;
    public const byte RC_CONDITION_MEASURED = 5;
    public const byte RC_CONDITION_ADD_SOURCE = 6;
    public const byte RC_CONDITION_SUB_SOURCE = 7;
    public const byte RC_CONDITION_ADD_ADDRESS = 8;
    public const byte RC_CONDITION_REMEMBER = 9;
    public const byte RC_CONDITION_ADD_HITS = 10;
    public const byte RC_CONDITION_SUB_HITS = 11;
    public const byte RC_CONDITION_RESET_NEXT_IF = 12;
    public const byte RC_CONDITION_AND_NEXT = 13;
    public const byte RC_CONDITION_OR_NEXT = 14;

    // ===== rc_trigger.h =====
    public const byte RC_TRIGGER_STATE_INACTIVE = 0;   /* achievement is not being processed */
    public const byte RC_TRIGGER_STATE_WAITING = 1;    /* achievement cannot trigger until it has been false for at least one frame */
    public const byte RC_TRIGGER_STATE_ACTIVE = 2;     /* achievement is active and may trigger */
    public const byte RC_TRIGGER_STATE_PAUSED = 3;     /* achievement is currently paused and will not trigger */
    public const byte RC_TRIGGER_STATE_RESET = 4;      /* achievement hit counts were reset */
    public const byte RC_TRIGGER_STATE_TRIGGERED = 5;  /* achievement has triggered */
    public const byte RC_TRIGGER_STATE_PRIMED = 6;     /* all non-Trigger conditions are true */
    public const byte RC_TRIGGER_STATE_DISABLED = 7;   /* achievement cannot be processed at this time */
    public const uint RC_MEASURED_UNKNOWN = 0xFFFFFFFF;

    // ===== rc_lboard.h =====
    public const byte RC_LBOARD_STATE_INACTIVE = 0;  /* leaderboard is not being processed */
    public const byte RC_LBOARD_STATE_WAITING = 1;   /* leaderboard cannot activate until the start condition has been false for at least one frame */
    public const byte RC_LBOARD_STATE_ACTIVE = 2;    /* leaderboard is active and may start */
    public const byte RC_LBOARD_STATE_STARTED = 3;   /* leaderboard attempt in progress */
    public const byte RC_LBOARD_STATE_CANCELED = 4;  /* leaderboard attempt canceled */
    public const byte RC_LBOARD_STATE_TRIGGERED = 5; /* leaderboard attempt complete, value should be submitted */
    public const byte RC_LBOARD_STATE_DISABLED = 6;  /* leaderboard cannot be processed at this time */

    // ===== rc_format.h =====
    public const byte RC_FORMAT_FRAMES = 0;
    public const byte RC_FORMAT_SECONDS = 1;
    public const byte RC_FORMAT_CENTISECS = 2;
    public const byte RC_FORMAT_SCORE = 3;
    public const byte RC_FORMAT_VALUE = 4;
    public const byte RC_FORMAT_MINUTES = 5;
    public const byte RC_FORMAT_SECONDS_AS_MINUTES = 6;
    public const byte RC_FORMAT_FLOAT1 = 7;
    public const byte RC_FORMAT_FLOAT2 = 8;
    public const byte RC_FORMAT_FLOAT3 = 9;
    public const byte RC_FORMAT_FLOAT4 = 10;
    public const byte RC_FORMAT_FLOAT5 = 11;
    public const byte RC_FORMAT_FLOAT6 = 12;
    public const byte RC_FORMAT_FIXED1 = 13;
    public const byte RC_FORMAT_FIXED2 = 14;
    public const byte RC_FORMAT_FIXED3 = 15;
    public const byte RC_FORMAT_TENS = 16;
    public const byte RC_FORMAT_HUNDREDS = 17;
    public const byte RC_FORMAT_THOUSANDS = 18;
    public const byte RC_FORMAT_UNSIGNED_VALUE = 19;
    public const byte RC_FORMAT_UNFORMATTED = 20;

    // ===== rc_runtime.h =====
    public const byte RC_RUNTIME_EVENT_ACHIEVEMENT_ACTIVATED = 0; /* from WAITING, PAUSED, or PRIMED to ACTIVE */
    public const byte RC_RUNTIME_EVENT_ACHIEVEMENT_PAUSED = 1;
    public const byte RC_RUNTIME_EVENT_ACHIEVEMENT_RESET = 2;
    public const byte RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED = 3;
    public const byte RC_RUNTIME_EVENT_ACHIEVEMENT_PRIMED = 4;
    public const byte RC_RUNTIME_EVENT_LBOARD_STARTED = 5;
    public const byte RC_RUNTIME_EVENT_LBOARD_CANCELED = 6;
    public const byte RC_RUNTIME_EVENT_LBOARD_UPDATED = 7;
    public const byte RC_RUNTIME_EVENT_LBOARD_TRIGGERED = 8;
    public const byte RC_RUNTIME_EVENT_ACHIEVEMENT_DISABLED = 9;
    public const byte RC_RUNTIME_EVENT_LBOARD_DISABLED = 10;
    public const byte RC_RUNTIME_EVENT_ACHIEVEMENT_UNPRIMED = 11;
    public const byte RC_RUNTIME_EVENT_ACHIEVEMENT_PROGRESS_UPDATED = 12;

    // ===== C string helpers (memaddr parsing) =====

    /// <summary>Character at <paramref name="i"/>, or '\0' past the end (the C terminator).</summary>
    internal static char ch(string s, int i) => (uint)i < (uint)s.Length ? s[i] : '\0';
    internal static bool isalpha(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
    internal static bool isdigit(char c) => c >= '0' && c <= '9';
    internal static bool isalnum(char c) => isalpha(c) || isdigit(c);
    internal static bool isspace(char c) => c == ' ' || (c >= '\t' && c <= '\r');

    /// <summary>C strtoul with a 64-bit unsigned long (as on the Linux/macOS builds upstream's tests run on): skips leading
    /// white space, accepts a sign (negation wraps), "0x" prefix for base 16, saturates on overflow. <paramref name="end"/>
    /// is the index after the number, or <paramref name="start"/> if no digits were found.</summary>
    internal static ulong strtoul(string s, int start, out int end, int nbase)
    {
        int p = start;
        while (isspace(ch(s, p))) p++;
        bool neg = false;
        if (ch(s, p) == '+' || ch(s, p) == '-') { neg = ch(s, p) == '-'; p++; }
        if (nbase == 16 && ch(s, p) == '0' && (ch(s, p + 1) == 'x' || ch(s, p + 1) == 'X') && hexval(ch(s, p + 2)) >= 0) p += 2;
        int digits = p;
        ulong value = 0;
        bool overflow = false;
        while (true)
        {
            int d = hexval(ch(s, p));
            if (d < 0 || d >= nbase) break;
            if (!overflow)
            {
                if (value > (ulong.MaxValue - (ulong)d) / (ulong)nbase) overflow = true;
                else value = value * (ulong)nbase + (ulong)d;
            }
            p++;
        }
        if (p == digits) { end = start; return 0; }
        end = p;
        if (overflow) return ulong.MaxValue;
        return neg ? unchecked(0UL - value) : value;
    }

    static int hexval(char c) => c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;

    /// <summary>strncmp(a, s+pos, len) == 0 &amp;&amp; a[len] == '\0'.</summary>
    internal static bool name_equals(string a, string s, int pos, int len) =>
        a.Length == len && string.CompareOrdinal(a, 0, s, pos, len) == 0;
}

// ===== rc_typed_value.h =====
[StructLayout(LayoutKind.Explicit)]
public struct rc_typed_value_union_t
{
    [FieldOffset(0)] public uint u32;
    [FieldOffset(0)] public int i32;
    [FieldOffset(0)] public float f32;
}

public struct rc_typed_value_t
{
    public rc_typed_value_union_t value;
    public byte type;
}

// ===== rc_memref.h =====
public struct rc_memref_value_t
{
    /* The current value of this memory reference. */
    public uint value;
    /* The last differing value of this memory reference. */
    public uint prior;
    /* The size of the value. (RC_MEMSIZE_*) */
    public byte size;
    /* True if the value changed this frame. */
    public byte changed;
    /* The value type of the value. (RC_VALUE_TYPE_*) */
    public byte type;
    /* The type of memref (RC_MEMREF_TYPE_*) */
    public byte memref_type;
}

public class rc_memref_t
{
    /* The current value at the specified memory address. */
    public rc_memref_value_t value;
    /* The memory address of this variable. */
    public uint address;
}

// ===== rc_operand.h =====
/// <summary>The C union <c>value</c> of rc_operand_t (separate fields here: a reference cannot overlay a number).</summary>
public struct rc_operand_value_t
{
    /* A value read from memory. */
    public rc_memref_t memref;
    /* An integer value. */
    public uint num;
    /* A floating point value. */
    public double dbl;
}

public struct rc_operand_t
{
    public rc_operand_value_t value;
    /* specifies which member of the value union is being used (RC_OPERAND_*) */
    public byte type;
    /* the RC_MEMSIZE of the operand specified in the condition definition - memref.size may differ */
    public byte size;
    /* specifies how to read the memref for some types (RC_OPERAND_*) */
    public byte memref_access_type;
    /* if set, this operand is combining the current condition with the previous one */
    public byte is_combining;
}

// ===== rc_modified_memref.h =====
public sealed class rc_modified_memref_t : rc_memref_t
{
    /* The parent memref this memref is derived from (type will always be a memref type) */
    public rc_operand_t parent;
    /* The modifier to apply to the parent. */
    public rc_operand_t modifier;
    /* How to apply the modifier to the parent. (RC_OPERATOR_*) */
    public byte modifier_type;
    /* The number of parents this memref has. */
    public ushort depth;
}

/// <summary>rc_memrefs_t: direct memrefs (indexed by address+size for the lookup) and derived memrefs, both in creation
/// order (a derived memref is always created after its parents, so updating in order is correct).</summary>
public sealed class rc_memrefs_t
{
    public readonly List<rc_memref_t> memrefs = new();
    public readonly List<rc_modified_memref_t> modified_memrefs = new();
    internal readonly Dictionary<(uint address, byte size), rc_memref_t> index = new();
}

// ===== rc_condition.h =====
public sealed class rc_condition_t
{
    /* The first operand. */
    public rc_operand_t operand1;
    /* The second operand. */
    public rc_operand_t operand2;
    /* Number of hits needed for this condition to be true. */
    public uint required_hits;
    /* Number of hits so far. */
    public uint current_hits;
    /* The next condition in the chain. */
    public rc_condition_t next;
    /* The type of the condition. (RC_CONDITION_*) */
    public byte type;
    /* The comparison operator to use. (RC_OPERATOR_*) */
    public byte oper;
    /* Will be non-zero if the condition evaluated true on the last check. (see rc_condition.h) */
    public byte is_true;
    /* Unique identifier of optimized comparator to use. (unused by the port: every comparison takes the generic path) */
    public byte optimized_comparator;

    public rc_condition_t Clone() => (rc_condition_t)MemberwiseClone();
}

// ===== rc_condset.h =====
public sealed class rc_condset_t
{
    /* The next condition set in the chain. */
    public rc_condset_t next;
    /* The first condition in this condition set. Then follow ->next chain. */
    public rc_condition_t conditions;
    /* The trailing conditions block, grouped pause / reset / hittarget / measured / other / indirect (rc_condset_get_conditions). */
    public rc_condition_t[] condition_block = Array.Empty<rc_condition_t>();
    /* The number of pause conditions in this condition set. */
    public ushort num_pause_conditions;
    /* The number of reset conditions in this condition set. */
    public ushort num_reset_conditions;
    /* The number of hittarget conditions in this condition set. */
    public ushort num_hittarget_conditions;
    /* The number of non-hittarget measured conditions in this condition set. */
    public ushort num_measured_conditions;
    /* The number of other conditions in this condition set. */
    public ushort num_other_conditions;
    /* The number of indirect conditions in this condition set. */
    public ushort num_indirect_conditions;
    /* True if any condition in the set is a pause condition. */
    public byte has_pause; /* DEPRECATED - just check num_pause_conditions != 0 */
    /* True if the set is currently paused. */
    public byte is_paused;
}

// ===== rc_eval_state.h =====
/// <summary>Callback used to read <paramref name="num_bytes"/> bytes from memory starting at <paramref name="address"/> into <paramref name="buffer"/>.</summary>
public delegate uint rc_read_memory_func_t(uint address, Span<byte> buffer, uint num_bytes, object ud);

public sealed class rc_eval_state_t
{
    /* callback function to actually do the read. */
    public rc_read_memory_func_t read_memory;
    /* custom data to pass to the callback function. */
    public object read_memory_userdata;

    /* A captured Measured value. */
    public rc_typed_value_t measured_value;
    /* AddHits/SubHits accumulator. */
    public int add_hits;
    /* True if all conditions are true. */
    public byte is_true;
    /* True if all non-Trigger conditions are true. */
    public byte is_primed;
    /* True if one or more PauseIf conditions is true. */
    public byte is_paused;
    /* False if the measured value should be ignored. */
    public byte can_measure;
    /* True if the measured_value came from a condition's hit count. */
    public byte measured_from_hits;
    /* True if the previous condition was AndNext true. */
    public byte and_next;
    /* True if the previous condition was OrNext true. */
    public byte or_next;
    /* True if the previous condition was ResetNextIf true. */
    public byte reset_next;
    /* True to abort the processing loop. */
    public byte stop_processing;

    /* True if one of more hit counts is non-zero. */
    public byte has_hits;
    /* True if one or more ResetIf conditions is true. */
    public byte was_reset;
    /* True if one or more ResetNextIf conditions is true. */
    public byte was_cond_reset;

    /* Allows logic processing to stop as soon as a false condition is encountered. */
    public byte can_short_curcuit;
}

// ===== rc_parse_state.h =====
public sealed class rc_parse_state_t
{
    /* The amount of memory needed so far. Negative values are error codes. (port: 0, or an error code) */
    public int offset;
    /* The collection of memrefs allocated by the parser. */
    public rc_memrefs_t memrefs;
    /* Owner of the helper-variable list (rich presence); null when variables are not available. */
    public rc_richpresence_t variables;
    /* The current AddSource accumulator value. */
    public rc_operand_t addsource_parent;
    /* The current AddAddress value. */
    public rc_operand_t indirect_parent;
    /* The current Remember value. */
    public rc_operand_t remember;
    /* The number of lines processed. Only applies to rich presence. */
    public int lines_read;
    /* The measured target. */
    public uint measured_target;
    /* The combining operator for the AddSource accumulator value (RC_OPERATOR_*) */
    public byte addsource_oper;
    /* Non-zero if a value is being parsed. */
    public byte is_value;
    /* Non-zero if any parsed condition has a non-zero required hit target. */
    public byte has_required_hits;
    /* Non-zero if the measured target should be reported as a percentage. */
    public byte measured_as_percent;
    /* Non-zero to not fail if validation errors are encountered (like multiple measured targets). */
    public byte ignore_non_parse_errors;

    public rc_parse_state_t(rc_memrefs_t memrefs) { this.memrefs = memrefs; }
}

// ===== rc_trigger.h =====
public sealed class rc_trigger_t
{
    /* The main condition set. */
    public rc_condset_t requirement;
    /* The list of sub condition sets in this test. */
    public rc_condset_t alternative;
    /* The current state of the MEASURED condition. */
    public uint measured_value;
    /* The target state of the MEASURED condition */
    public uint measured_target;
    /* The current state of the trigger */
    public byte state;
    /* True if at least one condition has a non-zero hit count */
    public byte has_hits;
    /* True if the measured value should be displayed as a percentage */
    public byte measured_as_percent;
    /* The trigger's own memrefs (rc_parse_trigger); null when it shares the runtime's (has_memrefs == 0) */
    public rc_memrefs_t memrefs;
}

// ===== rc_value.h =====
/// <summary>rc_value_t. Derives from rc_memref_t so a value can stand in as an operand's memref (rich presence helper
/// variables: C casts &amp;value-&gt;value to rc_memref_t*).</summary>
public sealed class rc_value_t : rc_memref_t
{
    /* The list of possible values (traverse next chain, pick max). */
    public rc_condset_t conditions;
    /* The name of the variable. */
    public string name;
    /* The next variable in the chain. */
    public rc_value_t next;
    /* The value's own memrefs (rc_parse_value); null when shared (has_memrefs == 0) */
    public rc_memrefs_t memrefs;
}

// ===== rc_lboard.h =====
public sealed class rc_lboard_t
{
    /* The trigger that determines when to start the leaderboard. */
    public rc_trigger_t start = new();
    /* The trigger that determines when to submit the leaderboard. */
    public rc_trigger_t submit = new();
    /* The trigger that determines when to cancel the leaderboard. */
    public rc_trigger_t cancel = new();
    /* The value reported by the leaderboard. */
    public rc_value_t value = new();
    /* An alternate value to report while the leaderboard is active. */
    public rc_value_t progress;
    /* The current state of the leadeboard. */
    public byte state;
    /* The leaderboard's own memrefs (rc_parse_lboard); null when shared */
    public rc_memrefs_t memrefs;
}

// ===== rc_richpresence.h =====
public sealed class rc_richpresence_lookup_item_t
{
    /* The lower bound of values assigned to this label. */
    public uint first;
    /* The upper bound of values assigned to this label. */
    public uint last;
    /* The label to display */
    public string label;
    /* The tree node for values lower than the lower bound. */
    public rc_richpresence_lookup_item_t left;
    /* The tree node for values higher than the upper bound. */
    public rc_richpresence_lookup_item_t right;
}

public sealed class rc_richpresence_lookup_t
{
    /* The name of the lookup. */
    public string name;
    /* The root node of the value tree. */
    public rc_richpresence_lookup_item_t root;
    /* The next node of the lookup list. */
    public rc_richpresence_lookup_t next;
    /* The default label to display if no match is found in the value tree. */
    public string default_label;
    /* The format to apply for formatting macros. (RC_FORMAT_*) */
    public byte format;
}

public sealed class rc_richpresence_display_part_t
{
    /* The text associated to this display segment. */
    public string text;
    /* The next node of the display list. */
    public rc_richpresence_display_part_t next;
    /* The macro associated to this display segment. */
    public rc_richpresence_lookup_t lookup;
    /* A reference to a measured value from script's values list. */
    public rc_operand_t value;
    /* The format of the segment. (RC_FORMAT_* for built-in macros, RC_FORMAT_RP_* extensions for other segments) */
    public byte display_type;
}

public sealed class rc_richpresence_display_t
{
    /* The trigger that makes this conditional display string active. */
    public rc_trigger_t trigger = new();
    /* The next display string in the display string list. */
    public rc_richpresence_display_t next;
    /* The first segment of the display string. */
    public rc_richpresence_display_part_t display;
    /* True if at least one condition of the trigger has a non-zero hit target */
    public byte has_required_hits;
}

public sealed class rc_richpresence_t
{
    /* The first display string in the display string list. */
    public rc_richpresence_display_t first_display;
    /* The first lookup in the lookup list. */
    public rc_richpresence_lookup_t first_lookup;
    /* The list of values passed to the macros. */
    public rc_value_t values;
    /* The rich presence's own memrefs (rc_parse_richpresence); null when shared */
    public rc_memrefs_t memrefs;
}
