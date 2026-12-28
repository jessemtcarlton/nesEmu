using NesCore.ChipStudio;

namespace MusicCore.Studio;

/// <summary>
/// One sound chip on its own, with no CPU: register writes in, stereo samples out at <see cref="Rate"/>. The common face of every
/// chip the chip debugger, the chip loop and the studio drive: the register file as written (<see cref="Registers"/>), per-channel
/// mute and solo, and a waveform scope per channel.
/// <para>How mute and the scopes work without touching the chips' own code: the chip that is heard is one instance of the core's
/// chip class fed every write, except the writes that belong to a muted channel (<see cref="ChipInstance.Feed"/> knows, per chip,
/// which channel a register belongs to, and masks the shared registers such as the 2A03's $4015 or the S-DSP's KON). A scope is one
/// more instance per channel fed only that channel's writes ("solo"), made only while the scopes are on. A mute or unmute rebuilds
/// the heard instance from the register file, so the change is heard at once (a note that was playing starts again).</para>
/// </summary>
public abstract class SoundChip
{
    /// <summary>The sample rate of every chip's output (the VGM rate, so a log's ticks and the samples line up).</summary>
    public const int Rate = 44100;
    /// <summary>Samples each scope keeps.</summary>
    public const int ScopeLength = 1024;

    ChipInstance? _mixInstance;
    RegisterFile? _registers;
    ChipInstance?[] _solo = [];
    float[][] _scope = [];
    int _scopeHead;
    int _muteMask;
    bool _scopes;

    /// <summary>A chip of <paramref name="kind"/> with options <paramref name="variant"/>, clocked at <paramref name="clockHz"/>.</summary>
    protected SoundChip(ChipKind kind, int variant, double clockHz)
    {
        Kind = kind;
        Variant = variant;
        ClockHz = clockHz;
    }

    // made on first use: the derived chip's fields are set by then (no overridable call from the constructor)
    ChipInstance Mix => _mixInstance ??= NewInstance();

    /// <summary>Which chip.</summary>
    public ChipKind Kind { get; }
    /// <summary>The chip's options (see <see cref="RegisterLog.Variant"/>).</summary>
    public int Variant { get; }
    /// <summary>The chip's input clock in Hz.</summary>
    public double ClockHz { get; }
    /// <summary>The chip's name for windows and files ("2A03 + VRC6", "YM2612").</summary>
    public abstract string Name { get; }
    /// <summary>Channels the chip has.</summary>
    public abstract int ChannelCount { get; }
    /// <summary>A channel's name ("Pulse 1", "FM 3").</summary>
    public abstract string ChannelName(int channel);
    /// <summary>The registers as they were last written.</summary>
    public RegisterFile Registers => _registers ??= NewRegisters();
    /// <summary>Writes since the last reset.</summary>
    public long WriteCount { get; private set; }

    /// <summary>A new instance of the core's chip, in its power-on state.</summary>
    protected abstract ChipInstance NewInstance();
    /// <summary>A new, empty register file for this chip.</summary>
    protected abstract RegisterFile NewRegisters();

    /// <summary>Every channel's bit.</summary>
    public int AllChannels => ChannelCount >= 31 ? int.MaxValue : (1 << ChannelCount) - 1;

    /// <summary>Back to power-on: the registers forgotten, the chip silent.</summary>
    public void Reset()
    {
        Registers.Clear();
        WriteCount = 0;
        _mixInstance = NewInstance();
        if (_scopes) BuildSolos();
    }

    /// <summary>One register write (the register in the chip's numbering, <see cref="ChipKind"/>).</summary>
    public void Write(int register, byte value)
    {
        Registers.Record(register, value);
        WriteCount++;
        Mix.Feed(register, value, AllChannels & ~_muteMask);
        for (int c = 0; c < _solo.Length; c++) _solo[c]?.Feed(register, value, 1 << c);
    }

    /// <summary>Bit c set: channel c is left out of what is heard. Setting it rebuilds the heard chip from the registers.</summary>
    public int MuteMask
    {
        get => _muteMask;
        set
        {
            value &= AllChannels;
            if (value == _muteMask) return;
            _muteMask = value;
            _mixInstance = Rebuilt(AllChannels & ~value);
        }
    }

    /// <summary>True while channel <paramref name="channel"/> is muted.</summary>
    public bool IsMuted(int channel) => (_muteMask >> channel & 1) != 0;

    /// <summary>Mutes or unmutes one channel.</summary>
    public void SetMuted(int channel, bool muted)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, ChannelCount);
        MuteMask = muted ? _muteMask | 1 << channel : _muteMask & ~(1 << channel);
    }

    /// <summary>Hears only <paramref name="channel"/> (or every channel again for -1).</summary>
    public void Solo(int channel) => MuteMask = channel < 0 ? 0 : AllChannels & ~(1 << channel);

    /// <summary>The per-channel scopes: on, each channel runs in an instance of its own as well (more work per sample).</summary>
    public bool Scopes
    {
        get => _scopes;
        set
        {
            if (value == _scopes) return;
            _scopes = value;
            if (value) BuildSolos();
            else { _solo = []; _scope = []; }
        }
    }

    void BuildSolos()
    {
        _solo = new ChipInstance?[ChannelCount];
        _scope = new float[ChannelCount + 1][];
        for (int c = 0; c <= ChannelCount; c++) _scope[c] = new float[ScopeLength];
        for (int c = 0; c < ChannelCount; c++) _solo[c] = Rebuilt(1 << c);
        _scopeHead = 0;
    }

    ChipInstance Rebuilt(int keep)
    {
        var inst = NewInstance();
        foreach (var (reg, v) in Registers.Restore()) inst.Feed(reg, v, keep);
        return inst;
    }

    /// <summary>Copies the last samples of channel <paramref name="channel"/> (the heard mix for <see cref="ChannelCount"/>), oldest
    /// first, as -1 to 1. Returns how many were written: 0 while the scopes are off.</summary>
    public int ReadScope(int channel, Span<float> dest)
    {
        if (!_scopes || (uint)channel > (uint)ChannelCount) return 0;
        var ring = _scope[channel];
        int n = Math.Min(dest.Length, ScopeLength);
        for (int i = 0; i < n; i++) dest[i] = ring[(_scopeHead - n + i + ScopeLength) % ScopeLength];
        return n;
    }

    /// <summary>One output sample.</summary>
    public void Sample(out float left, out float right)
    {
        Mix.Sample(out left, out right);
        if (!_scopes) return;
        for (int c = 0; c < _solo.Length; c++)
        {
            _solo[c]!.Sample(out float l, out float r);
            _scope[c][_scopeHead] = Math.Clamp((l + r) * 1.5f, -1f, 1f);
        }
        _scope[_solo.Length][_scopeHead] = Math.Clamp((left + right) * 0.75f, -1f, 1f);
        _scopeHead = (_scopeHead + 1) % ScopeLength;
    }

    /// <summary>Fills <paramref name="stereo"/> (left, right, ...) with the next samples.</summary>
    public void Render(Span<float> stereo)
    {
        for (int i = 0; i + 1 < stereo.Length; i += 2) Sample(out stereo[i], out stereo[i + 1]);
    }

    /// <summary>The chip's channel for the register (-1: shared by every channel), for the log view.</summary>
    public virtual int ChannelOfRegister(int register) => -1;
}
