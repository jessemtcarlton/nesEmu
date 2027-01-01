using System.Buffers.Binary;
using GbCore.Mbcs;
using NesCore;

namespace GbCore;

/// <summary>Memory regions a debugger or cheat engine can read and write through <see cref="GameBoy.Peek"/> and <see cref="GameBoy.Poke"/>.</summary>
public enum GbMemoryRegion : byte { Wram, Hram, Vram, Oam, CartRam, Io }

/// <summary>Save states (the raw console state, for rewind and run-ahead, and a file format with a header), battery saves and
/// direct memory access.</summary>
public sealed partial class GameBoy
{
    [NonState] MemoryStream? _stateBody;

    Array[] Excluded => Cart == null ? [] : [Cart.Rom];

    /// <summary>The whole console state as a byte array (this build only; see <see cref="SaveState"/> for files).</summary>
    public byte[] SaveStateRaw()
    {
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        _stateBody ??= new MemoryStream();
        StateSnapshot.Save(this, _stateBody, Excluded);
        return _stateBody.ToArray();
    }

    /// <summary>Restores a state from <see cref="SaveStateRaw()"/>. On a bad state the console is put back as it was and
    /// <see cref="InvalidDataException"/> is thrown.</summary>
    public void LoadStateRaw(ReadOnlySpan<byte> data)
    {
        byte[] undo = SaveStateRaw();
        try
        {
            StateSnapshot.Load(this, data.ToArray(), Excluded, StateIsConsistent);
        }
        catch (Exception e) // any failure of the reader (also OOM, NullReference) restores the undo copy first
        {
            StateSnapshot.Load(this, undo, Excluded);
            throw e as InvalidDataException ?? new InvalidDataException("Bad save state", e);
        }
        Ppu.FrameReady = false;
        Ppu.FillHistory();
    }

    bool StateIsConsistent() =>
        Cpu.StateIsConsistent() && Ppu.StateIsConsistent() && Apu.StateIsConsistent() && DmaStateIsConsistent()
        && Cart!.StateIsConsistent() && _wramBank is >= 1 and <= 7 && Ppu.Vbk <= 1;

    const uint StateMagic = 0x53534247; // "GBSS"
    /// <summary>2: the named format (NesCore's StateFormat.cs), which later builds load by field name. 1: the raw format, which
    /// carried only a hash of its layout; it loads through the layouts of the builds that wrote it (Resources/state-layouts.txt.gz,
    /// recovered from the git history by scripts/state-layouts.sh).</summary>
    const int StateVersion = 2;
    const string EarlierLayouts = "GbCore.state-layouts.txt.gz";

