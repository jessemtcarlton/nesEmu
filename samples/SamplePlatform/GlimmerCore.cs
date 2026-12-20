using BeamRacer.Sdk;

namespace Glimmer;

/// <summary>
/// The Glimmer console: a 160 x 144 picture of 16 colours, two square-wave voices (voice 0 on the left, voice 1 on the right),
/// a pad of eight buttons, 26 variables, 64 bytes of battery RAM. No CPU: the cartridge's script runs to <c>end</c> once per
/// frame. Everything is deterministic: the random numbers come from a generator kept in the state.
/// </summary>
sealed class GlimmerCore : IPlatformCore
{
    public const int Width = 160, Height = 144, SaveBytes = 64, Rate = 32000;
    const int Budget = 200_000; // instructions per frame: a runaway loop ends the frame instead of hanging the app
    const int SamplesPerFrame = Rate / 60;

    readonly uint[] _video = new uint[Width * Height];
    readonly byte[] _pixels = new byte[Width * Height]; // colour indices (part of the state)
    readonly int[] _vars = new int[26];
    readonly byte[] _save = new byte[SaveBytes];
    readonly byte[] _varBytes = new byte[26 * 4]; // the variables as bytes, for the memory views
    readonly float[] _audio = new float[SamplesPerFrame * 2 * 4];
    readonly uint[] _palette = new uint[16];
    readonly int[] _freq = new int[2], _vol = new int[2];
    readonly double[] _phase = new double[2];
    int _audioCount;
    GlimmerScript? _script;
    uint _rng = 1;
    byte _buttons;
    bool _readInput, _ghosting, _speculating;
    int _volume = 100;
    long _frames;
    byte[]? _bios;
    string _paletteChoice = "classic";
    uint _backdrop;

    public double FrameRate => 60;
    public string RegionName => "";
    public int VideoWidth => Width;
    public int VideoHeight => Height;
    public uint[] VideoBuffer => _video;
    public int AudioSampleRate => Rate;
    public int AudioChannels => 2;
    public bool LagFrame => !_readInput;
    public int StateVersion => 1;
    public byte[]? SaveRam => _script == null ? null : _save;
    public IReadOnlyList<MemoryRegion> Memory { get; private set; } = [];

    public void Load(LoadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var script = GlimmerScript.Compile(request.Image); // throws PlatformContentException for a bad cartridge
        if (request.Bios is { } bios && (bios.Length != GlimmerPlatform.BiosSize || !bios.AsSpan(0, 8).SequenceEqual("GLIMBIOS"u8)))
            throw new PlatformContentException("The Glimmer BIOS file is not a Glimmer BIOS.");
        _script = script;
        _bios = request.Bios;
        Array.Clear(_save);
        ApplySettings(request.Settings);
        Memory =
        [
            new MemoryRegion("Variables", MemoryRegionKind.WorkRam, _varBytes.Length, a => VarByte(a), PokeVar, searchable: true),
            new MemoryRegion("Variables (achievements)", MemoryRegionKind.Achievements, _varBytes.Length, a => VarByte(a)),
            MemoryRegion.OfArray("Battery RAM", MemoryRegionKind.SaveRam, _save),
            MemoryRegion.OfArray("Screen", MemoryRegionKind.VideoRam, _pixels),
        ];
        PowerOn();
    }

    byte VarByte(int a) => (byte)(_vars[a >> 2] >> (8 * (a & 3)));

    void PokeVar(int a, byte v)
    {
        int shift = 8 * (a & 3);
        _vars[a >> 2] = (int)(((uint)_vars[a >> 2] & ~(0xFFu << shift)) | ((uint)v << shift));
    }

    /// <summary>The settings that change only how the console looks and sounds (applied at once, never part of the state).</summary>
    public void SettingsChanged(ISettingsView settings) => ApplySettings(settings);

    void ApplySettings(ISettingsView s)
    {
        _ghosting = s.GetBool(GlimmerPlatform.KeyGhosting);
        _volume = Math.Clamp(s.GetInt(GlimmerPlatform.KeyVolume), 0, 100);
        _paletteChoice = s.Get(GlimmerPlatform.KeyPalette);
        _backdrop = s.GetColour(GlimmerPlatform.KeyBackdrop);
        MakePalette();
        Present();
    }

    /// <summary>The 16 colours: the BIOS's when one is loaded, else the built-in ones; the backdrop replaces colour 0.</summary>
    void MakePalette()
    {
        for (int i = 0; i < 16; i++)
        {
            uint c;
            if (_bios != null) c = (uint)(_bios[16 + i * 3] << 16 | _bios[17 + i * 3] << 8 | _bios[18 + i * 3]);
            else
            {
                // built-in replacement: a ramp from dark blue through teal to cream, then eight brights
                c = i < 8 ? Ramp(i) : Brights[i - 8];
                if (_paletteChoice == "mono") { uint g = (uint)(i * 17); c = g << 16 | g << 8 | g; }
                else if (_paletteChoice == "warm") c = (c & 0xFF0000) | ((c >> 1) & 0x7F00) | ((c >> 2) & 0x3F);
            }
            _palette[i] = 0xFF000000 | c;
        }
        _palette[0] = 0xFF000000 | (_backdrop & 0xFFFFFF);
    }

