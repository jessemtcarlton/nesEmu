using NesCore.Firmware;
using NesCore.Systems;

namespace NesEmu;

// The library's BIOS / firmware: the folder is scanned for known firmware images (NesCore.Firmware: by size, CRC32 and SHA-1)
// next to the game scan. What is found is kept (EmulatorHost.FirmwarePath) for the BIOS settings' "From library", is left out of
// the games, and shows in a "BIOS / firmware" section above the list while the list is filtered to a system with firmware found
// (hidden otherwise), and as a line on the Systems view's tiles.
public sealed partial class LibraryForm
{
    readonly Label _firmwareBox = new()
    {
        Dock = DockStyle.Top, Visible = false, AutoSize = false, Padding = new Padding(10, 6, 10, 6), BackColor = Theme.Night, ForeColor = Theme.Ink,
        Font = new Font("Segoe UI", 9f),
    };
    CancellationTokenSource? _firmwareCts;

    /// <summary>Where the scan's result is kept: EmulatorHost.FirmwarePath, or the selftest's own file.</summary>
    internal static string? FirmwareFileOverride { get; set; }

    /// <summary>The section's lines now shown (selftest); empty when hidden.</summary>
    internal IReadOnlyList<string> FirmwareLines => _firmwareBox.Visible ? _firmwareBox.Text.Split('\n') : [];

    /// <summary>Scans <paramref name="folder"/> for firmware on a below-normal thread; the result replaces the app's index.</summary>
    void StartFirmwareScan(string folder)
    {
        _firmwareCts?.Cancel();
        var cts = _firmwareCts = new CancellationTokenSource();
        var thread = new Thread(() =>
        {
            var idx = FirmwareIndex.Scan([folder], cts.Token);
            if (cts.IsCancellationRequested) return;
            try { idx.Save(FirmwareFileOverride ?? EmulatorHost.FirmwarePath); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // found again at the next scan
            if (IsDisposed) return;
            BeginInvoke(() =>
            {
                if (cts.IsCancellationRequested || IsDisposed) return;
                FirmwareIndex.Current = idx;
                FirmwareScanned = true;
                if (DropFirmwareGames()) _patchedDirty = true;
                BuildViews(); // the tiles: a system with only its BIOS in the folder gets one
                Refilter();
            });
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Library firmware scan" };
        thread.Start();
    }

    /// <summary>The firmware scan of the folder has finished (selftest).</summary>
    internal bool FirmwareScanned { get; private set; }

    /// <summary>Leaves the firmware files out of the games (a BIOS can look like a game to the probe). True when some were.</summary>
    bool DropFirmwareGames()
    {
        var fw = FirmwareIndex.Current;
        return _index != null && fw.Found.Count > 0 && _index.Entries.RemoveAll(e => e.FullPath != null && fw.IsFirmwareFile(e.FullPath)) > 0;
    }

    /// <summary>The section for the system the list is filtered to; hidden without one, or when none of its firmware was found.</summary>
    void UpdateFirmwareBox()
    {
        var lines = ShownSystem >= 0 && !_systemsPanel.Visible ? FirmwareReport.Lines((ConsoleSystem)ShownSystem, FirmwareIndex.Current) : [];
        if (lines.Count == 0) { _firmwareBox.Visible = false; return; }
        _firmwareBox.Text = "BIOS / firmware in the library\n" + string.Join("\n", lines.Select(l => l.Text));
        _firmwareBox.Height = (lines.Count + 1) * (_firmwareBox.Font.Height + 1) + _firmwareBox.Padding.Vertical;
        _firmwareBox.Visible = true;
    }

    /// <summary>The Systems view's tile line about its firmware, or "".</summary>
    static string FirmwareTileLine(ConsoleSystem s) => FirmwareReport.Summary(s, FirmwareIndex.Current) is { } t ? "\n" + t : "";
}
