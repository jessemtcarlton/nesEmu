using NesCore.Nsf;
using NesCore.Systems;

namespace NesCore.Music;

/// <summary>
/// NSF / NSFe tracks for the music player's playlists: a private NES with the NSF cartridge (the same driver stub, bankswitching
/// and expansion chips as the NSF player, <see cref="NsfMapper"/>), started on a song by a power cycle. The fade and the end of the
/// track are the playlist's (<see cref="MusicPlayer"/>); a single NSF file opened by itself still plays in the NES core's own
/// player with its channel switches and scan (<see cref="NsfPlayer"/>).
/// </summary>
public sealed class NsfEngine : MusicEngine
{
    readonly byte[] _data;
    readonly NsfFile _file;
    Nes _nes = new();
    readonly float[] _buf = new float[4096];

    public NsfEngine(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data;
        var cart = Cartridge.FromNsf(_nes, data);
        _file = cart.Nsf!;
        Tags.Format = _file.IsNsfe ? "NSFe" : _file.Version >= 2 ? "NSF2" : "NSF";
        Tags.System = ConsoleSystem.Nes;
        Tags.Title = _file.Title; Tags.Game = _file.Title; Tags.Artist = _file.Artist; Tags.Copyright = _file.Copyright;
        Tags.Ripper = _file.Ripper; Tags.Comment = _file.Text;
        var chips = Enum.GetValues<NsfChips>().Where(c => c is not (NsfChips.None or NsfChips.Vt02) && (_file.Chips & c) != 0).Select(c => c.ToString());
        Tags.Chips = string.Join(" + ", new[] { "2A03" }.Concat(chips));
    }

    public override int TrackCount => Math.Max(1, _file.SongCount);
    public override int DefaultTrack => _file.StartSong;
    public override IReadOnlyList<int> PlayOrder => _file.PlayOrder();
    public override MusicTrackInfo Track(int track) =>
        new(_file.TrackLabels.Length > track && !string.IsNullOrWhiteSpace(_file.TrackLabels[track]) ? _file.TrackLabels[track]! : "",
            _file.TrackTime(track), _file.TrackFade(track));

    protected override void StartTrack(int track)
    {
        // a fresh console each time: a restart sounds the same (the APU's filters and frame phase start over)
        _nes = new Nes();
        _nes.LoadCartridge(Cartridge.FromNsf(_nes, _data));
        _nes.Apu.SampleRate = OutputRate;
        ((NsfMapper)_nes.Mapper).Song = track;
        _nes.PowerOn();
        _nes.Apu.OutputGain = 1f;
        _nes.Apu.ClearAudioBuffer();
    }

    protected override void Generate()
    {
        _nes.RunFrame();
        int n;
        while ((n = _nes.Apu.ReadSamples(_buf)) > 0)
            for (int i = 0; i < n; i++) EmitOutput(_buf[i], _buf[i]);
    }
}
