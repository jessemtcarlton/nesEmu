using System.Globalization;
using System.Text;
using BeamRacer.Sdk;

namespace Glimmer;

/// <summary>Glimmer's instructions (see README.md for the language).</summary>
enum Op : byte
{
    End, Set, Add, Sub, Mul, Div, Mod, And, Or, Rnd, Lt, Eq, Jmp, Jz, Jnz,
    Cls, Rect, Pix, Digits, Tone, Peek, Poke, Input,
}

/// <summary>One compiled instruction: an operation and up to five operands; an operand is a literal, or a variable a-z
/// (<see cref="IsVar"/> bit n set: operand n names variable <c>Args[n]</c>).</summary>
readonly record struct Instr(Op Op, int A, int B, int C, int D, int E, byte IsVar)
{
    public int Arg(int n) => n switch { 0 => A, 1 => B, 2 => C, 3 => D, _ => E };
}

/// <summary>
/// A compiled Glimmer cartridge. A cartridge is a UTF-8 text file whose first line is <c>#!glimmer 1</c>, then one instruction per
/// line (<c>op arg arg ...</c>), labels (<c>name:</c>), comments after <c>;</c> and an optional <c>title "..."</c>. It must have
/// the labels <c>init</c> (run once at power-on) and <c>frame</c> (run every frame until <c>end</c>). Compiling checks
/// everything, so running never meets a malformed instruction.
/// </summary>
sealed class GlimmerScript
{
    public const string Magic = "#!glimmer";
    public const int MaxInstructions = 4096;

    public required Instr[] Code { get; init; }
    public required int InitAt { get; init; }
    public required int FrameAt { get; init; }
    public required string Title { get; init; }

    static readonly Dictionary<string, (Op Op, string Shape)> Ops = new(StringComparer.Ordinal)
    {
        // shape: v = a variable to write, x = a value (literal or variable), l = a label
        ["end"] = (Op.End, ""), ["set"] = (Op.Set, "vx"), ["add"] = (Op.Add, "vx"), ["sub"] = (Op.Sub, "vx"),
        ["mul"] = (Op.Mul, "vx"), ["div"] = (Op.Div, "vx"), ["mod"] = (Op.Mod, "vx"), ["and"] = (Op.And, "vx"),
        ["or"] = (Op.Or, "vx"), ["rnd"] = (Op.Rnd, "vx"), ["lt"] = (Op.Lt, "vxx"), ["eq"] = (Op.Eq, "vxx"),
        ["jmp"] = (Op.Jmp, "l"), ["jz"] = (Op.Jz, "xl"), ["jnz"] = (Op.Jnz, "xl"),
        ["cls"] = (Op.Cls, "x"), ["rect"] = (Op.Rect, "xxxxx"), ["pix"] = (Op.Pix, "xxx"), ["digits"] = (Op.Digits, "xxxx"),
        ["tone"] = (Op.Tone, "xxx"), ["peek"] = (Op.Peek, "vx"), ["poke"] = (Op.Poke, "xx"), ["input"] = (Op.Input, "v"),
    };

    /// <summary>The file starts like a Glimmer cartridge (the probe's content check).</summary>
    public static bool HasMagic(ReadOnlySpan<byte> head)
    {
        if (head.Length >= 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF) head = head[3..]; // a UTF-8 byte order mark
        return head.StartsWith("#!glimmer"u8);
    }

    /// <summary>Compiles a cartridge; throws <see cref="PlatformContentException"/> with the line for anything wrong.</summary>
    public static GlimmerScript Compile(byte[] image)
    {
        if (!HasMagic(image)) throw new PlatformContentException("This is not a Glimmer cartridge (it must start with \"#!glimmer 1\").");
        string text;
        try { text = new UTF8Encoding(false, true).GetString(image); }
        catch (DecoderFallbackException) { throw new PlatformContentException("A Glimmer cartridge must be UTF-8 text."); }
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (!lines[0].TrimStart('﻿').Trim().Equals("#!glimmer 1", StringComparison.Ordinal))
            throw new PlatformContentException("This cartridge needs a newer Glimmer (only version 1 is known).");
        var labels = new Dictionary<string, int>(StringComparer.Ordinal);
        var pending = new List<(int Line, string Op, string[] Args)>();
        string title = "";
        for (int n = 1; n < lines.Length; n++)
        {
            string line = lines[n];
            int semi = line.IndexOf(';', StringComparison.Ordinal);
            if (semi >= 0 && !line.TrimStart().StartsWith("title", StringComparison.Ordinal)) line = line[..semi];
            line = line.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("title ", StringComparison.Ordinal)) { title = line[6..].Trim().Trim('"'); continue; }
            if (line.EndsWith(':'))
            {
                string name = line[..^1].Trim();
                if (name.Length == 0 || !labels.TryAdd(name, pending.Count)) throw Bad(n, $"label \"{name}\" is empty or used twice");
                continue;
            }
            var parts = line.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            pending.Add((n, parts[0], parts[1..]));
            if (pending.Count > MaxInstructions) throw Bad(n, $"more than {MaxInstructions} instructions");
        }
        if (!labels.TryGetValue("init", out int init) || !labels.TryGetValue("frame", out int frame))
            throw new PlatformContentException("A Glimmer cartridge needs an \"init:\" and a \"frame:\" label.");
        var code = new Instr[pending.Count + 1];
        for (int i = 0; i < pending.Count; i++)
        {
            var (line, opName, args) = pending[i];
            if (!Ops.TryGetValue(opName, out var spec)) throw Bad(line, $"unknown instruction \"{opName}\"");
            if (args.Length != spec.Shape.Length) throw Bad(line, $"\"{opName}\" takes {spec.Shape.Length} operands");
            var v = new int[5];
            byte isVar = 0;
            for (int k = 0; k < args.Length; k++)
            {
                string a = args[k];
                switch (spec.Shape[k])
                {
                    case 'v':
                        if (!IsVarName(a)) throw Bad(line, $"\"{a}\" is not a variable (a to z)");
                        v[k] = a[0] - 'a'; isVar |= (byte)(1 << k);
                        break;
                    case 'l':
                        if (!labels.TryGetValue(a, out int at)) throw Bad(line, $"no label \"{a}\"");
                        v[k] = at;
                        break;
                    default:
                        if (IsVarName(a)) { v[k] = a[0] - 'a'; isVar |= (byte)(1 << k); }
                        else if (int.TryParse(a, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int lit)) v[k] = lit;
                        else if (a.StartsWith("0x", StringComparison.Ordinal) && int.TryParse(a.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hex)) v[k] = hex;
                        else throw Bad(line, $"\"{a}\" is not a number or a variable");
                        break;
                }
            }
            code[i] = new Instr(spec.Op, v[0], v[1], v[2], v[3], v[4], isVar);
        }
        code[^1] = new Instr(Op.End, 0, 0, 0, 0, 0, 0); // running off the end ends the frame
        return new GlimmerScript { Code = code, InitAt = init, FrameAt = frame, Title = title };
    }

    static bool IsVarName(string a) => a.Length == 1 && a[0] is >= 'a' and <= 'z';

    static PlatformContentException Bad(int line, string why) => new($"Glimmer cartridge, line {line + 1}: {why}.");
}
