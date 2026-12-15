// Minimal C# equivalent of rcheevos test/test_framework.h and test/runtime/mock_memory.h (MIT licence, see
// src/NesCore/Achievements/Rcheevos/LICENSE-rcheevos.txt). A failed ASSERT throws, which aborts the current test
// (the C framework returns from every helper on failure, with the same effect).
#nullable disable
#pragma warning disable CS8981
using NesCore.Achievements.Rcheevos;

namespace NesTest;

sealed class memory_t
{
    public byte[] ram;
    public int size;
}

static class RaTestFramework
{
    sealed class AssertFailed(string message) : Exception(message);

    static int _pass, _fail;
    static string _suite = "";
    public static readonly List<string> Failures = new();

    public static void Reset() { _pass = _fail = 0; Failures.Clear(); }
    public static int Passed => _pass;
    public static int Failed => _fail;

    public static void SUITE(string name) => _suite = name;

    public static void TEST(string name, Action test)
    {
        try
        {
            test();
            _pass++;
        }
        catch (AssertFailed e)
        {
            _fail++;
            string where = e.StackTrace?.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => !l.Contains("RaTestFramework")) ?? "";
            int at = where.LastIndexOf(" in ", StringComparison.Ordinal);
            if (at >= 0) where = where[(at + 4)..];
            Failures.Add($"{_suite}.{name}: {e.Message}  [{Path.GetFileName(where)}]");
        }
        catch (Exception e)
        {
            _fail++;
            Failures.Add($"{_suite}.{name}: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
        }
    }

    static void Fail(string msg) => throw new AssertFailed(msg);

    public static uint read_memory(uint address, Span<byte> buffer, uint num_bytes, object ud)
    {
        var memory = (memory_t)ud;

        if (address >= (uint)memory.size)
            return 0;

        uint available = (uint)memory.size - address;
        if (available < num_bytes)
            num_bytes = available;

        memory.ram.AsSpan((int)address, (int)num_bytes).CopyTo(buffer);
        return num_bytes;
    }

    // ---- ASSERT_* (C compares as int / unsigned / double / pointer) ----
    static int I(long v) => unchecked((int)v);
    public static void ASSERT_NUM_EQUALS(long value, long expected) { if (I(value) != I(expected)) Fail($"Expected {I(expected)}, got {I(value)}"); }
    public static void ASSERT_NUM_EQUALS(bool value, long expected) => ASSERT_NUM_EQUALS(value ? 1 : 0, expected);
    public static void ASSERT_NUM_EQUALS(long value, bool expected) => ASSERT_NUM_EQUALS(value, expected ? 1 : 0);
    public static void ASSERT_NUM_EQUALS(bool value, bool expected) => ASSERT_NUM_EQUALS(value ? 1 : 0, expected ? 1 : 0);
    public static void ASSERT_NUM_NOT_EQUALS(long value, long expected) { if (I(value) == I(expected)) Fail($"Expected not {I(expected)}"); }
    public static void ASSERT_NUM_GREATER(long value, long expected) { if (!(I(value) > I(expected))) Fail($"Expected {I(value)} > {I(expected)}"); }
    public static void ASSERT_NUM_GREATER_EQUALS(long value, long expected) { if (!(I(value) >= I(expected))) Fail($"Expected {I(value)} >= {I(expected)}"); }
    public static void ASSERT_NUM_LESS(long value, long expected) { if (!(I(value) < I(expected))) Fail($"Expected {I(value)} < {I(expected)}"); }
    public static void ASSERT_NUM_LESS_EQUALS(long value, long expected) { if (!(I(value) <= I(expected))) Fail($"Expected {I(value)} <= {I(expected)}"); }
    public static void ASSERT_NUM_EQUALS(double value, double expected) => ASSERT_NUM_EQUALS(unchecked((long)value), unchecked((long)expected));
    public static void ASSERT_NUM_LESS(double value, double expected) => ASSERT_NUM_LESS(unchecked((long)value), unchecked((long)expected));
    public static void ASSERT_UNUM_EQUALS(long value, long expected) { if ((uint)value != (uint)expected) Fail($"Expected {(uint)expected}, got {(uint)value}"); }
    public static void ASSERT_TRUE(long value) { if (I(value) == 0) Fail("Expected true"); }
    public static void ASSERT_TRUE(bool value) { if (!value) Fail("Expected true"); }
    public static void ASSERT_FALSE(long value) { if (I(value) != 0) Fail("Expected false"); }
    public static void ASSERT_FALSE(bool value) { if (value) Fail("Expected false"); }
    public static void ASSERT_DBL_EQUALS(double value, double expected) { if (value != expected) Fail($"Expected {expected}, got {value}"); }

    public static void ASSERT_FLOAT_EQUALS(double value, double expected)
    {
        float v = (float)value, e = (float)expected;
        double diff = v > e ? (double)v - e : (double)e - v;
        if (diff >= 0.0000002) Fail($"Expected {e}, got {v}");
    }

    public static void ASSERT_PTR_NULL(object value) { if (value != null) Fail("Expected null"); }
    public static void ASSERT_PTR_NOT_NULL(object value) { if (value == null) Fail("Expected not null"); }
    public static void ASSERT_PTR_EQUALS(object value, object expected) { if (!ReferenceEquals(value, expected)) Fail("Expected same object"); }

    public static void ASSERT_STR_EQUALS(string value, string expected)
    {
        if (value != expected) Fail($"Expected \"{expected}\", got \"{value}\"");
    }

    public static void ASSERT_STR_EQUALS(char[] value, string expected) => ASSERT_STR_EQUALS(cstr(value), expected);

    public static void ASSERT_FAIL(string message) => Fail(message);
    public static void ASSERT_MESSAGE(string message) => Fail(message);

    /// <summary>NUL-terminated char buffer to string.</summary>
    public static string cstr(char[] buffer)
    {
        int n = Array.IndexOf(buffer, '\0');
        return new string(buffer, 0, n < 0 ? buffer.Length : n);
    }

    public static string cstr(string s) => s;

    /// <summary>A C literal whose chars are UTF-8 bytes (from \x escapes) decoded to a .NET string.</summary>
    public static string U8(string bytes) => System.Text.Encoding.UTF8.GetString(System.Text.Encoding.Latin1.GetBytes(bytes));
    public static int strlen(string s) => s.Length;
    public static int strlen(char[] s) => cstr(s).Length;
}
