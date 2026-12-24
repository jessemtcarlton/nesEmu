using System.IO.Compression;
using System.Text;
using MusicCore;

static partial class MusicTest
{
    /// <summary>A 260-byte GBA ROM in ARM code: it turns the sound on (SOUNDCNT_X, _L, _H), sets square channel 1 to volume 15 and
    /// starts it with the SOUND1CNT_X word stored at 100h (the song: a minigsf patches it), then loops.</summary>
    internal static byte[] TestGbaRom(int freq)
    {
        uint[] code =
        [
            0xE3A00404, 0xE3A01080, 0xE1C018B4, 0xE3A01CFF, 0xE3811077, 0xE1C018B0, 0xE3A01002, 0xE1C018B2,
            0xE3A01CF0, 0xE3811080, 0xE1C016B2, 0xE59F100C, 0xE1C016B4, 0xEAFFFFFE,
        ];
        var rom = new byte[0x104];
        BitConverter.GetBytes(0xEA00002Eu).CopyTo(rom, 0); // B 0C0h
        for (int i = 0; i < code.Length; i++) BitConverter.GetBytes(code[i]).CopyTo(rom, 0xC0 + i * 4);
        BitConverter.GetBytes(0x8000u | (uint)freq).CopyTo(rom, 0x100);
        return rom;
    }