    static uint Ramp(int i) => (uint)(20 + i * 30) << 16 | (uint)(30 + i * 28) << 8 | (uint)(60 + i * 24);
    static readonly uint[] Brights = [0xE04040, 0xF09030, 0xF0E040, 0x50C050, 0x40B0E0, 0x6060F0, 0xC050C0, 0xFFFFFF];

    public void SetInput(ReadOnlySpan<byte> frame) => _buttons = frame[0];

    public void PowerOn()
    {
        Array.Clear(_vars);
        Array.Clear(_pixels);
        Array.Clear(_freq); Array.Clear(_vol); Array.Clear(_phase);
        _rng = 1; _frames = 0; _audioCount = 0;
        if (_script != null) Run(_script.InitAt);
        Present();
    }

    public void Reset() => PowerOn(); // Glimmer has no separate reset line

    public void RunFrame()
    {
        if (_script == null) return;
        _readInput = false;
        Run(_script.FrameAt);
        _frames++;
        MakeAudio();
        Present();
    }

    void Run(int pc)
    {
        var code = _script!.Code;
        for (int budget = Budget; budget > 0; budget--)
        {
            var ins = code[pc++];
            int X(int n) => (ins.IsVar >> n & 1) != 0 ? _vars[ins.Arg(n)] : ins.Arg(n);
            switch (ins.Op)
            {
                case Op.End: return;
                case Op.Set: _vars[ins.A] = X(1); break;
                case Op.Add: _vars[ins.A] += X(1); break;
                case Op.Sub: _vars[ins.A] -= X(1); break;
                case Op.Mul: _vars[ins.A] *= X(1); break;
                case Op.Div: _vars[ins.A] = X(1) == 0 ? 0 : _vars[ins.A] / X(1); break;
                case Op.Mod: _vars[ins.A] = X(1) == 0 ? 0 : ((_vars[ins.A] % X(1)) + X(1)) % X(1); break;
                case Op.And: _vars[ins.A] &= X(1); break;
                case Op.Or: _vars[ins.A] |= X(1); break;
                case Op.Rnd: _rng = _rng * 1103515245 + 12345; _vars[ins.A] = X(1) <= 0 ? 0 : (int)((_rng >> 8) % (uint)X(1)); break;
                case Op.Lt: _vars[ins.A] = X(1) < X(2) ? 1 : 0; break;
                case Op.Eq: _vars[ins.A] = X(1) == X(2) ? 1 : 0; break;
                case Op.Jmp: pc = ins.A; break;
                case Op.Jz: if (X(0) == 0) pc = ins.B; break;
                case Op.Jnz: if (X(0) != 0) pc = ins.B; break;
                case Op.Cls: Array.Fill(_pixels, (byte)(X(0) & 15)); break;
                case Op.Rect: Fill(X(0), X(1), X(2), X(3), X(4)); break;
                case Op.Pix: Fill(X(0), X(1), 1, 1, X(2)); break;
                case Op.Digits: DrawNumber(X(0), X(1), X(2), X(3)); break;
                case Op.Tone:
                    int ch = X(0) & 1;
                    _freq[ch] = Math.Clamp(X(1), 0, 8000);
                    _vol[ch] = Math.Clamp(X(2), 0, 15);
                    break;
                case Op.Peek: _vars[ins.A] = _save[(uint)X(1) % SaveBytes]; break;
                case Op.Poke: _save[(uint)X(0) % SaveBytes] = (byte)X(1); break;
                case Op.Input: _vars[ins.A] = _buttons; _readInput = true; break;
            }
        }
    }

    void Fill(int x, int y, int w, int h, int c)
    {
        int x0 = Math.Max(0, x), y0 = Math.Max(0, y), x1 = Math.Min(Width, x + w), y1 = Math.Min(Height, y + h);
        for (int yy = y0; yy < y1; yy++) _pixels.AsSpan(yy * Width + x0, Math.Max(0, x1 - x0)).Fill((byte)(c & 15));
    }

    // a 3 x 5 font for the digits 0-9, one row of three bits per nibble, top row first
    static readonly ushort[][] Font =
    [
        [7, 5, 5, 5, 7], [2, 6, 2, 2, 7], [7, 1, 7, 4, 7], [7, 1, 7, 1, 7], [5, 5, 7, 1, 1],
        [7, 4, 7, 1, 7], [7, 4, 7, 5, 7], [7, 1, 2, 2, 2], [7, 5, 7, 5, 7], [7, 5, 7, 1, 7],
    ];

