using System.Globalization;
using NesCore;

namespace NesEmu;

/// <summary>
/// Tools > RAM Search of both desktop apps without its controls: the scan choices, the search with its live values and the
/// highlight of a value that just changed, the address list's edits, and every text the window shows. The windows only draw
/// it and pass on what was typed. Call from the UI thread; it takes the emulation lock where it reads or writes the console.
/// </summary>
public sealed class RamSearchModel
{
    /// <summary>The comparisons of a first scan.</summary>
    public static readonly (string Label, ScanCompare Cmp)[] FirstKinds =
    [
        ("Exact value", ScanCompare.Equal), ("Unknown initial value", ScanCompare.Unknown), ("Greater than…", ScanCompare.Greater),
        ("Less than…", ScanCompare.Less), ("Between…", ScanCompare.Between), ("Not equal to…", ScanCompare.NotEqual),
    ];

    /// <summary>The comparisons of a next scan.</summary>
    public static readonly (string Label, ScanCompare Cmp)[] NextKinds =
    [
        ("Exact value", ScanCompare.Equal), ("Not equal to…", ScanCompare.NotEqual), ("Greater than…", ScanCompare.Greater), ("Less than…", ScanCompare.Less),
        ("Between…", ScanCompare.Between), ("Increased", ScanCompare.Increased), ("Decreased", ScanCompare.Decreased),
        ("Increased by…", ScanCompare.IncreasedBy), ("Decreased by…", ScanCompare.DecreasedBy), ("Changed", ScanCompare.Changed),
        ("Unchanged", ScanCompare.Unchanged), ("Equal to first scan", ScanCompare.EqualToFirst), ("Different from first scan", ScanCompare.NotEqualToFirst),
    ];

    /// <summary>The value sizes and byte orders.</summary>
    public static readonly (string Label, int Size, bool BE)[] Sizes =
    [
        ("1 byte", 1, false), ("2 bytes (little endian)", 2, false), ("2 bytes (big endian)", 2, true), ("3 bytes (little endian)", 3, false),
        ("3 bytes (big endian)", 3, true), ("4 bytes (little endian)", 4, false), ("4 bytes (big endian)", 4, true),
    ];

    /// <summary>Every format an address-list row can be read as (the Type column), in the order the column lists them.</summary>
    public static readonly RamFormat[] AllFormats = [.. Sizes.SelectMany(s => FormatsFor(s.Size, s.BE))];

    // ---- the tips of the window's controls (one wording for both apps)
    public const string UndoTip = "Back to the previous result.";
    public const string ResetTip = "Forget the search.";
    public const string KindTip = "How each address's value is compared: with the values typed, or with its value at the last scan.";
    public const string SizeTip = "How many bytes make one value, and their order.";
    public const string SignedTip = "Read values as signed numbers (-128 to 127 for one byte).";
    public const string BcdTip = "Read values as decimal digits, one per nibble, as many games keep scores.";
    public const string HexTip = "Type and show values in hexadecimal.";
    public const string PrgTip = "Search the cartridge's work RAM at $6000-$7FFF as well as the console's RAM.";
    public const string FirstTip = "Start a search: every address that matches is a result (Enter).";
    public const string NextTip = "Keep only the results that still match (Enter).";
    public const string ValueTip = "The value to compare with; prefix $ for hex.";
    public const string AddResultsTip = "Put the selected results in the address list (Enter or double-click).";
    public const string AddAddressTip = "Put the address typed beside it in the address list (Enter).";
    public const string ToCheatTip = "Add the selected rows to the game's cheat list as RAM codes (NES games).";
    public const string RemoveTip = "Remove the selected rows from the address list (Delete).";
    public const string AddressBoxTip = "A hex address, e.g. 075A.";
    public static readonly string[] ResultColumnTips =
        ["Where the value is in memory.", "The value now, updated while the game runs.", "The value at the last scan.", "The value at the first scan."];
    public const string FreezeTip = "Tick to hold the value: it is written back at the start of every frame.";
    public const string DescriptionTip = "Your name for the value; double-click to edit.";
    public const string TypeTip = "How the value is read: its size, byte order and number format.";
    public const string EditValueTip = "The value now; type a new one to write it into memory.";