    /// <summary>A PSF version 22h file: the program (entry, offset, size, bytes) zlib-compressed, and tags.</summary>
    internal static byte[] TestPsf(uint offset, byte[] bytes, string tags, uint entry = 0x08000000)
    {
        var prog = new List<byte>();
        prog.AddRange(BitConverter.GetBytes(entry));
        prog.AddRange(BitConverter.GetBytes(offset));
        prog.AddRange(BitConverter.GetBytes((uint)bytes.Length));
        prog.AddRange(bytes);
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true)) z.Write([.. prog]);
        var comp = ms.ToArray();
        var o = new List<byte>("PSF"u8.ToArray()) { 0x22 };
        o.AddRange(BitConverter.GetBytes(0u));
        o.AddRange(BitConverter.GetBytes((uint)comp.Length));
        o.AddRange(BitConverter.GetBytes(Crc(comp)));
        o.AddRange(comp);
        if (tags.Length > 0) { o.AddRange("[TAG]"u8.ToArray()); o.AddRange(Encoding.UTF8.GetBytes(tags)); }
        return [.. o];
    }

    static uint Crc(byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in data) { crc ^= b; for (int k = 0; k < 8; k++) crc = (crc >> 1) ^ (0xEDB88320 & (uint)-(int)(crc & 1)); }
        return ~crc;
    }

    /// <summary>A PSF with no program, only its tags (the libraries of a fan-out are tiny).</summary>
    static byte[] TagOnlyPsf(string tags)
    {
        var o = new List<byte>("PSF"u8.ToArray()) { 0x22 };
        o.AddRange(BitConverter.GetBytes(0u)); o.AddRange(BitConverter.GetBytes(0u)); o.AddRange(BitConverter.GetBytes(0u));
        o.AddRange("[TAG]"u8.ToArray());
        o.AddRange(Encoding.UTF8.GetBytes(tags));
        return [.. o];
    }

    /// <summary>The hostile fan-out: a file names _lib..._lib9, each library names nine more, four levels deep (7380 libraries of a
    /// few hundred bytes). The depth limit alone allowed all of them (about 7380 reads of up to 32 MB each in the old code); the
    /// file is refused once it has loaded 16, and quickly.</summary>
    static void GsfFanOut(string dir)
    {
        // the libraries sit beside the file that names them (a name is resolved in the folder of the file that names it)
        string tree = dir;
        string Name(int level, int k) => $"f{level}_{k}.gsflib";
        string Names(int level, int first)
        {
            var sb = new StringBuilder();
            for (int j = 0; j < 9; j++) sb.Append(j == 0 ? "_lib=" : $"_lib{j + 1}=").Append(Name(level, first + j)).Append('\n');
            return sb.ToString();
        }
        int files = 0;
        for (int level = 1; level <= 4; level++)
        {
            int count = (int)Math.Pow(9, level);
            for (int k = 0; k < count; k++)
            {
                string tags = level < 4 ? Names(level + 1, k * 9) : "title=leaf\n";
                File.WriteAllBytes(Path.Combine(tree, Name(level, k)), TagOnlyPsf(tags));
                files++;
            }
        }
        File.WriteAllBytes(Path.Combine(dir, "fan.minigsf"), TestPsf(0x08000100, [0], Names(1, 0)));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        string msg = "";
        try { MusicEngines.Open(Path.Combine(dir, "fan.minigsf")); } catch (InvalidDataException ex) { msg = ex.Message; }
        double secs = sw.Elapsed.TotalSeconds;
        Check("GSF: a fan-out of libraries refused after 16 loads", msg.Contains("loads more than 16 libraries", StringComparison.Ordinal) && secs < 20,
            $"({files} libraries; {msg}; {secs:0.00} s)");
    }

    static void GsfChecks()
    {
        string dir = Path.Combine(_dir, "gsf");
        Directory.CreateDirectory(dir);
        void Put(string name, byte[] data) => File.WriteAllBytes(Path.Combine(dir, name), data);
        Put("test.gsflib", TestPsf(0x08000000, TestGbaRom(1792), ""));
        Put("one.minigsf", TestPsf(0x08000100, BitConverter.GetBytes(0x8000u | 1792), "_lib=test.gsflib\ntitle=Song One\nartist=NesTest\ngame=GSF Test\nlength=0:30\nfade=2.5\ngsfby=MusicTest\n"));
        Put("two.minigsf", TestPsf(0x08000100, BitConverter.GetBytes(0x8000u | 1920), "_lib=test.gsflib\ntitle=Song Two\n"));
        var one = MusicEngines.Open(Path.Combine(dir, "one.minigsf"));
        Check("GSF: tags, length and fade", one.Tags.Title == "Song One" && one.Tags.Artist == "NesTest" && one.Tags.Game == "GSF Test"
            && one.Tags.Ripper == "MusicTest" && one.Track(0).LengthMs == 30000 && one.Track(0).FadeMs == 2500,
            $"({one.Tags.Title} {one.Track(0).LengthMs} {one.Track(0).FadeMs})");
        var a = Play(one, 0, 1000);
        var b = Play(MusicEngines.Open(Path.Combine(dir, "two.minigsf")), 0, 1000);
        int ra = Rising(a), rb = Rising(b);
        // 131072 / (2048 - x): 512 Hz and 1024 Hz
        Check("GSF: the miniGSF's patch over its _lib picks the song", ra is >= 500 and <= 524 && rb is >= 1010 and <= 1036, $"({ra} {rb})");
        Check("GSF: restart repeats", Hash(Play(one, 0, 1000)) == Hash(a));
        // multiboot: the same program in EWRAM
        Put("mb.gsf", TestPsf(0x02000000, TestGbaRom(1792), "", 0x02000000));
        int rm = Rising(Play(MusicEngines.Open(Path.Combine(dir, "mb.gsf")), 0, 1000));
        Check("GSF: a multiboot program runs from EWRAM", rm is >= 500 and <= 524, $"({rm})");
        // libraries follow the playlists' path rules; loops and damage are refused
        bool Refused(string name, byte[] data)
        {
            Put(name, data);
            try { MusicEngines.Open(Path.Combine(dir, name)); return false; } catch (InvalidDataException) { return true; }
        }
        Check("GSF: _lib outside the folder refused", Refused("up.minigsf", TestPsf(0x08000100, [0], "_lib=../test.gsflib\n")));
        Check("GSF: rooted _lib refused", Refused("rooted.minigsf", TestPsf(0x08000100, [0], "_lib=C:\\Windows\\win.ini\n")));
        Check("GSF: network _lib refused", Refused("unc.minigsf", TestPsf(0x08000100, [0], "_lib=\\\\server\\share\\x.gsflib\n")));
        // a valid PSF named .txt: refused for its name alone (without the rule it would load)
        Put("one.txt", TestPsf(0x08000000, TestGbaRom(1792), ""));
        Put("type.minigsf", TestPsf(0x08000100, [0], "_lib=one.txt\n"));
        string typeMsg = "";
        try { MusicEngines.Open(Path.Combine(dir, "type.minigsf")); } catch (InvalidDataException ex) { typeMsg = ex.Message; }
        Check("GSF: _lib of another type refused", typeMsg.Contains("not a music file", StringComparison.Ordinal), $"({typeMsg})");
        Check("GSF: missing _lib refused", Refused("missing.minigsf", TestPsf(0x08000100, [0], "_lib=none.gsflib\n")));
        // a library is loaded once; a fan-out of 9 names at each of 4 levels is 7380 libraries: at most 16 are loaded, and it is quick
        Check("GSF: a library named twice refused", Refused("twice.minigsf", TestPsf(0x08000100, [0], "_lib=test.gsflib\n_lib2=test.gsflib\n")));
        GsfFanOut(dir);
        // libraries read and inflated together stay within 64 MB: three 31 MB programs (they compress to a few KB) are refused
        Put("big1.gsflib", TestPsf(0x08000000, new byte[31 << 20], ""));
        Put("big2.gsflib", TestPsf(0x08000000, new byte[31 << 20], ""));
        Put("big3.gsflib", TestPsf(0x08000000, new byte[31 << 20], ""));
        Put("big.minigsf", TestPsf(0x08000100, [0], "_lib=big1.gsflib\n_lib2=big2.gsflib\n_lib3=big3.gsflib\n"));
        string bigMsg = "";
        try { MusicEngines.Open(Path.Combine(dir, "big.minigsf")); } catch (InvalidDataException ex) { bigMsg = ex.Message; }
        Check("GSF: libraries together past 64 MB refused", bigMsg.Contains("64 MB together", StringComparison.Ordinal), $"({bigMsg})");
        Check("GSF: a _lib naming itself refused (depth limit)", Refused("self.gsflib", TestPsf(0x08000100, [0], "_lib=self.gsflib\n")));
        var bad = TestPsf(0x08000000, TestGbaRom(1792), ""); bad[20] ^= 0xFF;
        Check("GSF: CRC mismatch refused", Refused("crc.gsf", bad));
        var psx = TestPsf(0x08000000, TestGbaRom(1792), ""); psx[3] = 0x01;
        Check("GSF: a PSF of another console refused", Refused("psx.gsf", psx));
        HostileSamples.Add(("GSF", TestPsf(0x08000000, TestGbaRom(1792), "title=x\nlength=1:00\n"), ".gsf"));
    }
}
