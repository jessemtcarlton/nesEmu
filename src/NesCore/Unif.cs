namespace NesCore;

/// <summary>
/// UNIF (.unf / .unif) loader: parses the 32-byte header and the chunk list, concatenates PRG0..PRGF / CHR0..CHRF in order, and maps the
/// MAPR board name to an iNES mapper number (+ submapper / PRG RAM size) with a table based on the NESdev "UNIF to NES 2.0 Mapping" page.
/// </summary>
public static class Unif
{
    public static bool HasHeader(byte[] d) => d.Length >= 32 && d[0] == 'U' && d[1] == 'N' && d[2] == 'I' && d[3] == 'F';

    /// <summary>Board name (without the NES-/HVC-/UNL-/BMC-... prefix, upper-case, punctuation kept) -> (mapper, submapper, PRG RAM bytes or 0 = default).</summary>
    static readonly Dictionary<string, (int Mapper, int Sub, int Ram)> Boards = BuildBoards();

    static Dictionary<string, (int, int, int)> BuildBoards()
    {
        var t = new Dictionary<string, (int, int, int)>();
        void Add(int mapper, string names, int sub = 0, int ram = 0)
        {
            foreach (var n in names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) t[Norm(n)] = (mapper, sub, ram);
        }
        // Nintendo
        Add(0, "NROM,NROM-128,NROM-256,RROM,RROM-128,HROM,SROM,STROM,FAMILYBASIC,NROM-NAMCOT,BANDAI-NROM-128,BANDAI-NROM-256,TENGEN-800003,HVC-NROM-256");
        Add(1, "SAROM,SBROM,SCROM,SEROM,SFROM,SGROM,SHROM,SH1ROM,SJROM,SKROM,SLROM,SL1ROM,SL2ROM,SL3ROM,SLRROM,SL1ROM,SMROM,SNROM,SUROM,MMC1,SC1ROM,SIROM,SUROM");
        Add(1, "SOROM", 0, 0x4000);
        Add(1, "SXROM", 0, 0x8000);
        Add(2, "UNROM,UOROM,UN2ROM,UNROM-512");
        Add(94, "UN1ROM");
        Add(180, "UNROM+74HC08,HVC-UNROM+74HC08");
        Add(3, "CNROM");
        Add(13, "CPROM");
        Add(4, "NTBROM,TBROM,TEROM,TFROM,TGROM,TKROM,TL1ROM,TL2ROM,TLROM,TNROM,TR1ROM,TSROM,TVROM,TXROM,TKEPROM,MMC3,ACCLAIM-MC-ACC,TLROM-NEC,TKROM-NEC");
        Add(118, "TKSROM,TLSROM,TXSROM");
        Add(119, "TQROM");
        Add(7, "ANROM,AMROM,AN1ROM,AOROM,ACCLAIM-AOROM");
        Add(34, "BNROM", 2);
        Add(34, "AVE-NINA-01,NINA-01,NINA-001", 1);
        Add(79, "AVE-NINA-02,AVE-NINA-03,AVE-NINA-06,NINA-03,NINA-06,NINA-02,AVE-MB-91");
        Add(9, "PNROM,PEEOROM,MMC2");
        Add(10, "FJROM,FKROM,MMC4");
        Add(5, "EKROM,ELROM,ETROM,EWROM,MMC5");
        Add(66, "GNROM,MHROM,GXROM,BANDAI-GNROM");
        Add(206, "DEROM,DE1ROM,DRROM,DEBROM,NAMCOT-3401,NAMCOT-3405,NAMCOT-3406,NAMCOT-3407,NAMCOT-3413,NAMCOT-3414,NAMCOT-3415,NAMCOT-3416,NAMCOT-3417,NAMCOT-3425,NAMCOT-3433,NAMCOT-3451");
        Add(88, "NAMCOT-3443,NAMCOT-3433");
        Add(76, "NAMCOT-3446");
        Add(154, "NAMCOT-3453");
        Add(95, "NAMCOT-3425");
        Add(19, "NAMCOT-163");
        Add(210, "NAMCOT-175", 1);
        Add(210, "NAMCOT-340", 2);
        Add(69, "JLROM,JSROM,BTR,SUNSOFT-5B,SUNSOFT-FME-7,FME-7");
        Add(37, "ZZ,NES-ZZ");
        Add(47, "QJ,NES-QJ");
        Add(105, "EVENT,NES-EVENT");
        Add(64, "TENGEN-800032,TENGEN-800002,RAMBO1,RAMBO-1");
        // Konami
        Add(75, "KONAMI-VRC-1,VRC1,VRC-1");
        Add(23, "KONAMI-VRC-2,VRC2,VRC-2");
        Add(25, "KONAMI-VRC-4,VRC4,VRC-4");
        Add(73, "KONAMI-VRC-3,VRC3,VRC-3");
        Add(24, "KONAMI-VRC-6,VRC6,VRC-6");
        Add(85, "KONAMI-VRC-7,VRC7,VRC-7");
        // Taito / Irem / Jaleco / Bandai / Sunsoft / Capcom / Camerica / Color Dreams
        Add(33, "TAITO-TC0190FMC,TC0190FMC,TC0190");
        Add(48, "TAITO-TC0190FMC+PAL16R4,TC0190FMC+PAL16R4,TC0350FMR");
        Add(80, "TAITO-X1-005,X1-005");
        Add(82, "TAITO-X1-017,X1-017");
        Add(32, "IREM-G101,G101");
        Add(65, "IREM-H3001,H3001");
        Add(78, "IREM-HOLYDIVER,JALECO-JF-16", 3);
        Add(97, "IREM-TAM-S1,TAM-S1");
        Add(86, "JALECO-JF-13,JF-13");
        Add(72, "JALECO-JF-17,JF-17");
        Add(92, "JALECO-JF-19,JF-19");
        Add(140, "JALECO-JF-11,JALECO-JF-14,JF-11,JF-14");
        Add(87, "JALECO-JF-05,JALECO-JF-06,JALECO-JF-07,JALECO-JF-08,JALECO-JF-09,JALECO-JF-10");
        Add(16, "BANDAI-FCG-1,BANDAI-FCG-2,BANDAI-LZ93D50,BANDAI-LZ93D50+24C02,LZ93D50+24C02,FCG-1,FCG-2");
        Add(159, "BANDAI-LZ93D50+24C01,LZ93D50+24C01");
        Add(70, "BANDAI-74*161/161/32");
        Add(184, "SUNSOFT-1");
        Add(93, "SUNSOFT-2");
        Add(67, "SUNSOFT-3");
        Add(68, "SUNSOFT-4");
        Add(71, "CAMERICA-BF9093,CAMERICA-BF9096,CAMERICA-ALGN,BF9093,BF9096");
        Add(71, "CAMERICA-BF9097,BF9097", 1);
        Add(11, "COLORDREAMS-74*377,74*377");
        Add(144, "AGCI-50282");
        Add(148, "SA-0037,SACHEN-SA-0037");
        Add(133, "SA-72008");
        Add(146, "SA-0161M");
        Add(113, "HES-NTD-8");
        Add(41, "CALTRON6IN1,BMC-CALTRON6IN1");
        Add(46, "RUMBLESTATION15IN1,BMC-RUMBLESTATION15IN1");
        Add(228, "ACTION52,BMC-ACTION52");
        Add(229, "31IN1,BMC-31IN1");
        Add(230, "22GAMES,BMC-22GAMES");
        Add(226, "76IN1,SUPER42IN1,BMC-76IN1,BMC-SUPER42IN1");
        Add(200, "36IN1,BMC-36IN1");
        Add(201, "NOVELDIAMOND9999999IN1,BMC-NOVELDIAMOND9999999IN1");
        Add(202, "150IN1,BMC-150IN1");
        Add(203, "35IN1,BMC-35IN1");
        Add(212, "SUPERHIK300IN1,BMC-SUPERHIK300IN1");
        Add(213, "9999999IN1,BMC-9999999IN1");
        Add(235, "GOLDENGAME150IN1,BMC-GOLDENGAME150IN1");
        Add(45, "SUPERHIK8IN1,BMC-SUPERHIK8IN1,HIK8IN1");
        return t;
    }

