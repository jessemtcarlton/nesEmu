namespace MusicCore.Studio;

/// <summary>
/// Plays a <see cref="Song"/>: the sequencer (rows, ticks, effects, the order) turns the cells into one <see cref="Voice"/> per
/// track and tick, each chip's <see cref="ChipDriver"/> turns those into register writes, and the mixer adds the chips up with
/// their volume and pan. Deterministic: the same song gives the same writes and the same samples.
/// </summary>
public sealed class SongPlayer
{
    readonly Song _song;
    readonly SoundChip[] _chips;
    ChipDriver[] _drivers = [];
    readonly Track[] _tracks;
    readonly int[] _firstTrack;
    readonly Voice[] _voices;
    double _untilTick;
    int _order, _row, _tick, _speed;
    int _jump = -1, _break = -1;

    struct Track
    {
        public double Note, Offset;
        public Instrument? Instrument;
        public double Volume;
        public bool On, Trigger;
        public int NoteTick;
        public char Effect;
        public int Param;
        public int VibratoPhase;
    }

    /// <summary>A player for <paramref name="song"/>, at the start of its order. The song's chips are made here; changes to the
    /// song's chips need a new player (changes to cells, instruments and the mixer are heard at once).</summary>
    public SongPlayer(Song song)
    {
        ArgumentNullException.ThrowIfNull(song);
        _song = song;
        _chips = [.. song.Chips.Select(c => SoundChips.Create(c.Kind, c.Variant, c.ClockHz))];
        _tracks = new Track[song.TrackCount];
        _voices = new Voice[_tracks.Length];
        _firstTrack = [.. song.Chips.Select((_, i) => song.FirstTrack(i))];
        Restart(0, 0);
    }

    /// <summary>The chips, in the song's order.</summary>
    public IReadOnlyList<SoundChip> Chips => _chips;
    /// <summary>The drivers, in the song's order.</summary>
    public IReadOnlyList<ChipDriver> Drivers => _drivers;
    /// <summary>The order entry playing.</summary>
    public int OrderIndex => _order;
    /// <summary>The row playing.</summary>
    public int Row => _row;
    /// <summary>The tick within the row (0: the row's cells are read on the next <see cref="Tick"/>).</summary>
    public int RowTick => _tick;
    /// <summary>Told every register write the drivers make (chip index, register, value); set before <see cref="Restart"/> to see
    /// the set-up writes too.</summary>
    public Action<int, int, byte>? Tap { get; set; }
    /// <summary>Times the song has come back to its loop point.</summary>
    public int Loops { get; private set; }
    /// <summary>Ticks played.</summary>
    public long Ticks { get; private set; }
    /// <summary>Samples rendered.</summary>
    public long Samples { get; private set; }
    /// <summary>The voice each track played on the last tick (the studio's display).</summary>
    public ReadOnlySpan<Voice> LastVoices => _voices;

    /// <summary>Back to power-on, then the song from order entry <paramref name="order"/>, row <paramref name="row"/>.</summary>
    public void Restart(int order, int row)
    {
        foreach (var c in _chips) c.Reset();
        // new drivers: their memory of what each register holds starts again with the chips
        _drivers = new ChipDriver[_chips.Length];
        for (int i = 0; i < _chips.Length; i++)
        {
            int chip = i;
            _drivers[i] = ChipDriver.Create(_chips[i], _song.Chips[i].Variant, _song.Instruments);
            _drivers[i].Tap = (r, v) => Tap?.Invoke(chip, r, v);
        }
        foreach (var d in _drivers) d.Start();
        Array.Clear(_tracks);
        _order = Math.Clamp(order, 0, Math.Max(0, _song.Order.Count - 1));
        _row = Math.Max(0, row);
        _tick = 0;
        _speed = Math.Max(1, _song.Speed);
        _jump = _break = -1;
        _untilTick = 0;
        Loops = 0;
        Ticks = 0;
        Samples = 0;
    }

    /// <summary>One tick: the row's cells on its first tick, the effects and envelopes, then every driver's writes.</summary>
    public void Tick()
    {
        var pattern = _song.PatternAt(_order);
        if (pattern != null && _row >= pattern.Rows) _row = 0;
        if (_tick == 0 && pattern != null) ReadRow(pattern);
        for (int t = 0; t < _tracks.Length; t++) Step(t);
        for (int c = 0; c < _drivers.Length; c++)
        {
            var d = _drivers[c];
            for (int k = 0; k < d.Tracks.Count; k++) d.Update(k, _voices[_firstTrack[c] + k]);
            d.EndTick();
        }
        Ticks++;
        if (++_tick >= _speed) { _tick = 0; NextRow(pattern); }
    }

