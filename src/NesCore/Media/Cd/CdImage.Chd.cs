using System.Globalization;

namespace NesCore.Media;

/// <summary>
/// A disc in a CHD: the tracks come from the "CHT2" metadata entries (or the older "CHTR"), the sectors from the CHD's frames.
/// Each frame is 2448 bytes (the sector's 2352, or its 2048 / 2336 for a cooked track, at the frame's start, then 96 bytes of
/// subcode); each track's frames are padded to a multiple of four; a pregap whose type starts with "V" is stored with the
/// track (its FRAMES count it), otherwise it is silence not in the file, as is a POSTGAP; audio samples are big-endian. Laid
/// out this way a CHD gives the same sectors, table of contents and identity as the cue sheet it was made from.
/// </summary>
public sealed partial class CdImage
{
    /// <summary>Opens a CHD made by chdman's createcd from a seekable stream (the image owns it).</summary>
    public static CdImage FromChd(string name, Stream stream)
    {
        var streams = new Stream?[1];
        try
        {
            var view = new ChdStream(stream);
            streams[0] = view;
            var chd = view.Chd;
            if (chd.UnitBytes != ChdFile.CdFrameBytes) throw new InvalidDataException($"{name} is not a CD image (it is a hard disk or other CHD).");
            var tracks = ChdTracks(chd, name, out int leadOut);
            return new CdImage(name, tracks, leadOut, [name], [view.Length], _ => throw new InvalidDataException(name + " was closed"), streams);
        }
        catch
        {
            streams[0]?.Dispose();
            throw;
        }
    }

    static CdTrack[] ChdTracks(ChdFile chd, string name, out int leadOut)
    {
        var entries = chd.Metadata.Where(m => m.Tag is "CHT2" or "CHTR").ToList();
        if (entries.Count == 0)
        {
            string other = chd.Metadata.Any(m => m.Tag == "CHGT") ? " (a GD-ROM)" : chd.Metadata.Any(m => m.Tag == "CHCD") ? " (an old binary track table)" : "";
            throw new InvalidDataException($"{name} has no CD track table{other} that BeamRacer reads.");
        }
        var list = new List<CdTrack>();
        long frame = 0, lba = 0;
        foreach (var m in entries)
        {
            var f = Fields(m.Text);
            int number = Int(f, "TRACK", name), frames = Int(f, "FRAMES", name);
            int pregap = f.ContainsKey("PREGAP") ? Int(f, "PREGAP", name) : 0, postgap = f.ContainsKey("POSTGAP") ? Int(f, "POSTGAP", name) : 0;
            string type = f.GetValueOrDefault("TYPE", "");
            bool pregapStored = f.GetValueOrDefault("PGTYPE", "").StartsWith('V');
            (CdTrackType kind, int size) = type switch
            {
                "AUDIO" => (CdTrackType.Audio, RawSectorSize),
                "MODE1_RAW" => (CdTrackType.Mode1, RawSectorSize),
                "MODE1" => (CdTrackType.Mode1, UserDataSize),
                "MODE2_RAW" => (CdTrackType.Mode2, RawSectorSize),
                "MODE2" or "MODE2_FORM_MIX" => (CdTrackType.Mode2, 2336),
                _ => throw new InvalidDataException($"{name}: track {number} is of type {type}, which BeamRacer does not read."),
            };
            // the identity writes the track count in one byte: more than 99 tracks cannot be named (the boot sector would move)
            if (number != list.Count + 1 || number > MaxTracks || frames < 0 || pregap < 0 || postgap < 0 || pregapStored && pregap > frames)
                throw new InvalidDataException($"{name}: the CD track table is damaged or has more than {MaxTracks} tracks (track {number}).");
            int stored = frames;
            int inTrack = frames - (pregapStored ? pregap : 0); // sectors from INDEX 01 on
            long start = lba + pregap;
            long end = start + inTrack + postgap;
            if (end > MaxSectors || (frame + frames) * ChdFile.CdFrameBytes > chd.LogicalBytes)
                throw new InvalidDataException($"{name}: the CD track table does not fit the CHD (track {number}).");
            long firstStored = pregapStored ? lba : start;
            list.Add(new CdTrack
            {
                Number = number, Type = kind, Control = kind != CdTrackType.Audio ? 4 : 0, Start = (int)start, Length = (int)(end - start),
                Pregap = pregap, File = 0, SectorSize = size, Stride = ChdFile.CdFrameBytes,
                FileOffset = (frame + (pregapStored ? pregap : 0)) * ChdFile.CdFrameBytes,
                FileLba = (int)firstStored, FileEndLba = (int)(firstStored + stored),
                SwapSamples = kind == CdTrackType.Audio,
            });
            frame += (frames + 3) & ~3; // each track's frames are padded to a multiple of four
            lba = end;
        }
        leadOut = (int)lba;
        return [.. list];
    }

    static Dictionary<string, string> Fields(string text)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int c = part.IndexOf(':', StringComparison.Ordinal);
            if (c > 0) d[part[..c]] = part[(c + 1)..];
        }
        return d;
    }

    static int Int(Dictionary<string, string> f, string key, string name) =>
        f.TryGetValue(key, out var v) && int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n <= MaxSectors
            ? n : throw new InvalidDataException($"{name}: the CD track table is damaged ({key}).");

    /// <summary>The CHD's data as a read-only stream, so the cue sheet reader's track code reads it like a .bin.</summary>
    sealed class ChdStream(Stream file) : Stream
    {
        // a disc's frames are its sectors, its tracks padded to four frames each: a CHD bigger than that is no disc
        readonly ChdFile _chd = ChdFile.Open(file, (long)(MaxSectors + 4 * MaxTracks) * ChdFile.CdFrameBytes);
        long _pos;
        public ChdFile Chd => _chd;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _chd.LogicalBytes;
        public override long Position { get => _pos; set => _pos = value; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            if (_pos < 0 || _pos >= Length) return 0;
            int n = (int)Math.Min(buffer.Length, Length - _pos);
            _chd.Read(_pos, buffer[..n]);
            _pos += n;
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) =>
            _pos = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => _pos + offset, _ => Length + offset };
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) _chd.Dispose();
            base.Dispose(disposing);
        }
    }
}