    static readonly string[] Prefixes = { "NES-", "HVC-", "UNL-", "BTL-", "BMC-", "UNIF-", "AVE-", "SUNSOFT-", "KONAMI-" };

    /// <summary>Upper-case and strip everything except letters, digits and "+*/".</summary>
    static string Norm(string s)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char ch in s.ToUpperInvariant()) if (char.IsLetterOrDigit(ch) || ch is '+' or '*' or '/') sb.Append(ch);
        return sb.ToString();
    }

    /// <summary>Looks a MAPR board name up, trying it with and without the standard NES-/HVC-/UNL-/BTL-/BMC- prefixes.</summary>
    public static bool TryMapBoard(string board, out int mapper, out int sub, out int ram)
    {
        board = board.Trim().TrimEnd('\0').ToUpperInvariant();
        var cands = new List<string> { board };
        foreach (var p in new[] { "NES-", "HVC-", "UNL-", "BTL-", "BMC-", "UNIF-" })
            if (board.StartsWith(p, StringComparison.Ordinal)) { cands.Add(board[p.Length..]); break; }
        // "HVC-" boards listed for NES-: also try the other prefix removed twice (e.g. "BMC-HVC-...")
        foreach (var c in cands.ToArray())
            foreach (var p in Prefixes)
                if (c.StartsWith(p, StringComparison.Ordinal)) cands.Add(c[p.Length..]);
        foreach (var c in cands)
            if (Boards.TryGetValue(Norm(c), out var v)) { (mapper, sub, ram) = v; return true; }
        mapper = sub = ram = 0;
        return false;
    }

    public static Cartridge Parse(Nes nes, byte[] data)
    {
        if (!HasHeader(data)) throw new InvalidDataException("Not a UNIF file");
        string board = "";
        int mirr = -1; bool battery = false; int tv = 0;
        var prg = new byte[16][]; var chr = new byte[16][];
        int pos = 32;
        while (pos + 8 <= data.Length)
        {
            string id = System.Text.Encoding.ASCII.GetString(data, pos, 4);
            uint len = BitConverter.ToUInt32(data, pos + 4);
            pos += 8;
            int n = (int)Math.Min(len, (uint)(data.Length - pos));
            var span = data.AsSpan(pos, n);
            if (id == "MAPR") { int z = span.IndexOf((byte)0); board = System.Text.Encoding.ASCII.GetString(z >= 0 ? span[..z] : span); }
            else if (id == "MIRR" && n >= 1) mirr = span[0];
            else if (id == "BATR" && n >= 1) battery = span[0] != 0;
            else if (id == "TVCI" && n >= 1) tv = span[0];
            else if ((id.StartsWith("PRG", StringComparison.Ordinal) || id.StartsWith("CHR", StringComparison.Ordinal)) && Uri.IsHexDigit(id[3]))
                (id[0] == 'P' ? prg : chr)[Convert.ToInt32(id[3].ToString(), 16)] = span.ToArray();
            // CTRL, NAME, READ, DINF, WRTR, PCK*, CCK*, VROR: not needed
            pos += n;
        }
        if (board.Length == 0) throw new InvalidDataException("UNIF file has no MAPR (board name) chunk");
        if (!TryMapBoard(board, out int mapper, out int sub, out int ram))
            throw new NotSupportedException($"UNIF board \"{board}\" is not supported");

        var prgAll = new MemoryStream(); foreach (var p in prg) if (p != null) prgAll.Write(p);
        var chrAll = new MemoryStream(); foreach (var p in chr) if (p != null) chrAll.Write(p);
        if (prgAll.Length == 0) throw new InvalidDataException("UNIF file has no PRG data");

        var c = new Cartridge
        {
            MapperNumber = mapper, SubMapper = sub, HasBattery = battery,
            Prg = prgAll.ToArray(),
            Mirroring = mirr switch
            {
                0 => MirrorMode.Horizontal, 1 => MirrorMode.Vertical, 2 => MirrorMode.SingleScreenA, 3 => MirrorMode.SingleScreenB,
                4 => MirrorMode.FourScreen, _ => MirrorMode.Vertical,
            },
            Region = tv == 1 ? Region.Pal : Region.Ntsc,
        };
        if (ram > 0) c.PrgRamSize = ram;
        if (chrAll.Length == 0) { c.ChrIsRam = true; c.Chr = new byte[0x2000]; }
        else c.Chr = chrAll.ToArray();
        var all = new byte[c.Prg.Length + c.Chr.Length];
        Array.Copy(c.Prg, all, c.Prg.Length);
        if (!c.ChrIsRam) Array.Copy(c.Chr, 0, all, c.Prg.Length, c.Chr.Length);
        c.Crc = Cartridge.Crc32Of(c.ChrIsRam ? all.AsSpan(0, c.Prg.Length) : all);
        c.Mapper = Mapper.Create(nes, c);
        return c;
    }
}
