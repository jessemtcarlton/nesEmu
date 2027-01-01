using NesCore.Media;
using SaturnCore;

/// <summary>
/// saturntest: the hardware details the user's BIOS and discs showed (docs/cleanroom/SATURN.md, "What the BIOS showed"), each
/// as a hand-worked case with no Sega code: BCR1's MASTER bit on the slave, ICR's NMIL, TVSTAT's ODD outside interlace, an
/// empty backup RAM starting formatted, and the CD block's file system on an ISO 9660 disc built here (the scope from file 2,
/// file information, read file of a file bigger than the buffer: the drive waits while the buffer is full and EFLS comes at
/// the end, not at the file information).
/// </summary>
static partial class SaturnTest
{
    static ushort MovWLoad(int m, int n) => (ushort)(0x6001 | n << 8 | m << 4); // MOV.W @Rm,Rn

    static void BiosShownChecks()
    {
        {
            // the master and then the slave (the same reset vectors, as on the console) store BCR1 and ICR
            var core = Idle(asm => asm
                .Lit(1, 0xFFFFFFE0).W(MovLLoad(1, 2)).Lit(3, 0x06005000).W(MovLStore(2, 3))
                .Lit(1, 0xFFFFFEE0).W(MovWLoad(1, 2)).Lit(3, 0x06005004).W(MovLStore(2, 3)));
            var m = core.Machine;
            Run(m, 20000);
            uint masterBcr = Peek32(m, 0x06005000), icr = Peek32(m, 0x06005004);
            Poke32(m, 0x06005000, 0);
            Smpc(m, SaturnCore.Smpc.Sshon);
            Run(m, 40000);
            uint slaveBcr = Peek32(m, 0x06005000);
            Check((masterBcr & 0x8000) == 0 && (slaveBcr & 0x8000) != 0,
                $"SH-2 BCR1: the MASTER bit reads 0 on the master and 1 on the slave (the BIOS tells them apart by it) ({masterBcr:X8} / {slaveBcr:X8})");
            Check((icr & 0x8000) != 0, $"SH-2 ICR: NMIL reads 1, the NMI pin high (the BIOS's clock change waits for it) ({icr & 0xFFFF:X4})");
            ushort tv = m.Vdp2.ReadReg16(0x25F80004);
            Check((tv & 2) != 0, $"VDP2 TVSTAT: ODD reads 1 outside the interlace modes (VDP2 manual: \"always 1\") ({tv:X4})");
        }
        {
            var core = Idle();
            var b = core.GetBatteryRam()!;
            Check(b.AsSpan(0, 16).SequenceEqual("BackUpRam Format"u8), "Saturn backup RAM: an empty one starts formatted (games refuse an unformatted one)");
        }
        FileSystemChecks();
    }

    /// <summary>An ISO 9660 disc: the Saturn header, the volume descriptor at 16, the root at 20 with ".", "..", A.BIN (250
    /// sectors from 30, sector n filled with n) and a directory SUB at 21 holding B.BIN.</summary>
    static CdImage IsoDisc()
    {
        const int sectors = 300;
        var img = new byte[sectors * 2048];
        "SEGA SEGASATURN "u8.CopyTo(img);
        for (int s = 30; s < sectors; s++) img.AsSpan(s * 2048, 2048).Fill((byte)s);
        var pvd = img.AsSpan(16 * 2048, 2048);
        pvd[0] = 1; "CD001"u8.CopyTo(pvd[1..]); pvd[6] = 1;
        Record(pvd[156..], 20, 2048, true, [0]);
        int at = 20 * 2048;
        at += Record(img.AsSpan(at), 20, 2048, true, [0]);
        at += Record(img.AsSpan(at), 20, 2048, true, [1]);
        at += Record(img.AsSpan(at), 30, 250 * 2048 - 100, false, "A.BIN;1"u8);
        Record(img.AsSpan(at), 21, 2048, true, "SUB"u8);
        at = 21 * 2048;
        at += Record(img.AsSpan(at), 21, 2048, true, [0]);
        at += Record(img.AsSpan(at), 20, 2048, true, [1]);
        Record(img.AsSpan(at), 290, 4000, false, "B.BIN;1"u8);
        return CdImage.FromIso("saturnfs.iso", new MemoryStream(img));
    }

