using System.Buffers.Binary;
using MdCore;
using NesCore.MemoryCards;
using NesCore.Systems;
using NesEmu;
using Ps1Core;

/// <summary>
/// cardtest: the memory card manager's shared code (NesCore/MemoryCards). PlayStation cards built by hand from psx-spx's
/// "Memory Card Data Format" (the directory, linked blocks, Shift-JIS titles, icons) are parsed; copy, move, delete, undelete and
/// format are checked by a validator written here from the same description (checksums, states, links); .mcs, .gme and raw cards
/// go round; damage is reported. The Sega CD backup RAM (BeamRacer's layout, checked against MdCore's layout test, and Sega's
/// empty layout), the PC Engine's HUBM RAM and the Saturn's backup memory are parsed, copied and formatted. The PlayStation's shared
/// cards are what the core gets when the setting says so (a desktop host on a synthetic BIOS and disc), and the running game's
/// memory is read-only in the manager while the game runs (a Sega CD game on the built-in BIOS). <c>--real &lt;dir&gt;</c> lists the
/// cards of a folder (read only: titles and block counts, never bytes).
/// </summary>
static class CardTest
{
    static int _fail;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what);
        if (!ok) _fail++;
    }

    /// <summary>Runs one group of checks; an exception in it is a failure of the group, and the next group still runs.</summary>
    static void Group(string name, Action checks)
    {
        try { checks(); }
        catch (Exception ex) { Check(false, $"{name}: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}"); }
    }

    public static int Run(string[] args)
    {
        _fail = 0;
        string? real = null;
        for (int i = 1; i < args.Length; i++) if (args[i] == "--real" && i + 1 < args.Length) real = args[++i];
        string work = Path.Combine(Path.GetTempPath(), $"cardtest-{Environment.ProcessId}");
        Directory.CreateDirectory(work);
        try
        {
            Group("ps1 parse", Ps1Parse);
            Group("ps1 edits", Ps1Edits);
            Group("ps1 files", Ps1Files);
            Group("ps1 damage", Ps1Damage);
            Group("segacd", SegaCd);
            Group("pce", Pce);
            Group("saturn", Saturn);
            Group("manager", () => Manager(work));
            Group("shared cards", () => SharedCardsInCore(work));
            Group("running game", () => RunningGameRule(work));
            if (real != null) Group("real cards", () => RealCards(real));
        }
        finally
        {
            try { Directory.Delete(work, true); }
            catch (IOException) { } // best effort: a file still held open is left in the temp folder
        }
        Console.WriteLine(_fail == 0 ? "cardtest: all passed" : $"cardtest: {_fail} check(s) FAILED");
        return _fail == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- a PlayStation card by hand (psx-spx)

    const int Frame = 128, Block = 8192;

    static byte Xor(byte[] c, int frame)
    {
        byte x = 0;
        for (int i = 0; i < 127; i++) x ^= c[frame * Frame + i];
        return x;
    }

    static void Seal(byte[] c, int frame) => c[frame * Frame + 127] = Xor(c, frame);

    /// <summary>An empty card: "MC" and its checksum, fifteen free entries (A0h, next FFFFh), the broken sector list empty.</summary>
    static byte[] EmptyCard()
    {
        var c = new byte[Block * 16];
        c[0] = (byte)'M'; c[1] = (byte)'C'; Seal(c, 0);
        for (int b = 1; b <= 15; b++) { c[b * Frame] = 0xA0; c[b * Frame + 8] = 0xFF; c[b * Frame + 9] = 0xFF; Seal(c, b); }
        for (int f = 16; f <= 35; f++) { c.AsSpan(f * Frame, 4).Fill(0xFF); c[f * Frame + 8] = c[f * Frame + 9] = 0xFF; Seal(c, f); }
        c.AsSpan(0, Frame).CopyTo(c.AsSpan(63 * Frame));
        return c;
    }

    /// <summary>Writes a save over the given blocks: the directory entries linked in order, the title frame, the icon frames.</summary>
    static void PutSave(byte[] c, int[] blocks, string name, byte[] sjisTitle, int iconFrames, byte fill, bool deleted = false)
    {
        for (int i = 0; i < blocks.Length; i++)
        {
            int d = blocks[i] * Frame;
            c.AsSpan(d, Frame).Clear();
            byte st = (byte)(i == 0 ? 0x51 : i == blocks.Length - 1 ? 0x53 : 0x52);
            c[d] = deleted ? (byte)(st + 0x50) : st;
            if (i == 0)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(c.AsSpan(d + 4), (uint)(blocks.Length * Block));
                System.Text.Encoding.ASCII.GetBytes(name).CopyTo(c, d + 0x0A);
            }
            BinaryPrimitives.WriteUInt16LittleEndian(c.AsSpan(d + 8), i == blocks.Length - 1 ? (ushort)0xFFFF : (ushort)(blocks[i + 1] - 1));
            Seal(c, blocks[i]);
            c.AsSpan(blocks[i] * Block, Block).Fill((byte)(fill + i));
        }
        int t = blocks[0] * Block;
        c.AsSpan(t, Frame * 4).Clear();
        c[t] = (byte)'S'; c[t + 1] = (byte)'C'; c[t + 2] = (byte)(0x10 + iconFrames); c[t + 3] = 1;
        sjisTitle.CopyTo(c, t + 4);
        BinaryPrimitives.WriteUInt16LittleEndian(c.AsSpan(t + 0x60 + 2), 0x001F); // colour 1: red
        BinaryPrimitives.WriteUInt16LittleEndian(c.AsSpan(t + 0x60 + 4), 0x7C00); // colour 2: blue
        for (int f = 1; f <= iconFrames; f++) c[t + f * Frame] = (byte)(0x21 + f - 1); // pixel 0 colour 1, pixel 1 colour 2 (frame 1)
    }

    /// <summary>"ＴＥＳＴ　１" in Shift-JIS (full-width letters, an ideographic space, a full-width digit).</summary>
    static readonly byte[] SjisTest = [0x82, 0x73, 0x82, 0x64, 0x82, 0x72, 0x82, 0x73, 0x81, 0x40, 0x82, 0x50];

    static byte[] HandCard()
    {
        var c = EmptyCard();
        PutSave(c, [1], "BASLUS-00001TESTA", SjisTest, 1, 0x10);
        PutSave(c, [3, 7, 5], "BESLES-12345LONG", "Long save"u8.ToArray(), 3, 0x20); // linked out of order
        PutSave(c, [9], "BISLPS-99999GONE", "Gone"u8.ToArray(), 2, 0x30, deleted: true);
        return c;
    }

    /// <summary>The card checked by psx-spx's rules, written here apart from the class: every directory frame's checksum, the
    /// states, the links from each first block to a last one, the sizes, no block in two saves, no middle or last block unreached.</summary>
    static List<string> Validate(byte[] c)
    {
        var p = new List<string>();
        if (c[0] != 'M' || c[1] != 'C') p.Add("header");
        for (int f = 0; f <= 35; f++) if (Xor(c, f) != c[f * Frame + 127]) p.Add("checksum " + f);
        var owner = new int[16];
        for (int b = 1; b <= 15; b++)
        {
            byte st = c[b * Frame];
            if (st is not (0x51 or 0x52 or 0x53 or 0xA0 or 0xA1 or 0xA2 or 0xA3)) p.Add("state " + b);
            if (st != 0x51) continue;
            int n = 1, at = b;
            owner[b] = b;
            while (true)
            {
                int next = BinaryPrimitives.ReadUInt16LittleEndian(c.AsSpan(at * Frame + 8));
                if (next == 0xFFFF) { if (n > 1 && c[at * Frame] != 0x53) p.Add("end " + at); break; }
                if (next > 14) { p.Add("link " + at); break; }
                at = next + 1;
                if (owner[at] != 0) { p.Add("shared " + at); break; }
                owner[at] = b;
                if (c[at * Frame] is not (0x52 or 0x53)) p.Add("chain state " + at);
                n++;
            }
            if (BinaryPrimitives.ReadUInt32LittleEndian(c.AsSpan(b * Frame + 4)) != n * Block) p.Add("size " + b);
        }
        for (int b = 1; b <= 15; b++) if (c[b * Frame] is 0x52 or 0x53 && owner[b] == 0) p.Add("orphan " + b);
        return p;
    }

    static void Ps1Parse()
    {
        var card = new Ps1MemoryCard(HandCard());
        var e = card.Entries;
        var a = e.FirstOrDefault(x => x.Name == "BASLUS-00001TESTA");
        var l = e.FirstOrDefault(x => x.Name == "BESLES-12345LONG");
        var g = e.FirstOrDefault(x => x.Name == "BISLPS-99999GONE");
        Check(e.Count == 3 && a != null && l != null && g != null, $"ps1: the hand-built card lists 3 saves, the deleted one too ({e.Count})");
        Check(a?.Title == "TEST 1" && a.Product == "SLUS-00001" && a.Blocks == 1 && a.Detail.StartsWith("America", StringComparison.Ordinal),
            $"ps1: the Shift-JIS title decodes, full-width shown as ASCII; product code and region from the name ({a?.Title}, {a?.Product}, {a?.Detail})");
        Check(l?.Blocks == 3 && l.Id == 3 && l.Detail.StartsWith("Europe", StringComparison.Ordinal), $"ps1: a save linked 3 -> 7 -> 5 is one save of 3 blocks ({l?.Blocks})");
        Check(a?.Icon.Count == 1 && l?.Icon.Count == 3 && g?.Icon.Count == 2, $"ps1: the icon frame counts from the title frame (1, 3, 2: {a?.Icon.Count}, {l?.Icon.Count}, {g?.Icon.Count})");
        Check(a != null && a.Icon[0][0] == 0xFFFF0000 && a.Icon[0][1] == 0xFF0000FF && a.Icon[0][2] == 0,
            $"ps1: icon pixels: the low nibble on the left, the CLUT's 5-bit colours, colour 0000h transparent ({a?.Icon[0][0]:X8} {a?.Icon[0][1]:X8} {a?.Icon[0][2]:X8})");
        // frame f's first byte is 20h + f: frame 3 shows colour 3 (0000h: transparent) then colour 2 (blue), unlike frames 1 and 2
        Check(l != null && l.Icon[2][0] == 0 && l.Icon[2][1] == 0xFF0000FF && l.Icon[1][0] == 0xFF0000FF, "ps1: the third icon frame is read from frame 3 of the first block");
        Check(g?.Deleted == true && g.CanUndelete, "ps1: a deleted save is listed as deleted and can be brought back");
        Check(card.FreeUnits == 11 && card.TotalUnits == 15, $"ps1: free blocks count the free and the deleted ones (11 of 15: {card.FreeUnits})");
        Check(card.Check().Count == 0 && Validate(card.Image).Count == 0, "ps1: the hand-built card checks out");
    }

    static void Ps1Edits()
    {
        var src = new Ps1MemoryCard(HandCard());
        var dst = Ps1MemoryCard.Blank();
        Check(Validate(dst.Image).Count == 0 && dst.Image.AsSpan(0, Frame).SequenceEqual(EmptyCard().AsSpan(0, Frame)) && dst.Image.AsSpan(63 * Frame, Frame).SequenceEqual(dst.Image.AsSpan(0, Frame)),
            "ps1: a format writes the header, its checksum and the write test frame as psx-spx describes");
        var save = src.Extract(3);
        dst.Add(save);
        var copied = dst.Entries.Single();
        bool same = Enumerable.Range(0, 3).All(i => dst.Image.AsSpan((1 + i) * Block, Block).SequenceEqual(src.Image.AsSpan(new[] { 3, 7, 5 }[i] * Block, Block)));
        Check(copied.Name == "BESLES-12345LONG" && copied.Blocks == 3 && same && Validate(dst.Image).Count == 0,
            $"ps1: a 3-block save copied to a blank card takes blocks 1-3 in order, its data intact, the directory valid ({string.Join(",", Validate(dst.Image))})");
        bool dup = Throws(() => dst.Add(save));
        Check(dup && dst.Entries.Count == 1, "ps1: the same save again is refused (a name is unique on a card)");
        dst.Delete(1);
        var gone = dst.Entries.Single();
        Check(gone.Deleted && gone.CanUndelete && dst.FreeUnits == 15 && Validate(dst.Image).Count == 0 && dst.Image[Frame] == 0xA1 && dst.Image[2 * Frame] == 0xA2 && dst.Image[3 * Frame] == 0xA3,
            "ps1: delete marks the blocks A1h-A3h, keeps the links, the checksums are right");
        dst.Undelete(1);
        Check(!dst.Entries.Single().Deleted && dst.FreeUnits == 12 && Validate(dst.Image).Count == 0, "ps1: undelete brings the save back with valid frames");
        dst.Delete(1);
        // a new save takes the free blocks first: the deleted one stays whole while there is room elsewhere
        dst.Add(src.Extract(1));
        Check(dst.Entries.First(x => x.Deleted).CanUndelete && dst.Entries.First(x => !x.Deleted).Id == 4,
            "ps1: a new save takes free blocks before deleted ones, so the deleted save can still come back");
        var full = Ps1MemoryCard.Blank();
        for (int i = 0; i < 5; i++)
        {
            var s = src.Extract(3);
            var renamed = (byte[])s.Data.Clone();
            renamed[0x0A + 15] = (byte)('0' + i);
            full.Add(new BackupPayload { Family = "ps1", Name = s.Name + i, Data = renamed });
        }
        bool noRoom = Throws(() => full.Add(src.Extract(1)));
        Check(full.FreeUnits == 0 && noRoom && Validate(full.Image).Count == 0, "ps1: five 3-block saves fill a card; a sixth save is refused for room");
        // a deleted save whose first block was used again is gone; one whose middle block was used cannot come back
        full.Delete(1);
        full.Add(src.Extract(1));
        Check(!full.Entries.Any(x => x.Deleted) && full.Check().Count == 0 && Validate(full.Image).Count == 0,
            "ps1: a save written over a deleted save's first block leaves no deleted entry, the card still valid");
        var reuse = new Ps1MemoryCard(HandCard());
        reuse.Delete(3);
        var img = reuse.Image;
        PutSave(img, [7], "BASLUS-00002REUSE", "Re"u8.ToArray(), 1, 0x40); // block 7 was the deleted save's middle block
        reuse = new Ps1MemoryCard(img);
        var old = reuse.Entries.FirstOrDefault(x => x.Deleted && x.Id == 3);
        Check(old is { CanUndelete: false } && Throws(() => reuse.Undelete(3)), "ps1: a deleted save whose blocks were reused cannot be undeleted");
        var shared = EmptyCard();
        PutSave(shared, [3, 7], "BASLUS-00003OLDER", "Old"u8.ToArray(), 1, 0x50, deleted: true);
        PutSave(shared, [6, 7], "BASLUS-00004NEWER", "New"u8.ToArray(), 1, 0x60, deleted: true); // the newer save wrote over block 7
        var both = new Ps1MemoryCard(shared);
        Check(both.Entries.Count(x => x.Deleted) == 2 && both.Entries.All(x => !x.CanUndelete) && Throws(() => both.Undelete(3)),
            "ps1: two deleted saves that share a block cannot be undeleted (the block holds the newer one's data)");
        // move through the manager is covered in Manager(); format
        full.Format();
        Check(full.Entries.Count == 0 && full.FreeUnits == 15 && Validate(full.Image).Count == 0, "ps1: format empties the card, valid frames");
        bool wrong = Throws(() => full.Add(new BackupPayload { Family = "pce", Name = "x", Data = new byte[16] }));
        Check(wrong, "ps1: a save of another console is refused");
    }

    static bool Throws(Action a)
    {
        try { a(); return false; }
        catch (InvalidOperationException) { return true; }
        catch (InvalidDataException) { return true; }
    }

    static void Ps1Files()
    {
        var src = new Ps1MemoryCard(HandCard());
        var mcs = src.ExportMcs(3);
        Check(mcs.Length == Frame + 3 * Block && mcs[0] == 0x51 && mcs[8] == 0xFF && mcs[9] == 0xFF && Xor(mcs, 0) == mcs[127],
            "ps1: .mcs export: the save's directory frame (a single first block, its checksum) and its 3 blocks");
        var dst = Ps1MemoryCard.Blank();
        dst.Add(Ps1MemoryCard.ReadMcs(mcs));
        Check(dst.ExportMcs(dst.Entries.Single().Id).AsSpan().SequenceEqual(mcs), "ps1: .mcs import and export again give the same file");
        Check(Throws(() => Ps1MemoryCard.ReadMcs(mcs.AsSpan(0, mcs.Length - 1))) && Throws(() => Ps1MemoryCard.ReadMcs(new byte[Frame + Block])),
            "ps1: a .mcs of the wrong size or with no save in its frame is refused");
        var gme = src.ToGme();
        Check(gme.AsSpan(0, 11).SequenceEqual("123-456-STD"u8) && gme.Length == 0xF40 + Block * 16 && gme[0x15] == 'M' && gme[0x15 + 3] == 0x51 && gme[0x25 + 3] == 6
            && Ps1MemoryCard.ReadCardFile(gme, "a.gme").AsSpan().SequenceEqual(src.Image),
            "ps1: .gme export (header with the directory's states and links) and import round trip");
        Check(Ps1MemoryCard.ReadCardFile(src.Image, "a.mcr").AsSpan().SequenceEqual(src.Image) && Ps1MemoryCard.ReadCardFile(src.Image, "a.mcd").Length == Block * 16,
            "ps1: raw .mcr / .mcd cards read as they are");
        var mem = new byte[64 + Block * 16];
        "VgsM"u8.CopyTo(mem);
        src.Image.CopyTo(mem, 64);
        Check(Ps1MemoryCard.ReadCardFile(mem, "a.mem").AsSpan().SequenceEqual(src.Image), "ps1: a Connectix .mem card is read past its 64-byte header");
        Check(Throws(() => Ps1MemoryCard.ReadCardFile(src.Image, "a.psv")) && Throws(() => Ps1MemoryCard.ReadCardFile(new byte[1000], "a.mcr")),
            "ps1: PSV is refused as not supported; a file of another size is refused");
    }

    static void Ps1Damage()
    {
        static List<string> Problems(Action<byte[]> damage)
        {
            var c = HandCard();
            damage(c);
            return [.. new Ps1MemoryCard(c).Check()];
        }
        var sum = Problems(c => c[3 * Frame + 127] ^= 1);
        Check(sum.Any(s => s.Contains("Block 3", StringComparison.Ordinal) && s.Contains("checksum", StringComparison.Ordinal)), $"ps1 damage: a wrong directory checksum is named ({string.Join(" | ", sum)})");
        var head = Problems(c => c[127] ^= 1);
        Check(head.Any(s => s.Contains("header", StringComparison.Ordinal)), "ps1 damage: a wrong header checksum is named");
        var link = Problems(c => { c[7 * Frame + 8] = 0x30; Seal(c, 7); });
        Check(link.Any(s => s.Contains("chain", StringComparison.Ordinal)) && link.Any(s => s.Contains("no save leads", StringComparison.Ordinal)),
            $"ps1 damage: a link out of range breaks the chain, and its last block is reported unreached ({string.Join(" | ", link)})");
        var size = Problems(c => { c[3 * Frame + 5] = 0x40; Seal(c, 3); });
        Check(size.Any(s => s.Contains("size says", StringComparison.Ordinal)), "ps1 damage: a size that does not match the blocks is named");
        var cross = Problems(c => { c[1 * Frame + 8] = 6; c[1 * Frame + 9] = 0; c[1 * Frame] = 0x51; Seal(c, 1); BinaryPrimitives.WriteUInt32LittleEndian(c.AsSpan(Frame + 4), 2 * Block); Seal(c, 1); });
        Check(cross.Any(s => s.Contains("two saves", StringComparison.Ordinal)), $"ps1 damage: a block in two saves is named ({string.Join(" | ", cross)})");
        var state = Problems(c => { c[11 * Frame] = 0x77; Seal(c, 11); });
        Check(state.Any(s => s.Contains("unknown allocation state", StringComparison.Ordinal)), "ps1 damage: an unknown allocation state is named");
        var broken = Problems(c => { BinaryPrimitives.WriteUInt32LittleEndian(c.AsSpan(16 * Frame), 300); Seal(c, 16); });
        Check(broken.Any(s => s.Contains("sector 300", StringComparison.Ordinal)), "ps1 damage: a sector in the broken sector list is reported");
        var blank = new Ps1MemoryCard(new byte[Block * 16]);
        Check(!blank.Formatted && blank.Check().Single().StartsWith("Not formatted", StringComparison.Ordinal) && blank.Entries.Count == 0, "ps1 damage: an empty file is not formatted");
    }

    // ---------------------------------------------------------------- Sega CD

    /// <summary>An 8 KB RAM in BeamRacer's layout (docs/cleanroom/SEGACD.md) with two files, written here byte by byte.</summary>
    static byte[] SegaHand()
    {
        var r = new byte[0x2000];
        "BEAMRACER-BRAM02"u8.CopyTo(r.AsSpan(127 * 64));
        r[127 * 64 + 16] = 2;
        void Entry(int i, string name, bool prot, int start, int n)
        {
            int e = (126 - i / 4) * 64 + i % 4 * 16;
            System.Text.Encoding.ASCII.GetBytes(name).CopyTo(r, e);
            r[e + 11] = (byte)(prot ? 0xFF : 0);
            r[e + 12] = (byte)(start >> 8); r[e + 13] = (byte)start; r[e + 14] = (byte)(n >> 8); r[e + 15] = (byte)n;
            r.AsSpan(start * 64, n * 64).Fill((byte)(0x40 + i));
        }
        Entry(0, "SONICCD____", false, 0, 3);
        Entry(1, "LUNAR_SAVE1", true, 3, 2);
        return r;
    }

    static void SegaCd()
    {
        var ram = new SegaCdBackupRam(SegaHand(), false);
        Check(ram.BeamRacerLayout && ram.Entries.Count == 2 && ram.Entries[0].Name == "SONICCD____" && ram.Entries[0].Blocks == 3 && ram.Entries[1].Detail.Contains("protected", StringComparison.Ordinal)
            && ram.FreeUnits == 120 && ram.TotalUnits == 125 && ram.Check().Count == 0,
            $"segacd: BeamRacer's layout lists the files with their blocks and mode; 120 of 125 blocks free ({ram.FreeUnits})");
        var cart = new SegaCdBackupRam(new byte[0x10000], true);
        cart.Format();
        Check(cart.TotalUnits == 1024 - 3 && cart.FreeUnits == 1021, $"segacd: a 64 KB cartridge formatted in BeamRacer's layout has {cart.FreeUnits} blocks free");
        cart.Add(ram.Extract(1));
        var moved = cart.Entries.Single();
        Check(moved.Name == "LUNAR_SAVE1" && moved.Blocks == 2 && cart.Extract(moved.Id).Data.AsSpan().SequenceEqual(ram.Extract(1).Data) && cart.Check().Count == 0,
            "segacd: a file copied from the internal RAM to the cartridge keeps its data and mode");
        ram.Delete(0);
        Check(ram.Entries.Single().Name == "LUNAR_SAVE1" && ram.FreeUnits == 123, "segacd: delete frees the file's blocks");
        ram.Add(cart.Extract(moved.Id) is var p ? new BackupPayload { Family = p.Family, Name = "COPY_BACK__", Data = p.Data, Protected = p.Protected } : null!);
        var back = ram.Entries.FirstOrDefault(x => x.Name == "COPY_BACK__"); // in the deleted file's directory entry
        Check(ram.Entries.Count == 2 && back != null && back.Id == 0 && ram.FreeUnits == 121 && ram.Check().Count == 0
            && ram.Extract(back.Id).Data.AsSpan().SequenceEqual(cart.Extract(moved.Id).Data)
            && ram.Extract(ram.Entries.First(x => x.Name == "LUNAR_SAVE1").Id).Data.AsSpan().SequenceEqual(cart.Extract(moved.Id).Data) && MegaCd.LayoutOf(ram.Image) == MegaCd.BramLayout.BeamRacer,
            $"segacd: a copy back takes the free directory entry, packed with the files; MdCore reads the result as BeamRacer's layout ({string.Join(", ", ram.Entries.Select(x => x.Name))})");
        // a ninth file takes a third directory block from the top of the data, as the built-in BIOS does
        var many = new SegaCdBackupRam(new byte[0x2000], false);
        many.Format();
        for (int i = 0; i < 9; i++) many.Add(new BackupPayload { Family = "segacd", Name = "FILE" + i, Data = new byte[64] });
        Check(many.Entries.Count == 9 && many.Image[127 * 64 + 16] == 3 && many.FreeUnits == 125 - 1 - 9 && many.Check().Count == 0,
            $"segacd: the ninth file grows the directory to 3 blocks ({many.Image[127 * 64 + 16]}), {many.FreeUnits} blocks free");
        for (int i = 4; i < 9; i++) many.Delete(many.Entries.First(e => e.Name == "FILE" + i).Id);
        Check(many.Image[127 * 64 + 16] == 2 && many.Check().Count == 0, "segacd: deleting files gives an empty directory block back");
        var sega = new SegaCdBackupRam(new byte[0x2000], false);
        sega.FormatSega();
        Check(sega.SegaLayout && !sega.BeamRacerLayout && sega.FreeUnits == 125 && sega.Entries.Count == 0 && MegaCd.LayoutOf(sega.Image) == MegaCd.BramLayout.Sega && sega.Check().Count == 0,
            "segacd: Sega's empty layout: 125 blocks free, MdCore reads it as Sega's");
        Check(Throws(() => sega.Delete(0)) && Throws(() => sega.Add(ram.Extract(ram.Entries[0].Id))) && sega.Summary.Contains("not listed", StringComparison.Ordinal),
            "segacd: in Sega's layout file edits are refused (its directory is not documented), the summary says why");
        sega.Image[0x2000 - 0x30 + 3] = 0x10;
        Check(sega.Check().Any(s => s.Contains("free block count", StringComparison.Ordinal)), "segacd damage: Sega's four free counts that differ are reported");
        var bad = SegaHand();
        bad[126 * 64 + 16 + 15] = 200;
        Check(new SegaCdBackupRam(bad, false).Check().Any(s => s.Contains("past the data", StringComparison.Ordinal)), "segacd damage: a file running past the data area is reported");
        Check(Throws(() => _ = new SegaCdBackupRam(new byte[0x3000], true)), "segacd: a cartridge that is not a power of two is refused");
    }

    // ---------------------------------------------------------------- PC Engine

    static byte[] PceFile(byte id, string name, int dataLen, byte fill)
    {
        var f = new byte[16 + dataLen];
        BinaryPrimitives.WriteUInt16LittleEndian(f, (ushort)f.Length);
        f[4] = 0; f[5] = id;
        System.Text.Encoding.ASCII.GetBytes(name.PadRight(10)).CopyTo(f, 6);
        for (int i = 16; i < f.Length; i++) f[i] = (byte)(fill + i);
        int s = 0;
        for (int i = 4; i < f.Length; i++) s += f[i];
        BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(2), (ushort)-s);
        return f;
    }

    static byte[] PceHand()
    {
        var r = new byte[0x800];
        "HUBM"u8.CopyTo(r);
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(4), 0x8800);
        int at = 0x10;
        foreach (var f in new[] { PceFile(1, "YSBOOK1", 40, 3), PceFile(2, "BOMBERMAN", 100, 9) }) { f.CopyTo(r, at); at += f.Length; }
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(6), (ushort)(0x8000 + at));
        return r;
    }

    static void Pce()
    {
        var ram = new PceBackupRam(PceHand());
        var e = ram.Entries;
        Check(e.Count == 2 && e[0].Title == "YSBOOK1" && e[0].Blocks == 40 && e[1].Title == "BOMBERMAN" && e[1].Blocks == 100 && ram.Check().Count == 0,
            $"pce: HUBM files listed with their sizes and names ({string.Join(", ", e.Select(x => x.Name))})");
        Check(ram.FreeUnits == 0x800 - 0x10 - 56 - 116 - 18, $"pce: free bytes as BM_FREE counts them ({ram.FreeUnits})");
        var other = new PceBackupRam(new byte[0x800]);
        other.Format();
        other.Add(ram.Extract(e[1].Id));
        Check(other.Entries.Single().Title == "BOMBERMAN" && other.Check().Count == 0 && other.Image.AsSpan(0x10, 116).SequenceEqual(ram.Image.AsSpan(0x10 + 56, 116)),
            "pce: a file copied to a formatted RAM goes at its start with its header and checksum");
        Check(Throws(() => other.Add(ram.Extract(e[1].Id))), "pce: the same name again is refused");
        ram.Delete(e[0].Id);
        Check(ram.Entries.Single().Title == "BOMBERMAN" && ram.Entries.Single().Id == 0x10 && ram.Check().Count == 0 && BinaryPrimitives.ReadUInt16LittleEndian(ram.Image.AsSpan(6)) == 0x8010 + 116,
            "pce: delete moves the next files down and the free pointer back");
        var bad = PceHand();
        bad[0x10 + 20] ^= 0x55;
        Check(new PceBackupRam(bad).Check().Any(s => s.Contains("checksum", StringComparison.Ordinal)), "pce damage: a file whose bytes do not match its checksum is named");
        var big = PceHand();
        BinaryPrimitives.WriteUInt16LittleEndian(big.AsSpan(0x10), 0x900);
        Check(new PceBackupRam(big).Check().Any(s => s.Contains("runs past", StringComparison.Ordinal)), "pce damage: a size past the used space is named");
        Check(Throws(() => new PceBackupRam(big).Delete(0x10)), "pce: edits are refused on a damaged file list");
        var fill = new PceBackupRam(new byte[0x800]);
        fill.Format();
        Check(Throws(() => fill.Add(new BackupPayload { Family = "pce", Name = "big", Data = PceFile(5, "HUGE", 0x800 - 0x10 - 16 - 1, 0) })), "pce: a file larger than the free space is refused");
    }

    // ---------------------------------------------------------------- Saturn

    static void Saturn()
    {
        var m = new byte[32 * 1024];
        for (int i = 0; i < 64; i++) m[i] = "BackUpRam Format"u8[i % 16];
        // a 100-byte save in blocks 2, 5, 3: the list (5, 3, 0) and the data fill the stream from 22h of block 2
        int[] blocks = [2, 5, 3];
        var data = Enumerable.Range(0, 100).Select(i => (byte)(i * 3 + 1)).ToArray();
        var stream = new List<byte> { 0, 5, 0, 3, 0, 0 };
        stream.AddRange(data);
        int o = 2 * 64;
        m[o] = 0x80;
        "GAMESAVE_01"u8.CopyTo(m.AsSpan(o + 4));
        "COMMENT"u8.CopyTo(m.AsSpan(o + 0x10));
        m[o + 0x1B] = 0x01; m[o + 0x1C] = 0x00; m[o + 0x1D] = 0x00; // 65536 minutes after 1980-01-01
        BinaryPrimitives.WriteUInt32BigEndian(m.AsSpan(o + 0x1E), 100);
        int bi = 0, pos = 0x22;
        foreach (byte b in stream) { if (pos >= 64) { bi++; pos = 4; } m[blocks[bi] * 64 + pos++] = b; }
        var mem = new SaturnBackupMemory(m, false);
        var e = mem.Entries.SingleOrDefault();
        Check(e != null && e.Name == "GAMESAVE_01" && e.Title == "COMMENT" && e.Blocks == 3 && e.Detail.Contains("1980-02-15", StringComparison.Ordinal) && mem.Check().Count == 0,
            $"saturn: a save over blocks 2, 5, 3 is read with its name, comment, date and 3 blocks ({e?.Detail})");
        Check(mem.TotalUnits == 510 && mem.FreeUnits == 507 && mem.Extract(2).Data.AsSpan().SequenceEqual(data), $"saturn: 507 of 510 blocks free, the data read back ({mem.FreeUnits})");
        var cart = new SaturnBackupMemory(new byte[512 * 1024], true);
        cart.Format();
        cart.Add(mem.Extract(2));
        var c = cart.Entries.Single();
        Check(c.Name == "GAMESAVE_01" && c.Blocks == 1 && cart.Extract(c.Id).Data.AsSpan().SequenceEqual(data) && cart.FreeUnits == 1021 && cart.Check().Count == 0,
            "saturn: copied to a cartridge (512-byte blocks) it takes one block, the data and comment kept");
        var back = new SaturnBackupMemory(SaturnCore.Saturn.FormattedBackup(), false);
        Check(back.Formatted && back.Entries.Count == 0 && back.FreeUnits == 510, "saturn: SaturnCore's formatted backup RAM is read as formatted and empty");
        var big = new byte[1000];
        back.Add(new BackupPayload { Family = "saturn", Name = "BIG", Data = big });
        Check(back.Entries.Single().Blocks == back.BlocksFor(1000) && back.Extract(back.Entries.Single().Id).Data.Length == 1000 && back.Check().Count == 0,
            $"saturn: a 1000-byte save written and read back ({back.BlocksFor(1000)} blocks)");
        back.Delete(back.Entries.Single().Id);
        Check(back.Entries.Count == 0 && back.FreeUnits == 510, "saturn: delete frees every block of the save");
        var bad = (byte[])m.Clone();
        bad[2 * 64 + 0x22] = 0x7F; // the first list entry (7F05h) out of range
        Check(new SaturnBackupMemory(bad, false).Check().Any(s => s.Contains("block list is broken", StringComparison.Ordinal)), "saturn damage: a block list leaving the memory is reported");
    }

    // ---------------------------------------------------------------- the manager

    sealed class FakeHost(string dir) : ICardManagerHost
    {
        public string SaveDir => dir;
        public ConsoleSystem? RunningSystem { get; set; }
        public string? RunningGame { get; set; }
        public string? RunningSaveFile { get; set; }
        public byte[]? Live;
        public byte[]? RunningSave() => Live;
        public bool Ps1SharedDefault { get; set; }
        public readonly Dictionary<string, string> Choices = [];
        public string Ps1Choice(string game) => Choices.GetValueOrDefault(game, "");
        public void SetPs1Choice(string game, string choice) => Choices[game] = choice;
        public bool SaturnInApps => false;
    }

    static void Manager(string work)
    {
        string dir = Path.Combine(work, "saves");
        Directory.CreateDirectory(dir);
        string a = Path.Combine(dir, "Game A.mcr"), b = Path.Combine(dir, "Game B.mcr");
        File.WriteAllBytes(a, HandCard());
        File.WriteAllBytes(b, Ps1MemoryCard.Blank().Image);
        File.WriteAllBytes(Path.Combine(dir, "Some NES game.sav"), new byte[8192]);
        var host = new FakeHost(dir);
        var m = new MemoryCardManager(host);
        m.Start();
        var src = m.Sources();
        Check(m.System == CardSystem.PlayStation && src.Count == 6 && src[0].Label == "Shared cards: slot 1" && src.Any(s => s.Label == "Game B: slot 2"),
            $"manager: PlayStation sources: the shared cards' two slots, then each game's ({string.Join(", ", src.Select(s => s.Label))})");
        m.Show(m.Left, src.First(s => s.Label == "Game A: slot 1"));
        m.Show(m.Right, src.First(s => s.Label == "Game B: slot 2"));
        var r = m.Copy(m.Left, 3, move: true);
        var bFile = File.ReadAllBytes(b);
        var slot2 = new Ps1MemoryCard(bFile.AsSpan(Ps1MemoryCard.Size).ToArray());
        Check(!r.Error && bFile.Length == 2 * Ps1MemoryCard.Size && slot2.Entries.Single().Name == "BESLES-12345LONG" && Validate(slot2.Image).Count == 0
            && bFile.AsSpan(0, Ps1MemoryCard.Size).SequenceEqual(Ps1MemoryCard.Blank().Image),
            $"manager: a move to slot 2 grows the game's file to both slots and keeps slot 1 as it was ({r.Text})");
        var aCard = new Ps1MemoryCard(File.ReadAllBytes(a));
        Check(aCard.Entries.First(x => x.Name == "BESLES-12345LONG").Deleted && Validate(aCard.Image).Count == 0, "manager: the move deletes the save from the first card, frames valid");
        m.Copy(m.Left, 1, false);
        m.Show(m.Right, m.Left.Source);
        Check(m.Copy(m.Left, 1, false).Error, "manager: a copy to the same card is refused");
        r = m.Format(m.Left);
        Check(!r.Error && new Ps1MemoryCard(File.ReadAllBytes(a)).Entries.Count == 0, "manager: format writes an empty card to the file");
        var exp = m.ExportCard(m.Right, "x.gme", out var gme);
        r = m.ImportCard(m.Left, "x.gme", gme!);
        Check(!exp.Error && !r.Error && File.ReadAllBytes(a).AsSpan(0, Ps1MemoryCard.Size).SequenceEqual(new Ps1MemoryCard(File.ReadAllBytes(a)).Image), "manager: a .gme exported and imported again");
        // the running game: its file is read-only, shown from the live bytes
        host.RunningSystem = ConsoleSystem.PlayStation; host.RunningGame = "Game B"; host.RunningSaveFile = b; host.Live = HandCard();
        m.Start();
        Check(m.Left.Source?.Label == "This game: slot 1" && m.Left.Medium?.Entries.Count == 3 && m.ReadOnlyReason(m.Left) == MemoryCardManager.RunningRefusal,
            "manager: the running game's card comes first, from the console's bytes, read-only");
        var before = File.ReadAllBytes(b);
        var del = m.Delete(m.Left, 1);
        var imp = m.ImportSave(m.Left, "x.mcs", new Ps1MemoryCard(HandCard()).ExportMcs(1));
        Check(del.Error && imp.Error && del.Text == MemoryCardManager.RunningRefusal && File.ReadAllBytes(b).AsSpan().SequenceEqual(before),
            "manager: delete and import on the running game's card are refused, its file unchanged");
        m.Show(m.Right, m.Sources().First(s => s.Label == "Game A: slot 1"));
        m.Format(m.Right);
        var copied = m.Copy(m.Left, 1, false);
        var moved = m.Copy(m.Left, 3, true);
        Check(!copied.Error && moved.Error && moved.Text == MemoryCardManager.RunningRefusal && m.Left.Medium?.Entries.Count == 3,
            $"manager: copying from the running game's card works; moving from it is refused ({copied.Text} / {moved.Text})");
        // the choice of cards for the running game
        Check(m.ChoiceGame == "Game B" && m.SetChoice(2).Text.Contains("shared", StringComparison.Ordinal) && host.Choices["Game B"] == "shared" && m.ChoiceIndex == 2,
            "manager: the running game's card choice is set to the shared cards");
        // Sega CD and PC Engine sources are found by their layout
        File.WriteAllBytes(Path.Combine(dir, "Sonic CD.sav"), [.. SegaHand(), .. new byte[0x10000]]);
        File.WriteAllBytes(Path.Combine(dir, "Ys.sav"), PceHand());
        m.Choose(CardSystem.SegaCd);
        Check(m.Sources().Count == 2 && m.Sources()[1].Kind == BackupKind.SegaCdCartridge && m.Left.Medium?.Entries.Count == 2,
            $"manager: a Sega CD save is found by its layout, with its 64 KB cartridge ({string.Join(", ", m.Sources().Select(s => s.Label))})");
        m.Right.Medium!.Format();
        r = m.Format(m.Right);
        r = m.Copy(m.Left, 0, false);
        var sc = File.ReadAllBytes(Path.Combine(dir, "Sonic CD.sav"));
        Check(!r.Error && new SegaCdBackupRam(sc.AsSpan(0x2000).ToArray(), true).Entries.Single().Name == "SONICCD____" && sc.AsSpan(0, 0x2000).SequenceEqual(SegaHand()),
            "manager: a file copied from the internal RAM to the cartridge, in the same save file");
        m.Choose(CardSystem.PcEngine);
        Check(m.Sources().Count == 1 && m.Left.Medium?.Entries.Count == 2, "manager: a PC Engine save is found by its HUBM header (the NES save is not)");
    }

    // ---------------------------------------------------------------- the shared cards, through a desktop host

    static void SharedCardsInCore(string work)
    {
        Check(Ps1CardChoice.FileFor(Path.Combine("s", "G.mcr"), false, "") == Path.Combine("s", "G.mcr") && Ps1CardChoice.FileFor(Path.Combine("s", "G.mcr"), true, "")
            == Path.Combine("s", Ps1CardChoice.SharedFile) && Ps1CardChoice.FileFor("G.mcr", true, "own") == "G.mcr" && Ps1CardChoice.FileFor(Path.Combine("s", "G.mcr"), false, "shared") == Path.Combine("s", Ps1CardChoice.SharedFile),
            "shared: the default and the per-game choice pick the file");
        string root = Path.Combine(work, "host");
        string? oldTest = Settings.TestDir, oldBios = Ps1BiosFile.Chosen;
        EmulatorHost? host = null;
        try
        {
            Settings.TestDir = root;
            Directory.CreateDirectory(Settings.SaveDir);
            string bios = Path.Combine(root, "counting.bin");
            File.WriteAllBytes(bios, Ps1Test.CountingRom()); // a synthetic BIOS of the tests' own, not Sony's
            Ps1BiosFile.Chosen = bios;
            var exe = new byte[2048];
            "PS-X EXE"u8.CopyTo(exe);
            string iso = Path.Combine(root, "Card Game.iso");
            File.WriteAllBytes(iso, Ps1Test.HashIso("BOOT = cdrom:\\SLUS_123.45;1\r\n", exe));
            string shared = Path.Combine(Settings.SaveDir, Ps1CardChoice.SharedFile);
            var card = HandCard();
            File.WriteAllBytes(shared, card);
            host = new EmulatorHost(new MediaHostileTest.HeadlessPlatform()) { Ps1SharedCardsSetting = true };
            host.LoadRom(iso);
            var inCore = host.Ps1?.GetBatteryRam();
            Check(host.BatteryFile == shared && inCore != null && inCore.AsSpan(0, Ps1MemoryCard.Size).SequenceEqual(card),
                $"shared: with the setting on, the core gets the shared cards at the game's start ({Path.GetFileName(host.BatteryFile)})");
            host.CloseGame();
            host.Ps1SharedCardsSetting = false;
            host.LoadRom(iso);
            inCore = host.Ps1?.GetBatteryRam();
            Check(Path.GetFileName(host.BatteryFile) == "Card Game.mcr" && inCore != null && !inCore.AsSpan(0, Ps1MemoryCard.Size).SequenceEqual(card),
                $"shared: with the setting off, the game's own card ({Path.GetFileName(host.BatteryFile)})");
            host.CloseGame();
            host.Ps1CardChoiceOf = g => g == "Card Game" ? Ps1CardChoice.Shared : "";
            host.LoadRom(iso);
            inCore = host.Ps1?.GetBatteryRam();
            Check(host.BatteryFile == shared && inCore != null && inCore.AsSpan(0, Ps1MemoryCard.Size).SequenceEqual(card), "shared: a game's own choice of the shared cards overrides the setting");
            // the game's writes go to the shared file
            host.Ps1!.Machine.Sio.Cards[Ps1MemoryCard.Size - 1] ^= 0x5A;
            host.CloseGame();
            Check(File.ReadAllBytes(shared)[Ps1MemoryCard.Size - 1] == (card[^1] ^ 0x5A), "shared: what the game changed is written to the shared cards' file");
        }
        finally
        {
            host?.Dispose();
            Settings.TestDir = oldTest;
            Ps1BiosFile.Chosen = oldBios;
        }
    }

    // ---------------------------------------------------------------- the running game's memory, through a desktop host

    static void RunningGameRule(string work)
    {
        string root = Path.Combine(work, "running");
        string? oldTest = Settings.TestDir;
        EmulatorHost? host = null;
        try
        {
            Settings.TestDir = root;
            string disc = Path.Combine(root, "disc");
            Directory.CreateDirectory(disc);
            SegaCdTestDisc.WriteDisc(disc);
            string iso = Path.Combine(disc, "BRTEST.iso");
            Directory.CreateDirectory(Settings.SaveDir);
            string sav = Path.Combine(Settings.SaveDir, "BRTEST.sav");
            File.WriteAllBytes(sav, SegaHand());
            var settings = new Settings();
            host = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
            host.LoadRom(iso);
            var m = new MemoryCardManager(new MemoryCardHost(host, settings));
            m.Start();
            Check(m.System == CardSystem.SegaCd && m.Left.Source?.Label == "This game: internal RAM" && m.Left.Medium?.Entries.Count == 2 && m.ReadOnlyReason(m.Left) != null,
                $"running: a running Sega CD game's backup RAM is shown read-only ({m.Left.Source?.Label})");
            var before = File.ReadAllBytes(sav);
            var r1 = m.Delete(m.Left, 0);
            var r2 = m.Format(m.Left);
            var r3 = m.ImportCard(m.Left, "x.brm", new byte[0x2000]);
            Check(r1.Error && r2.Error && r3.Error && File.ReadAllBytes(sav).AsSpan().SequenceEqual(before) && host.Md.Mcd!.BackupRam.AsSpan().SequenceEqual(SegaHand()),
                "running: delete, format and import are refused; the file and the console's RAM are unchanged");
            host.CloseGame();
            m.Reload(m.Left);
            var r4 = m.Delete(m.Left, 0);
            Check(m.ReadOnlyReason(m.Left) == null && !r4.Error && new SegaCdBackupRam(File.ReadAllBytes(sav).AsSpan(0, 0x2000).ToArray(), false).Entries.Count == 1,
                "running: once the game is closed the same delete is written to its save");
            host.LoadRom(iso);
            Check(host.Md.Mcd!.BackupRam.AsSpan().SequenceEqual(File.ReadAllBytes(sav).AsSpan(0, 0x2000)), "running: the game started again reads the changed save");
        }
        finally
        {
            host?.Dispose();
            Settings.TestDir = oldTest;
        }
    }

    // ---------------------------------------------------------------- the user's cards (read only)

    /// <summary>A title with each character outside ASCII as U+XXXX (the console may not show it).</summary>
    static string Printable(string t) => string.Concat(t.Select(c => c is >= ' ' and <= '~' ? c.ToString() : $"<U+{(int)c:X4}>"));

    static void RealCards(string dir)
    {
        foreach (var f in Directory.GetFiles(dir).Order(StringComparer.OrdinalIgnoreCase))
        {
            byte[] image;
            try { image = Ps1MemoryCard.ReadCardFile(File.ReadAllBytes(f), f); }
            catch (InvalidDataException e) { Console.WriteLine($"real: {Path.GetFileName(f)}: not read ({e.Message})"); continue; }
            var card = new Ps1MemoryCard(image);
            var problems = card.Check();
            Console.WriteLine($"real: {Path.GetFileName(f)}: {card.Entries.Count(e => !e.Deleted)} saves, {card.Entries.Count(e => e.Deleted)} deleted, {card.FreeUnits} of 15 blocks free, {problems.Count} problems");
            foreach (var e in card.Entries)
                Console.WriteLine($"real:   {e.Product,-10} {e.Blocks,2} block{(e.Blocks == 1 ? " " : "s")} {(e.Deleted ? "(deleted) " : "")}{Printable(e.Title)} [{e.Icon.Count} icon frames]");
            foreach (var p in problems) Console.WriteLine("real:   problem: " + p);
            Check(problems.Count > 0 || Validate(image).Count == 0, $"real: {Path.GetFileName(f)}: a card the class finds clean passes the test's own validator too");
        }
    }
}
