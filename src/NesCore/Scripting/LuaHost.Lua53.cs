using MoonSharp.Interpreter;

namespace NesCore.Scripting;

// Lua 5.3 / 5.4 on the Lua 5.2 engine: the helpers Lua53.Translate's rewritten operators call, and the 5.3 math functions scripts
// written for Mesen 2 use (math.tointeger, math.type, math.ult, math.maxinteger, math.mininteger). Numbers are doubles here, so
// integers keep their exact value up to 2^53; the bit operators work on 64-bit integers as in Lua 5.3 and give their result back
// as a number.
public sealed partial class LuaHost
{
    /// <summary>Lua 5.3's conversion of an operand of a bit operator to an integer: a number with an exact integer value, or a
    /// string that reads as one.</summary>
    static long BitOperand(DynValue v, string op)
    {
        double? n = v.Type == DataType.Number ? v.Number : v.Type == DataType.String ? v.CastToNumber() : null;
        if (n == null)
            throw new ScriptRuntimeException($"attempt to perform bitwise operation on a {v.Type.ToLuaTypeString()} value ({op})");
        double d = n.Value;
        if (d != Math.Floor(d) || double.IsInfinity(d) || d < -9.2233720368547758E18 || d >= 9.2233720368547758E18)
            throw new ScriptRuntimeException($"number has no integer representation ({op})");
        return (long)d;
    }

    static long ShiftLeft(long x, long n)
    {
        if (n <= -64 || n >= 64) return 0;
        return n >= 0 ? (long)((ulong)x << (int)n) : (long)((ulong)x >> (int)-n);
    }

    void RegisterLua53(Table g)
    {
        DynValue Bin(string op, Func<long, long, long> f) => DynValue.NewCallback((c, a) =>
            D(f(BitOperand(a[0], op), BitOperand(a[1], op))));
        g["__lua53_band"] = Bin("&", (x, y) => x & y);
        g["__lua53_bor"] = Bin("|", (x, y) => x | y);
        g["__lua53_bxor"] = Bin("~", (x, y) => x ^ y);
        g["__lua53_shl"] = Bin("<<", ShiftLeft);
        g["__lua53_shr"] = Bin(">>", (x, n) => ShiftLeft(x, -n));
        g["__lua53_bnot"] = DynValue.NewCallback((c, a) => D(~BitOperand(a[0], "~")));
        g["__lua53_idiv"] = DynValue.NewCallback((c, a) =>
        {
            double x = a[0].CastToNumber() ?? throw new ScriptRuntimeException($"attempt to perform arithmetic on a {a[0].Type.ToLuaTypeString()} value (//)");
            double y = a[1].CastToNumber() ?? throw new ScriptRuntimeException($"attempt to perform arithmetic on a {a[1].Type.ToLuaTypeString()} value (//)");
            bool ints = x == Math.Floor(x) && y == Math.Floor(y) && !double.IsInfinity(x);
            if (ints && y == 0) throw new ScriptRuntimeException("attempt to perform 'n//0'");
            return D(Math.Floor(x / y));
        });

        var math = (Table)g["math"];
        static bool IsInt(double d) => d == Math.Floor(d) && !double.IsInfinity(d);
        if (math.Get("tointeger").IsNil())
            math["tointeger"] = DynValue.NewCallback((c, a) => a[0].Type == DataType.Number && IsInt(a[0].Number) ? a[0] : DynValue.Nil);
        if (math.Get("type").IsNil())
            math["type"] = DynValue.NewCallback((c, a) => a[0].Type != DataType.Number ? DynValue.Nil
                : DynValue.NewString(IsInt(a[0].Number) ? "integer" : "float"));
        if (math.Get("ult").IsNil())
            math["ult"] = DynValue.NewCallback((c, a) => B((ulong)BitOperand(a[0], "math.ult") < (ulong)BitOperand(a[1], "math.ult")));
        if (math.Get("maxinteger").IsNil()) math["maxinteger"] = D(long.MaxValue);
        if (math.Get("mininteger").IsNil()) math["mininteger"] = D(long.MinValue);
    }
}
