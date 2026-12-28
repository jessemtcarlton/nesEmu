using System.Globalization;
using System.Text;
using MoonSharp.Interpreter;

namespace NesCore.Scripting;

// Lua's io library for scripts written for Mesen (which offers it when "allow access to I/O and OS functions" is on): io.open,
// io.lines, io.close, io.type, io.write / io.read (the script console), and the file methods write, read, lines, seek, flush,
// close. Only when the host allows file access (LuaEnvironment.AllowFileAccess); otherwise io.open and io.lines raise an error
// that says so. Strings are bytes (one character per byte), so binary files (emu.takeScreenshot's PNG) are written as they are.
public sealed partial class LuaHost
{
    /// <summary>The script's open files (closed when it stops).</summary>
    readonly Dictionary<Table, FileStream> _files = new();
    readonly StringBuilder _ioOut = new();

    void RegisterIo(Table g)
    {
        var io = NewTable();
        g["io"] = io;
        Fn(io, "open", a =>
        {
            string path = Str(a, 0, "io.open");
            string mode = a[1].IsNil() ? "r" : Str(a, 1, "io.open");
            RequireFiles("io.open");
            try { return DynValue.NewTable(OpenFile(path, mode)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(path + ": " + ex.Message)); }
        });
        Fn(io, "lines", a =>
        {
            RequireFiles("io.lines");
            string path = Str(a, 0, "io.lines");
            var f = OpenFile(path, "r");
            f["__io_lines"] = DynValue.True; // closed at the end, as Lua's io.lines does
            return f.Get("__lines");
        });
        Fn(io, "close", a => { if (a[0].Type == DataType.Table) CloseFile(a[0].Table); return B(true); });
        Fn(io, "type", a => a[0].Type == DataType.Table && a[0].Table.Get("__file").CastToBool()
            ? DynValue.NewString(_files.ContainsKey(a[0].Table) ? "file" : "closed file") : DynValue.Nil);
        Fn(io, "write", a =>
        {
            for (int i = 0; i < a.Count; i++) _ioOut.Append(a[i].ToPrintString());
            FlushIoOut(false);
            return DynValue.NewTable(io);
        });
        Fn(io, "read", a => DynValue.Nil); // no console input
    }

    void FlushIoOut(bool all)
    {
        string s = _ioOut.ToString();
        int nl = s.LastIndexOf('\n');
        if (nl < 0 && !all) return;
        string done = all ? s : s[..nl];
        foreach (var line in done.Split('\n')) Print(line.TrimEnd('\r'));
        _ioOut.Clear();
        if (!all) _ioOut.Append(s[(nl + 1)..]);
    }

    void RequireFiles(string fn)
    {
        if (!_env.AllowFileAccess)
            throw new ScriptRuntimeException($"{fn}: file access is off for scripts here (Mesen's 'allow access to I/O and OS functions'; NesTest luarun allows it)");
    }

    void CloseFiles()
    {
        foreach (var f in _files.Values) { try { f.Dispose(); } catch (IOException) { } }
        _files.Clear();
        if (_ioOut.Length > 0) FlushIoOut(true);
    }

    void CloseFile(Table f)
    {
        if (_files.Remove(f, out var fs)) fs.Dispose();
    }