    /// <summary>Draws <paramref name="n"/> in decimal at twice the font size.</summary>
    void DrawNumber(int x, int y, int n, int c)
    {
        string s = Math.Abs((long)n).ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (char ch in s)
        {
            var g = Font[ch - '0'];
            for (int r = 0; r < 5; r++)
                for (int b = 0; b < 3; b++)
                    if ((g[r] >> (2 - b) & 1) != 0) Fill(x + b * 2, y + r * 2, 2, 2, c);
            x += 8;
        }
    }

    void MakeAudio()
    {
        // the voices' phase is part of the state: it moves on by a whole frame every frame, in speculative frames too (rollback
        // re-runs real frames that way) and whether or not the app has read the last frame's samples; only writing them is skipped
        float gain = _volume / 100f * 0.12f;
        bool keep = !_speculating;
        for (int i = 0; i < SamplesPerFrame; i++)
        {
            bool write = keep && _audioCount < _audio.Length / 2; // a full queue (nobody reading) drops the newest samples
            for (int ch = 0; ch < 2; ch++)
            {
                float v = 0;
                if (_freq[ch] > 0 && _vol[ch] > 0)
                {
                    _phase[ch] += _freq[ch] / (double)Rate;
                    if (_phase[ch] >= 1) _phase[ch] -= Math.Floor(_phase[ch]);
                    v = (_phase[ch] < 0.5 ? 1 : -1) * _vol[ch] / 15f * gain;
                }
                if (write) _audio[_audioCount * 2 + ch] = v;
            }
            if (write) _audioCount++;
        }
    }

    public int ReadAudio(Span<float> dest)
    {
        int frames = Math.Min(_audioCount, dest.Length / 2);
        _audio.AsSpan(0, frames * 2).CopyTo(dest);
        _audio.AsSpan(frames * 2, (_audioCount - frames) * 2).CopyTo(_audio);
        _audioCount -= frames;
        return frames * 2;
    }

    public void BeginSpeculation() => _speculating = true;
    public void EndSpeculation() => _speculating = false;

    /// <summary>Indices to colours; with ghosting on, each pixel keeps a little of the last frame (an LCD's slow pixels).</summary>
    void Present()
    {
        for (int i = 0; i < _pixels.Length; i++)
        {
            uint c = _palette[_pixels[i]];
            if (_ghosting)
            {
                uint o = _video[i];
                c = 0xFF000000 | (((c >> 1) & 0x7F7F7F) + ((o >> 2) & 0x3F3F3F) + ((c >> 2) & 0x3F3F3F));
            }
            _video[i] = c;
        }
        for (int i = 0; i < _vars.Length; i++) BitConverter.TryWriteBytes(_varBytes.AsSpan(i * 4), _vars[i]);
    }

    public void SaveState(Stream output)
    {
        using var w = new BinaryWriter(output, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(_frames);
        w.Write(_rng);
        w.Write(_buttons);
        foreach (int v in _vars) w.Write(v);
        for (int ch = 0; ch < 2; ch++) { w.Write(_freq[ch]); w.Write(_vol[ch]); w.Write(_phase[ch]); }
        w.Write(_pixels);
        w.Write(_save);
    }

    public void LoadState(ReadOnlySpan<byte> data, int version)
    {
        const int Size = 8 + 4 + 1 + 26 * 4 + 2 * (4 + 4 + 8) + Width * Height + SaveBytes;
        if (version != 1 || data.Length != Size) throw new InvalidDataException("This Glimmer state does not fit this version of the plugin.");
        using var r = new BinaryReader(new MemoryStream(data.ToArray(), false));
        long frames = r.ReadInt64();
        uint rng = r.ReadUInt32();
        byte buttons = r.ReadByte();
        var vars = new int[26];
        for (int i = 0; i < 26; i++) vars[i] = r.ReadInt32();
        var freq = new int[2]; var vol = new int[2]; var phase = new double[2];
        for (int ch = 0; ch < 2; ch++)
        {
            freq[ch] = r.ReadInt32(); vol[ch] = r.ReadInt32(); phase[ch] = r.ReadDouble();
            if (freq[ch] is < 0 or > 8000 || vol[ch] is < 0 or > 15 || !(phase[ch] is >= 0 and < 1)) throw new InvalidDataException("This Glimmer state is damaged.");
        }
        var pixels = r.ReadBytes(Width * Height);
        if (pixels.Any(p => p > 15)) throw new InvalidDataException("This Glimmer state is damaged.");
        var save = r.ReadBytes(SaveBytes);
        // checked: now change the console
        (_frames, _rng, _buttons) = (frames, rng, buttons);
        vars.CopyTo(_vars, 0); freq.CopyTo(_freq, 0); vol.CopyTo(_vol, 0); phase.CopyTo(_phase, 0);
        pixels.CopyTo(_pixels, 0); save.CopyTo(_save, 0);
        Present();
    }

    public void Dispose() { }
}
