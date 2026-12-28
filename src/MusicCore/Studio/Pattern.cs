namespace MusicCore.Studio;

/// <summary>A pattern: <see cref="Rows"/> rows of one cell per track.</summary>
public sealed class Pattern
{
    readonly List<Cell[]> _tracks = [];

    /// <summary>An empty pattern.</summary>
    public Pattern(int rows, int tracks)
    {
        Rows = Math.Clamp(rows, 1, Song.MaxRows);
        AddTracks(tracks);
    }

    /// <summary>Rows in the pattern.</summary>
    public int Rows { get; private set; }
    /// <summary>Tracks in the pattern.</summary>
    public int Tracks => _tracks.Count;

    /// <summary>The cell of <paramref name="track"/> at <paramref name="row"/>.</summary>
    public Cell this[int track, int row]
    {
        get => _tracks[track][row];
        set => _tracks[track][row] = value;
    }

    /// <summary>Adds <paramref name="n"/> empty tracks at the end.</summary>
    public void AddTracks(int n)
    {
        for (int i = 0; i < n; i++)
        {
            var t = new Cell[Rows];
            Array.Fill(t, Cell.Empty);
            _tracks.Add(t);
        }
    }

    /// <summary>Removes <paramref name="n"/> tracks from <paramref name="first"/>.</summary>
    public void RemoveTracks(int first, int n) => _tracks.RemoveRange(first, n);

    /// <summary>Changes the row count (rows past the end are dropped, new rows are empty).</summary>
    public void Resize(int rows)
    {
        rows = Math.Clamp(rows, 1, Song.MaxRows);
        for (int t = 0; t < _tracks.Count; t++)
        {
            var old = _tracks[t];
            var n = new Cell[rows];
            Array.Fill(n, Cell.Empty);
            Array.Copy(old, n, Math.Min(rows, old.Length));
            _tracks[t] = n;
        }
        Rows = rows;
    }
}