    readonly EmulatorHost _host;
    byte[] _snap = [];
    int[] _flash = []; // per search-space index: refreshes left to highlight a live change
    bool[] _rowDirty = [];
    readonly Dictionary<WatchEntry, long> _values = [];
    object? _cart;
    int _kind;

    public RamSearchModel(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
        _cart = Game;
    }

    Nes Nes => _host.Nes;

    /// <summary>The search, or null before the first scan.</summary>
    public RamSearch? Search { get; private set; }

    /// <summary>A search is under way (a first scan was made).</summary>
    public bool Active => Search is { Active: true };

    public bool CanUndo => Search is { CanUndo: true };

    /// <summary>The status line: the last message, or the hint of what to do next.</summary>
    public string Status { get; set; } = "";

    /// <summary>The results line ("12 results after scan 2"), empty without a search.</summary>
    public string Info => Search is { Active: true } s ? $"{s.Count:N0} {(s.Count == 1 ? "result" : "results")} after scan {s.ScanCount}" : "";

    /// <summary>The value size (an index into <see cref="Sizes"/>); fixed while a search is under way.</summary>
    public int SizeIndex { get; set; }

    public bool Signed { get; set; }

    public bool Bcd { get; set; }

    /// <summary>Values typed and shown in hexadecimal.</summary>
    public bool Hex { get; set; }

    /// <summary>NES: the search covers the cartridge's work RAM too.</summary>
    public bool IncludePrgRam { get; set; }

    /// <summary>The comparisons offered now: a first scan's, or a next scan's once a search is under way.</summary>
    public IReadOnlyList<(string Label, ScanCompare Cmp)> Kinds => Active ? NextKinds : FirstKinds;

    /// <summary>The comparison picked (an index into <see cref="Kinds"/>).</summary>
    public int KindIndex { get => Math.Clamp(_kind, 0, Kinds.Count - 1); set => _kind = value; }

    public ScanCompare Compare => Kinds[KindIndex].Cmp;

    /// <summary>The comparison needs the first value box.</summary>
    public bool NeedsValue => Compare is ScanCompare.Equal or ScanCompare.NotEqual or ScanCompare.Greater or ScanCompare.Less
        or ScanCompare.GreaterOrEqual or ScanCompare.LessOrEqual or ScanCompare.Between or ScanCompare.IncreasedBy or ScanCompare.DecreasedBy;

    /// <summary>The comparison needs the second value box (Between).</summary>
    public bool NeedsSecondValue => Compare == ScanCompare.Between;

    /// <summary>The first scan button's text: it starts a new search once one is under way.</summary>
    public string FirstButton => Active ? "New scan" : "First scan";

    /// <summary>The PRG-RAM choice applies: a NES game, before a search.</summary>
    public bool PrgRamChoice => _host.NesActive && !Active;

    /// <summary>The format the choices make.</summary>
    public RamFormat Format
    {
        get
        {
            var s = Sizes[Math.Clamp(SizeIndex, 0, Sizes.Length - 1)];
            return new RamFormat(s.Size, Signed && !Bcd, s.BE, Bcd);
        }
    }

    /// <summary>The three formats of one size: unsigned, signed and BCD.</summary>
    public static IEnumerable<RamFormat> FormatsFor(int size, bool be)
    {
        yield return new RamFormat(size, false, be);
        yield return new RamFormat(size, true, be);
        yield return new RamFormat(size, false, be, true);
    }

    /// <summary>The running game's cartridge, whichever console runs it.</summary>
    object? Game => _host.NesActive ? Nes.Cart : _host.GameImage;

    /// <summary>Keeps the same comparison (by its words) when the list changes between a first and a next scan.</summary>
    void KeepKind(IReadOnlyList<(string Label, ScanCompare Cmp)> before)
    {
        string label = before[Math.Clamp(_kind, 0, before.Count - 1)].Label;
        int i = Kinds.ToList().FindIndex(k => k.Label == label);
        _kind = Math.Max(0, i);
    }

