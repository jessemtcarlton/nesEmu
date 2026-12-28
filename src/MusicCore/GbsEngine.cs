using GbCore;
using NesCore.Music;
using NesCore.Systems;

namespace MusicCore;

/// <summary>
/// GBS (Game Boy Sound System) rips on the Game Boy core. The GBS specification (1.02) describes a 0x70-byte header ("GBS", version,
/// song count, first song (1-based), load / init / play addresses in $400-$7FFF, stack pointer, timer modulo and control, title,
/// author, copyright) followed by code loaded at the load address. Bank 0 holds page 0; a page number written anywhere in
/// $2000-$3FFF maps that page at $4000; RAM is $A000-$DFFF; RST n is redirected to load + n. INIT gets the song in A (0-based);
/// PLAY is called at the v-blank rate, or when TAC bit 2 is set at the timer rate (TAC bits 0-1, TMA); TAC bit 7 asks for the Color's
/// double speed.
///
/// The rip is made into a cartridge for the core: the code at its load address in an MBC5 image with 8 KB of RAM (MBC5 takes the
/// page number at $2000-$2FFF; a rip that writes its page at $3000-$3FFF would also set the ninth bank bit, unverified whether any
/// does), and BeamRacer's own driver below the load address: the RST and interrupt vectors, an entry point that sets the stack,
/// the timer and the interrupt enable, calls INIT with the song, then halts in a loop; each v-blank or timer interrupt calls PLAY.
/// </summary>
public sealed class GbsEngine : MusicEngine
{
    const int HeaderSize = 0x70, Driver = 0x0150, Handler = 0x0200, SongByte = Driver + 5;
    readonly GameBoy _gb = new();
    readonly byte[] _image;
    readonly int _songs, _first;
    readonly float[] _buf = new float[8192];

    public GbsEngine(byte[] d)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (d.Length < HeaderSize || d[0] != 'G' || d[1] != 'B' || d[2] != 'S') throw new InvalidDataException("Not a GBS file.");
        if (d[3] != 1) throw new InvalidDataException($"GBS version {d[3]} is not supported (only version 1).");
        _songs = d[4];
        if (_songs == 0) throw new InvalidDataException("The GBS file has no songs.");
        _first = Math.Clamp(d[5] - 1, 0, _songs - 1);
        int load = d[6] | d[7] << 8, init = d[8] | d[9] << 8, play = d[10] | d[11] << 8, sp = d[12] | d[13] << 8;
        byte tma = d[14], tac = d[15];
        if (load is < 0x400 or > 0x7FFF || init is < 0x400 or > 0x7FFF || play is < 0x400 or > 0x7FFF)
            throw new InvalidDataException($"The GBS addresses are outside $400-$7FFF (load {load:X4}, init {init:X4}, play {play:X4}).");
        long size = (long)load + d.Length - HeaderSize;
        if (size > 8 << 20) throw new InvalidDataException("The GBS file is larger than a Game Boy cartridge (8 MB).");
        int romSize = 0x8000;
        while (romSize < size) romSize <<= 1;
        _image = new byte[romSize];
        d.AsSpan(HeaderSize).CopyTo(_image.AsSpan(load));
        bool timer = (tac & 0x04) != 0, fast = (tac & 0x80) != 0;
        WriteDriver(_image, load, init, play, sp == 0 ? 0xFFFE : sp, tma, (byte)(tac & 0x07), timer, fast);
        _gb.RequestedModel = fast ? GbModel.Cgb : GbModel.Dmg;
        Tags.Format = "GBS";
        Tags.System = fast ? ConsoleSystem.GameBoyColor : ConsoleSystem.GameBoy;
        Tags.Title = FixedText(d.AsSpan(0x10, 32)); Tags.Game = Tags.Title;
        Tags.Artist = FixedText(d.AsSpan(0x30, 32));
        Tags.Copyright = FixedText(d.AsSpan(0x50, 32));
        Tags.Chips = fast ? "Game Boy Color APU (double speed)" : "Game Boy APU";
        _gb.Load(_image, null);
    }

    /// <summary>BeamRacer's driver in the cartridge's first page (below the rip's load address).</summary>
    static void WriteDriver(byte[] rom, int load, int init, int play, int sp, byte tma, byte tac, bool timer, bool fast)
    {
        // RST vectors: JP load + n
        for (int n = 0; n < 0x40; n += 8) { rom[n] = 0xC3; rom[n + 1] = (byte)(load + n); rom[n + 2] = (byte)((load + n) >> 8); }
        // interrupt vectors (v-blank 40h, timer 50h) to the handler; the others return
        foreach (int v in (ReadOnlySpan<int>)[0x40, 0x48, 0x50, 0x58, 0x60]) rom[v] = 0xD9; // RETI
        rom[timer ? 0x50 : 0x40] = 0xC3; rom[(timer ? 0x50 : 0x40) + 1] = Handler & 0xFF; rom[(timer ? 0x50 : 0x40) + 2] = Handler >> 8;
        // entry: NOP; JP driver
        rom[0x100] = 0x00; rom[0x101] = 0xC3; rom[0x102] = Driver & 0xFF; rom[0x103] = Driver >> 8;
        rom[0x143] = (byte)(fast ? 0x80 : 0x00);
        rom[0x147] = 0x1A; // MBC5 + RAM
        rom[0x148] = 0;
        rom[0x149] = 0x02; // 8 KB RAM
        var c = new List<byte>
        {
            0xF3,                                       // DI
            0x31, (byte)sp, (byte)(sp >> 8),            // LD SP, sp
            0x3E, 0x00,                                 // LD A, song (patched per track: SongByte)
            0xF5,                                       // PUSH AF
        };
        if (fast) c.AddRange([0x3E, 0x01, 0xE0, 0x4D, 0x10, 0x00]); // LD A,1; LDH (KEY1),A; STOP: double speed
        c.AddRange([
            0x3E, 0x0A, 0xEA, 0x00, 0x00,               // LD A,0Ah; LD (0000h),A: RAM on
            0x3E, 0x01, 0xEA, 0x00, 0x20,               // LD A,1; LD (2000h),A: page 1 at 4000h
            0x3E, tma, 0xE0, 0x06,                      // LDH (TMA),A
            0x3E, tac, 0xE0, 0x07,                      // LDH (TAC),A
            0x3E, (byte)(timer ? 0x04 : 0x01), 0xE0, 0xFF, // LDH (IE),A
            0xAF, 0xE0, 0x0F,                           // XOR A; LDH (IF),A
            0xF1,                                       // POP AF: the song
            0xCD, (byte)init, (byte)(init >> 8),        // CALL init
            0xFB,                                       // EI
            0x76, 0x00, 0x18, 0xFC,                     // loop: HALT; NOP; JR loop
        ]);
        c.ToArray().CopyTo(rom, Driver);
        byte[] h = [0xCD, (byte)play, (byte)(play >> 8), 0xD9]; // CALL play; RETI
        h.CopyTo(rom, Handler);
    }

    public override int TrackCount => _songs;
    public override int DefaultTrack => _first;

    protected override void StartTrack(int track)
    {
        _image[SongByte] = (byte)track;
        _gb.SampleRate = OutputRate;
        _gb.Load(_image, null);
        _gb.ClearAudioBuffer();
    }

    protected override void Generate()
    {
        _gb.RunFrame();
        int n;
        while ((n = _gb.ReadSamplesStereo(_buf)) > 0)
            for (int i = 0; i < n; i++) EmitOutput(_buf[i * 2], _buf[i * 2 + 1]); // frames
    }
}