    void ReadRow(Pattern p)
    {
        for (int t = 0; t < _tracks.Length && t < p.Tracks; t++)
        {
            var cell = p[t, _row];
            ref var tr = ref _tracks[t];
            if (cell.Instrument >= 0) tr.Instrument = _song.InstrumentAt(cell.Instrument) ?? tr.Instrument;
            if (cell.Note is >= 1 and <= 96)
            {
                tr.Note = cell.Note; tr.Offset = 0; tr.On = true; tr.Trigger = true; tr.NoteTick = 0; tr.VibratoPhase = 0;
                tr.Instrument ??= _song.InstrumentAt(0);
                tr.Volume = 15;
            }
            else if (cell.Note == Cell.Off) tr.On = false;
            if (cell.Volume >= 0) tr.Volume = cell.Volume;
            tr.Effect = cell.Effect; tr.Param = cell.Param;
            switch (cell.Effect)
            {
                case 'F' when cell.Param > 0: _speed = cell.Param; break;
                case 'B': _jump = cell.Param; break;
                case 'D': _break = cell.Param; break;
            }
        }
    }

    void Step(int t)
    {
        ref var tr = ref _tracks[t];
        int x = tr.Param >> 4, y = tr.Param & 0xF;
        double arp = 0, vib = 0;
        switch (tr.Effect)
        {
            case '0' when tr.Param != 0: arp = (_tick % 3) switch { 1 => x, 2 => y, _ => 0 }; break;
            case '1' when _tick > 0: tr.Offset += tr.Param / 16.0; break;
            case '2' when _tick > 0: tr.Offset -= tr.Param / 16.0; break;
            case '4':
                tr.VibratoPhase += x;
                vib = y / 16.0 * Math.Sin(tr.VibratoPhase * Math.PI / 32);
                break;
            case 'A' when _tick > 0: tr.Volume = Math.Clamp(tr.Volume + x / 16.0 - y / 16.0, 0, 15); break;
        }
        var (chip, k) = _song.Locate(t);
        var inst = tr.Instrument;
        double env = inst?.EnvelopeAt(tr.NoteTick) ?? 15;
        _voices[t] = new Voice
        {
            On = tr.On && inst != null,
            Trigger = tr.Trigger,
            Note = Math.Clamp(tr.Note + tr.Offset + arp + vib + (inst?.ArpeggioAt(tr.NoteTick) ?? 0), 1, 96),
            Volume = tr.Volume / 15 * env / 15 * _song.Chips[chip].TrackVolume[k],
            Instrument = inst,
        };
        tr.Trigger = false;
        if (tr.On) tr.NoteTick++;
    }

    void NextRow(Pattern? p)
    {
        if (_jump >= 0 || _break >= 0)
        {
            int to = _jump >= 0 ? _jump : _order + 1;
            _row = _break >= 0 ? _break : 0;
            _jump = _break = -1;
            GoTo(to);
            return;
        }
        if (p == null || ++_row >= p.Rows) { _row = 0; GoTo(_order + 1); }
    }

    void GoTo(int order)
    {
        if (order >= _song.Order.Count || order < 0)
        {
            Loops++;
            order = Math.Clamp(_song.LoopOrder, 0, Math.Max(0, _song.Order.Count - 1));
        }
        _order = order;
    }

    /// <summary>Renders <paramref name="stereo"/> (left, right, ...) at <see cref="SoundChip.Rate"/>, ticking as time passes.</summary>
    public void Render(Span<float> stereo)
    {
        double perTick = SoundChip.Rate / Math.Clamp(_song.TickHz, 1, 1000);
        ApplyMutes();
        for (int i = 0; i + 1 < stereo.Length; i += 2)
        {
            if (_untilTick <= 0) { Tick(); _untilTick += perTick; }
            _untilTick -= 1;
            float l = 0, r = 0;
            for (int c = 0; c < _chips.Length; c++)
            {
                _chips[c].Sample(out float cl, out float cr);
                var sc = _song.Chips[c];
                if (sc.Muted) continue;
                float pan = Math.Clamp(sc.Pan, -1, 1);
                l += cl * sc.Volume * Math.Min(1, 1 - pan);
                r += cr * sc.Volume * Math.Min(1, 1 + pan);
            }
            stereo[i] = l; stereo[i + 1] = r;
            Samples++;
        }
    }

    /// <summary>Takes the song's track mutes to the chips' channel mutes.</summary>
    void ApplyMutes()
    {
        for (int c = 0; c < _chips.Length; c++)
        {
            int mask = 0;
            var sc = _song.Chips[c];
            var layout = _drivers[c].Tracks;
            for (int k = 0; k < layout.Count && k < sc.TrackMuted.Length; k++) if (sc.TrackMuted[k]) mask |= 1 << layout[k].ChipChannel;
            _chips[c].MuteMask = mask;
        }
    }
}