    bool ParseValues(RamFormat fmt, string text1, string text2, out long v1, out long v2)
    {
        v1 = v2 = 0;
        if (NeedsValue && !fmt.TryParse(text1, Hex, out v1)) { Status = $"Enter a valid value ({fmt}: {fmt.Range.min}..{fmt.Range.max}; prefix $ for hex)."; return false; }
        if (NeedsSecondValue && !fmt.TryParse(text2, Hex, out v2)) { Status = "Enter the upper bound of the range."; return false; }
        return true;
    }

    /// <summary>The first scan button: a first scan, or with a search under way a new search. False when nothing was done
    /// (<see cref="Status"/> says why).</summary>
    public bool First(string value1, string value2)
    {
        if (!_host.IsLoaded) { Status = "Load a ROM first."; return false; }
        if (Active) { Reset(); return true; }
        var fmt = Format;
        if (!ParseValues(fmt, value1, value2, out long v1, out long v2)) return false;
        var before = Kinds;
        lock (_host.EmuLock)
        {
            Search = _host.NesActive ? RamSearch.ForNes(Nes, IncludePrgRam && Nes.Cart != null) : RamSearch.ForCore(_host.Core);
            Search.FirstScan(fmt, Compare, v1, v2);
            _snap = Search.Capture();
        }
        _flash = new int[_snap.Length];
        _cart = Game;
        KeepKind(before);
        AfterScan();
        return true;
    }

    /// <summary>The next scan button: keeps the results that still match.</summary>
    public bool Next(string value1, string value2)
    {
        if (Search is not { Active: true } s) return false;
        if (!ParseValues(s.Format, value1, value2, out long v1, out long v2)) return false;
        lock (_host.EmuLock) { s.NextScan(Compare, v1, v2); _snap = s.Capture(); }
        AfterScan();
        return true;
    }

    /// <summary>Back to the previous result.</summary>
    public bool Undo()
    {
        if (Search == null || !Search.Undo()) return false;
        AfterScan();
        return true;
    }

    /// <summary>Forgets the search.</summary>
    public void Reset()
    {
        var before = Kinds;
        Search?.Reset();
        Search = null;
        KeepKind(before);
        Status = "Search reset.";
    }

    void AfterScan() => Status = Search is { Count: 0 } ? "No matches. Undo, or Reset and start a new scan." : "";

    // ------------------------------------------------------------------ the results

    /// <summary>Results of the search (0 without one).</summary>
    public int Count => Search?.Count ?? 0;

    string Fmt(long v) => Search == null ? "" : Search.Format.Format(v, Hex);

    /// <summary>The address column of result <paramref name="k"/>.</summary>
    public string AddressText(int k) => Search == null || k >= Search.Count ? "" : "$" + Search.Address(k).ToString("X4", CultureInfo.InvariantCulture);

    /// <summary>The value columns of result <paramref name="k"/>: now, at the last scan and at the first.</summary>
    public (string Now, string Previous, string First) Values(int k)
    {
        var s = Search;
        if (s == null || k >= s.Count) return ("", "", "");
        return (Fmt(s.ValueIn(k, _snap)), Fmt(s.Previous(k)), Fmt(s.First(k)));
    }

    /// <summary>Result <paramref name="k"/>'s value changed within the last half second (drawn highlighted).</summary>
    public bool Flashing(int k)
    {
        int i = SpaceIndex(k);
        return i >= 0 && i < _flash.Length && _flash[i] > 0;
    }

    /// <summary>Result <paramref name="k"/> must be drawn again after the last <see cref="Tick"/> (its value or its highlight changed).</summary>
    public bool RowChanged(int k)
    {
        int i = SpaceIndex(k);
        return i >= 0 && i < _rowDirty.Length && _rowDirty[i];
    }