    /// <summary>A save-state file: header (magic, version, ROM CRC, this build's layout signature) then the Brotli-compressed
    /// named state.</summary>
    public byte[] SaveState()
    {
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        byte[] body = StateSnapshot.SaveNamed(this, Excluded, out uint signature);
        using var ms = new MemoryStream();
        Span<byte> head = stackalloc byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(head, StateMagic);
        BinaryPrimitives.WriteInt32LittleEndian(head[4..], StateVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(head[8..], _romCrc);
        BinaryPrimitives.WriteUInt32LittleEndian(head[12..], signature);
        ms.Write(head);
        using (var br = new System.IO.Compression.BrotliStream(ms, System.IO.Compression.CompressionLevel.Fastest, true)) br.Write(body);
        return ms.ToArray();
    }

    /// <summary>Loads a file from <see cref="SaveState"/> of this or an earlier build: values are matched by field name, a field
    /// this build no longer has is skipped and one the state lacks gets its power-on value. A state of a later build loads the
    /// same way; one with a later format version is refused. Throws <see cref="InvalidDataException"/> for another game, a later
    /// format or a damaged file (the console is then unchanged).</summary>
    public void LoadState(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        if (file.Length < 16 || BinaryPrimitives.ReadUInt32LittleEndian(file) != StateMagic) throw new InvalidDataException("Not a Game Boy save state");
        int version = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4));
        if (version > StateVersion) throw new InvalidDataException("This save state was made by a newer version of the emulator");
        if (version < 1) throw new InvalidDataException("Unsupported save state version");
        if (BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(8)) != _romCrc) throw new InvalidDataException("Save state is for another game");
        uint signature = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(12));
        byte[] raw = StateSnapshot.InflateBody(file, 16, ZipLimitsMaxState);
        // the whole file is parsed before the console changes
        var state = StateSnapshot.ReadFile(version, raw, signature, this, EarlierLayouts);
        byte[] undo = SaveStateRaw();
        try
        {
            state.Apply(this, PowerOn);
            if (!StateIsConsistent()) throw new InvalidDataException("Save state values out of range");
        }
        catch (Exception e) // any failure (also OOM, NullReference) restores the undo copy first
        {
            StateSnapshot.Load(this, undo, Excluded);
            Ppu.FrameReady = false;
            Ppu.FillHistory();
            throw e as InvalidDataException ?? new InvalidDataException("Bad save state", e);
        }
        StateSnapshot.NamedLoadSucceeded();
        Ppu.FrameReady = false;
        Ppu.FillHistory();
    }

    const int ZipLimitsMaxState = 4 << 20;

    // ---------------------------------------------------------------- battery

    /// <summary>The cartridge has battery-backed RAM (or an RTC) worth saving.</summary>
    public bool HasBattery => Cart?.HasBattery == true;

    /// <summary>Battery RAM to write to a .sav file (MBC3 with a clock: RAM followed by the 48-byte RTC block). Null if none.</summary>
    public byte[]? GetBatteryRam() => HasBattery ? Cart!.SaveBattery() : null;

    /// <summary>Loads a .sav file made by <see cref="GetBatteryRam"/> (or another emulator: RAM with an optional RTC block).</summary>
    public void LoadBatteryRam(ReadOnlySpan<byte> data)
    {
        if (HasBattery) Cart!.LoadBattery(data);
    }

    /// <summary>Advances the MBC3 clock by real time spent switched off (e.g. since the .sav was written).</summary>
    public void AdvanceRtc(long seconds)
    {
        if (Cart is Mbc3 m) m.AdvanceRtc(seconds);
    }

    /// <summary>The cartridge's rumble motor is on (MBC5 rumble cartridges).</summary>
    public bool Rumble => Cart?.Rumble == true;

    // ---------------------------------------------------------------- memory access

    /// <summary>Size of a region in bytes.</summary>
    public int RegionSize(GbMemoryRegion r) => r switch
    {
        GbMemoryRegion.Wram => _wram.Length,
        GbMemoryRegion.Hram => _hram.Length,
        GbMemoryRegion.Vram => Ppu.Vram.Length,
        GbMemoryRegion.Oam => Ppu.Oam.Length,
        GbMemoryRegion.CartRam => Cart?.Ram.Length ?? 0,
        GbMemoryRegion.Io => 0x80,
        _ => 0,
    };

    /// <summary>Reads a byte of a region at an offset inside it (no side effects; IO offsets are 0xFF00 + offset as the CPU reads
    /// them, which may have side effects only for registers with read side effects: none on this hardware).</summary>
    public byte Peek(GbMemoryRegion r, int offset)
    {
        if ((uint)offset >= (uint)RegionSize(r)) throw new ArgumentOutOfRangeException(nameof(offset));
        return r switch
        {
            GbMemoryRegion.Wram => _wram[offset],
            GbMemoryRegion.Hram => _hram[offset],
            GbMemoryRegion.Vram => Ppu.Vram[offset],
            GbMemoryRegion.Oam => Ppu.Oam[offset],
            GbMemoryRegion.CartRam => Cart!.Ram[offset],
            _ => ReadIo((ushort)(0xFF00 + offset)),
        };
    }

    /// <summary>Writes a byte of a region (IO goes through the register write, with its effects).</summary>
    public void Poke(GbMemoryRegion r, int offset, byte value)
    {
        if ((uint)offset >= (uint)RegionSize(r)) throw new ArgumentOutOfRangeException(nameof(offset));
        switch (r)
        {
            case GbMemoryRegion.Wram: _wram[offset] = value; break;
            case GbMemoryRegion.Hram: _hram[offset] = value; break;
            case GbMemoryRegion.Vram: Ppu.Vram[offset] = value; break;
            case GbMemoryRegion.Oam: Ppu.Oam[offset] = value; break;
            case GbMemoryRegion.CartRam: Cart!.Ram[offset] = value; break;
            default: WriteIo((ushort)(0xFF00 + offset), value); break;
        }
    }

    /// <summary>Reads the CPU address space without running a cycle (debugger view; blocked regions read as the CPU would see them).</summary>
    public byte PeekBus(ushort address) => Read(address);
}
