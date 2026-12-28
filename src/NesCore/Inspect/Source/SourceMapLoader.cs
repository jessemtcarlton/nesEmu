namespace NesCore.Inspect.Source;

/// <summary>
/// Finds and reads a program's symbol files into a <see cref="SourceMap"/>: by extension (.dbg ld65, .elf / .out ELF with DWARF,
/// .sym RGBDS / WLA-DX / asar / bass, .map RGBDS, .noi and .cdb SDCC), or next to a game (the game's name with each of those
/// extensions). Never throws for a bad file: the problem goes to <see cref="SourceMap.Warnings"/>.
/// </summary>
public static class SourceMapLoader
{
    /// <summary>Files larger than this are not read (a symbol file is far smaller).</summary>
    public const long MaxFileBytes = 256L << 20;

    /// <summary>The extensions looked for next to a game, in order.</summary>
    public static readonly string[] Extensions = [".dbg", ".elf", ".sym", ".map", ".noi", ".cdb"];

    /// <summary>The symbol system of a console whose main processor has the disassembler named <paramref name="disassembler"/>
    /// (how bank:address pairs are read).</summary>
    public static SymbolSystem SystemFor(string disassembler) => disassembler switch
    {
        "SM83" => SymbolSystem.GameBoy,
        "65816" => SymbolSystem.Snes,
        "Z80" => SymbolSystem.MasterSystem,
        _ => SymbolSystem.Generic,
    };

    /// <summary>Reads every symbol file next to <paramref name="romPath"/> ("game.dbg", "game.nes.dbg", "game.elf"...).</summary>
    public static SourceMap LoadForRom(string? romPath, SymbolSystem system)
    {
        var map = new SourceMap();
        if (string.IsNullOrEmpty(romPath)) return map;
        string dir, stem, file;
        try
        {
            dir = Path.GetDirectoryName(Path.GetFullPath(romPath)) ?? ".";
            stem = Path.GetFileNameWithoutExtension(romPath);
            file = Path.GetFileName(romPath);
        }
        catch (ArgumentException) { return map; } // not a path: nothing next to it
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ext in Extensions)
            foreach (var p in new[] { Path.Combine(dir, stem + ext), Path.Combine(dir, file + ext) })
                if (seen.Add(p) && File.Exists(p)) Load(map, p, system);
        return map;
    }

    /// <summary>Reads one symbol file into <paramref name="map"/>, choosing the reader by its extension and contents.</summary>
    public static void Load(SourceMap map, string path, SymbolSystem system)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) { map.Warnings.Add($"{path}: not found"); return; }
            if (info.Length > MaxFileBytes) { map.Warnings.Add($"{path}: larger than {MaxFileBytes >> 20} MiB, not read"); return; }
            var bytes = File.ReadAllBytes(path);
            string? baseDir = Path.GetDirectoryName(Path.GetFullPath(path));
            Read(map, bytes, Path.GetExtension(path).ToLowerInvariant(), system, baseDir);
            map.Files.Add(path);
        }
        catch (IOException ex) { map.Warnings.Add($"{path}: {ex.Message}"); }
        catch (UnauthorizedAccessException ex) { map.Warnings.Add($"{path}: {ex.Message}"); }
        catch (InvalidDataException ex) { map.Warnings.Add($"{path}: {ex.Message}"); }
    }

    /// <summary>Reads the bytes of a symbol file whose extension is <paramref name="ext"/> (".dbg"...; an ELF file is known by its
    /// signature whatever its name). Throws <see cref="InvalidDataException"/> for a damaged ELF file.</summary>
    public static void Read(SourceMap map, byte[] bytes, string ext, SymbolSystem system, string? baseDir = null)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(bytes);
        if (ElfImage.IsElf(bytes)) { ElfImage.Read(bytes, map, baseDir); return; }
        string text = System.Text.Encoding.UTF8.GetString(bytes);
        switch (ext)
        {
            case ".dbg": Ld65DbgReader.Read(text, map, system == SymbolSystem.Nes ? 16 : 0, baseDir); break;
            case ".map": SymbolTextReaders.ReadRgbdsMap(text, map); break;
            case ".noi": SymbolTextReaders.ReadNoi(text, map, system); break;
            case ".cdb": SymbolTextReaders.ReadCdb(text, map, system, baseDir); break;
            default: SymbolTextReaders.ReadSym(text, map, system, baseDir); break;
        }
    }
}