    // the search-space index of result k (ToCpu is monotonic, so it is inverted through the regions)
    int SpaceIndex(int k)
    {
        var s = Search;
        if (s == null || k < 0 || k >= s.Count) return -1;
        int a = s.Address(k);
        foreach (var r in s.Regions) if (a >= r.CpuBase && a < r.CpuBase + r.Length) return r.Start + a - r.CpuBase;
        return -1;
    }

    /// <summary>The live refresh, once per frame: reads the values of the results and of the address list under the lock, and
    /// notes which changed. A different game forgets the search. True when the game changed (the windows rebuild their lists).</summary>
    public bool Tick()
    {
        bool gameChanged = Game != _cart;
        if (gameChanged)
        {
            if (_cart != null) { Search?.Reset(); Search = null; }
            _cart = Game;
        }
        byte[]? snap = null;
        lock (_host.EmuLock)
        {
            if (Search is { Active: true }) snap = Search.Capture();
            _values.Clear();
            foreach (var e in Nes.Watch.Items) _values[e] = WatchList.Read(_host.Core, e);
        }
        if (snap != null)
        {
            if (_flash.Length != snap.Length) _flash = new int[snap.Length];
            if (_rowDirty.Length != snap.Length) _rowDirty = new bool[snap.Length];
            for (int i = 0; i < snap.Length; i++)
            {
                bool changed = i < _snap.Length && snap[i] != _snap[i];
                bool wasLit = _flash[i] > 0;
                if (_flash[i] > 0) _flash[i]--;
                if (changed) _flash[i] = 30; // ~0.5 s highlight at 60 Hz
                _rowDirty[i] = changed || (wasLit && _flash[i] == 0);
            }
            _snap = snap;
        }
        if (string.IsNullOrEmpty(Status) && Search == null)
            Status = _host.IsLoaded ? "Pick a value type and scan type, then press First Scan. Change the value in the game and press Next Scan." : "Load a ROM first.";
        return gameChanged;
    }

    // ------------------------------------------------------------------ the address list

    /// <summary>The address list (the running game's watch list, saved with the game).</summary>
    public IReadOnlyList<WatchEntry> Entries => Nes.Watch.Items;

    /// <summary>Row <paramref name="e"/>'s value as the last <see cref="Tick"/> read it, in its format.</summary>
    public string ValueText(WatchEntry e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return _values.TryGetValue(e, out long v) ? e.Format.Format(v, e.Hex) : "";
    }

    /// <summary>The address column of a row.</summary>
    public static string AddressText(WatchEntry e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return "$" + e.Address.ToString("X4", CultureInfo.InvariantCulture);
    }

    void Add(int address, RamFormat fmt)
    {
        lock (_host.EmuLock) Nes.Watch.Add(address, fmt, "", Hex);
    }

    /// <summary>Puts results (their indices, at most 200) in the address list.</summary>
    public void AddResults(IEnumerable<int> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        if (Search == null) return;
        foreach (int k in results.Take(200)) if (k >= 0 && k < Search.Count) Add(Search.Address(k), Search.Format);
        _host.WatchChanged();
    }

    /// <summary>Puts the hex address typed in the address list, in the format the choices make. False (with the status) when
    /// it is not an address.</summary>
    public bool AddAddress(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!int.TryParse(text.Trim().TrimStart('$'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int a) || a < 0 || (a > 0xFFFF && _host.Core is Nes))
        { Status = "Enter an address in hex, e.g. 075A."; return false; }
        Add(a, Format);
        _host.WatchChanged();
        return true;
    }

    /// <summary>Removes rows from the address list.</summary>
    public void Remove(IEnumerable<WatchEntry> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var sel = rows.ToList();
        if (sel.Count == 0) return;
        lock (_host.EmuLock) foreach (var e in sel) Nes.Watch.Items.Remove(e);
        _host.WatchChanged();
    }