    static int Record(Span<byte> r, int lba, int size, bool dir, ReadOnlySpan<byte> name)
    {
        int len = 33 + name.Length + ((name.Length & 1) == 0 ? 1 : 0);
        r[..len].Clear();
        r[0] = (byte)len;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(r[2..], lba);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(r[6..], lba);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(r[10..], size);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(r[14..], size);
        r[25] = (byte)(dir ? 2 : 0);
        r[32] = (byte)name.Length;
        name.CopyTo(r[33..]);
        return len;
    }

    static void FileSystemChecks()
    {
        var core = Idle();
        var m = core.Machine;
        using var disc = IsoDisc();
        core.InsertTestDisc(disc);
        var cd = m.Cd;
        Cd(m, 0x48FC);
        var r = Cd(m, 0x7000, 0, 0x00FF, 0xFFFF); // change directory: filter 0, the root
        bool efls = (cd.Hirq & CdBlock.Efls) != 0;
        var scope = Cd(m, 0x7200);
        Check(r[0] >> 8 != 0xFF && efls && scope[1] == 2 && scope[3] == 2,
            $"CD block file system: change directory to the root, then the scope holds 2 files from file 2 (self and parent not counted) ({scope[1]} files from {scope[3]})");
        Cd(m, 0x7300, 0, 0, 2);
        var info = new ushort[6];
        for (int i = 0; i < 6; i++) info[i] = cd.Read16(0x25818000);
        r = Cd(m, 0x0600);
        Check(info[1] == 180 && (info[2] << 16 | info[3]) == 250 * 2048 - 100 && (info[5] & 2) == 0 && r[1] == 6,
            $"CD block file system: file information of file 2 is 6 words: FAD 180, its size, not a directory ({info[1]}, {info[2] << 16 | info[3]}, attribute {info[5] & 0xFF:X2})");
        cd.Write16(0x25890008, unchecked((ushort)~CdBlock.Efls));
        Cd(m, 0x7400, 0, 0x0000, 2); // read file 2 through filter 0
        Run(m, m.ClockHz * 2);       // long enough for 300 sectors: the buffer holds 200
        int held = Cd(m, 0x5100, 0, 0)[3];
        bool full = (cd.Hirq & CdBlock.Bful) != 0, notEnded = (cd.Hirq & CdBlock.Efls) == 0;
        Cd(m, 0x7300, 0, 0, 2);      // file information while reading must not end the read
        for (int i = 0; i < 6; i++) cd.Read16(0x25818000);
        Cd(m, 0x0600);
        notEnded &= (cd.Hirq & CdBlock.Efls) == 0;
        var first = Cd(m, 0x5400, 0, 0x0000);
        Cd(m, 0x6200, 0, 0x0000, 100); // free 100 sectors: the drive goes on from where it waited
        Run(m, m.ClockHz * 2);
        Cd(m, 0x6200, 0, 0x0000, 100);
        Run(m, m.ClockHz * 2);
        int left = Cd(m, 0x5100, 0, 0)[3];
        var next = Cd(m, 0x5400, 0, 0x0000);
        Check(held == CdBlock.BufferSectors && full && notEnded && first[1] == 180 && left == 50 && next[1] == 180 + 200 && (cd.Hirq & CdBlock.Efls) != 0,
            $"CD block file system: read file of 250 sectors fills the 200-sector buffer and waits (BFUL, no EFLS, not even after file information); freed, it goes on with no sector lost and sets EFLS at the end ({held} held, then {left} left from FAD {next[1]})");
        Cd(m, 0x7000, 0, 0x0000, 3);  // into SUB (file 3; CR3: filter 0, the file number's high byte 0)
        scope = Cd(m, 0x7200);
        Cd(m, 0x7300, 0, 0, 2);
        for (int i = 0; i < 6; i++) info[i] = cd.Read16(0x25818000);
        Cd(m, 0x0600);
        r = Cd(m, 0x7000, 0, 0x0000, 2); // a file is not a directory: rejected
        Check(scope[1] == 1 && info[1] == 440 && r[0] >> 8 == 0xFF,
            $"CD block file system: change directory into SUB holds its one file (B.BIN at FAD 440); changing into a file is rejected ({scope[1]} file, FAD {info[1]}, CR1 {r[0]:X4})");
    }
}