    Table OpenFile(string path, string mode)
    {
        string m = mode.Replace("b", "", StringComparison.Ordinal);
        var (fm, fa) = m switch
        {
            "r" => (FileMode.Open, FileAccess.Read),
            "w" => (FileMode.Create, FileAccess.Write),
            "a" => (FileMode.Append, FileAccess.Write),
            "r+" => (FileMode.Open, FileAccess.ReadWrite),
            "w+" => (FileMode.Create, FileAccess.ReadWrite),
            "a+" => (FileMode.OpenOrCreate, FileAccess.ReadWrite),
            _ => throw new ArgumentException("invalid mode '" + mode + "'"),
        };
        var fs = new FileStream(path, fm, fa, FileShare.ReadWrite);
        if (m == "a+") fs.Seek(0, SeekOrigin.End);
        var t = NewTable();
        t["__file"] = DynValue.True;
        _files[t] = fs;
        FileStream S(CallbackArguments a, string fn)
        {
            if (!_files.ContainsKey(t)) throw new ScriptRuntimeException($"{fn}: attempt to use a closed file");
            return fs;
        }
        DynValue Method(Func<CallbackArguments, DynValue> f) => DynValue.NewCallback((c, a) => f(a));
        t["write"] = Method(a =>
        {
            var s = S(a, "file:write");
            for (int i = 1; i < a.Count; i++)
            {
                var v = a[i];
                string str = v.Type == DataType.Number ? v.Number.ToString(CultureInfo.InvariantCulture) : v.Type == DataType.String ? v.String
                    : throw BadArg(i, "write", "string", v);
                var bytes = new byte[str.Length];
                for (int k = 0; k < str.Length; k++) bytes[k] = (byte)str[k];
                s.Write(bytes);
            }
            return DynValue.NewTable(t);
        });
        t["flush"] = Method(a => { S(a, "file:flush").Flush(); return DynValue.NewTable(t); });
        t["close"] = Method(a => { CloseFile(t); return B(true); });
        t["seek"] = Method(a =>
        {
            var s = S(a, "file:seek");
            string whence = a[1].IsNil() ? "cur" : Str(a, 1, "seek");
            long off = a[2].IsNil() ? 0 : (long)Num(a, 2, "seek");
            s.Seek(off, whence switch { "set" => SeekOrigin.Begin, "end" => SeekOrigin.End, _ => SeekOrigin.Current });
            return D(s.Position);
        });
        t["setvbuf"] = Method(a => B(true));
        DynValue ReadOne(FileStream s, DynValue fmt)
        {
            if (fmt.Type == DataType.Number)
            {
                int n = (int)fmt.Number;
                var buf = new byte[Math.Max(0, n)];
                int got = s.Read(buf, 0, buf.Length);
                if (got == 0 && n > 0) return DynValue.Nil;
                return DynValue.NewString(BytesToLua(buf[..got]));
            }
            string f = fmt.IsNil() ? "l" : fmt.String.TrimStart('*');
            if (f.StartsWith('a'))
            {
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                return DynValue.NewString(BytesToLua(ms.ToArray()));
            }
            if (f.StartsWith('n'))
            {
                var sb = new StringBuilder();
                int b;
                while ((b = s.ReadByte()) >= 0 && char.IsWhiteSpace((char)b)) { }
                while (b >= 0 && ((char)b is (>= '0' and <= '9') or '.' or '-' or '+' or 'e' or 'E' or 'x' or 'X' || char.IsAsciiHexDigit((char)b))) { sb.Append((char)b); b = s.ReadByte(); }
                if (b >= 0) s.Seek(-1, SeekOrigin.Current);
                return double.TryParse(sb.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? D(d) : DynValue.Nil;
            }
            // a line ("l" without, "L" with its end)
            var line = new StringBuilder();
            int c;
            bool any = false;
            while ((c = s.ReadByte()) >= 0)
            {
                any = true;
                if (c == '\n') { if (f.StartsWith('L')) line.Append('\n'); break; }
                line.Append((char)c);
            }
            if (!any) return DynValue.Nil;
            string text = line.ToString();
            if (!f.StartsWith('L') && text.EndsWith('\r')) text = text[..^1];
            return DynValue.NewString(text);
        }
        t["read"] = Method(a =>
        {
            var s = S(a, "file:read");
            if (a.Count <= 1) return ReadOne(s, DynValue.Nil);
            var r = new DynValue[a.Count - 1];
            for (int i = 1; i < a.Count; i++) r[i - 1] = ReadOne(s, a[i]);
            return DynValue.NewTuple(r);
        });
        var lines = DynValue.NewCallback((c, a) =>
        {
            if (!_files.ContainsKey(t)) return DynValue.Nil;
            var v = ReadOne(fs, DynValue.Nil);
            if (v.IsNil() && t.Get("__io_lines").CastToBool()) CloseFile(t);
            return v;
        });
        t["__lines"] = lines;
        t["lines"] = Method(a => lines);
        return t;
    }
}