    /// <summary>Adds rows to the NES game's cheat list as RAM codes; the status says how many.</summary>
    public void ToCheats(IEnumerable<WatchEntry> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var sel = rows.ToList();
        if (sel.Count == 0) { Status = "Select address-list rows first."; return; }
        if (!_host.NesActive) { Status = "Cheat codes are for NES games only."; return; }
        int n = 0;
        lock (_host.EmuLock) foreach (var e in sel) n += Nes.Watch.ExportCheats(Nes, e);
        _host.CheatsChanged();
        Status = n == 0 ? "Nothing exported (only RAM/PRG-RAM addresses can become cheats)." : $"Added {n} RAM cheat code(s) to Tools > Cheats.";
    }

    /// <summary>The Freeze column: holds the row's value (written back at the start of every frame).</summary>
    public void SetFrozen(WatchEntry e, bool frozen)
    {
        ArgumentNullException.ThrowIfNull(e);
        lock (_host.EmuLock) Nes.Watch.SetFrozen(_host.Core, e, frozen);
        _host.WatchChanged();
    }

    /// <summary>The Description column.</summary>
    public void SetDescription(WatchEntry e, string text)
    {
        ArgumentNullException.ThrowIfNull(e);
        lock (_host.EmuLock) e.Description = text ?? "";
        _host.WatchChanged();
    }

    /// <summary>The Type column, by the format's name; a frozen row keeps holding its value in the new format.</summary>
    public void SetFormat(WatchEntry e, string name)
    {
        ArgumentNullException.ThrowIfNull(e);
        var f = AllFormats.FirstOrDefault(x => x.ToString() == name);
        if (f.Size == 0) return;
        lock (_host.EmuLock)
        {
            e.Format = f;
            if (e.Frozen) Nes.Watch.SetFrozen(_host.Core, e, true);
        }
        _host.WatchChanged();
    }

    /// <summary>The Value column: writes the value typed into memory (and holds it when the row is frozen). False (with the
    /// status) when it is not a value of the row's format.</summary>
    public bool SetValue(WatchEntry e, string text)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (!e.Format.TryParse(text ?? "", e.Hex, out long v)) { Status = $"Invalid value for {e.Format} ({e.Format.Range.min}..{e.Format.Range.max})."; return false; }
        lock (_host.EmuLock)
        {
            WatchList.Poke(_host.Core, e, v);
            if (e.Frozen) e.FrozenValue = v;
        }
        _host.WatchChanged();
        return true;
    }

    /// <summary>Shows rows' values in hex, or back in decimal.</summary>
    public void ToggleHex(IEnumerable<WatchEntry> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        foreach (var e in rows) e.Hex = !e.Hex;
        _host.WatchChanged();
    }

    /// <summary>NES: a debugger watchpoint on writes to each row; the status says so, or that the debugger must be open.</summary>
    public void BreakOnWrite(IEnumerable<WatchEntry> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        foreach (var e in rows)
            lock (_host.EmuLock)
            {
                var d = _host.NesActive ? Nes.Debugger : null;
                if (d == null) { Status = "Open the debugger first (Debug > Debugger) to use watchpoints."; return; }
                d.AddWatchpoint((ushort)e.Address, (ushort)(e.Address + e.Format.Size - 1), false, true);
                Status = $"Watchpoint added for writes to ${e.Address:X4}; emulation pauses in the debugger when it is written.";
            }
    }

    /// <summary>The selftests' demonstration, first part: an unknown-value first scan.</summary>
    public void DemoFirst()
    {
        KindIndex = Array.FindIndex(FirstKinds, k => k.Cmp == ScanCompare.Unknown);
        First("", "");
    }

    /// <summary>The selftests' demonstration, second part (after frames ran): a Changed next scan, four results in the list and
    /// the first frozen.</summary>
    public void DemoNext()
    {
        KindIndex = Array.FindIndex(NextKinds, k => k.Cmp == ScanCompare.Changed);
        Next("", "");
        if (Search == null) return;
        AddResults(Enumerable.Range(0, Math.Min(4, Search.Count)));
        lock (_host.EmuLock)
            if (Nes.Watch.Items.Count > 0) { Nes.Watch.SetFrozen(_host.Core, Nes.Watch.Items[0], true); Nes.Watch.Items[0].Description = "demo (frozen)"; }
        _host.WatchChanged();
    }
}
