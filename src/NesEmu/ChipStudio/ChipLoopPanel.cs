using MusicCore.Studio;

namespace NesEmu.ChipStudio;

/// <summary>
/// A chip playing alone (a <see cref="ChipLoopPlayer"/>, or the studio's chips): a row per channel with mute, solo and the
/// channel's scope, and the mix's scope last. Every read of the chip is under <see cref="Lock"/>, which the sound thread holds while
/// it renders.
/// </summary>
sealed class ChipLoopPanel : TableLayoutPanel
{
    readonly SoundChip _chip;
    readonly CheckBox[] _mute;
    readonly CheckBox[] _solo;
    readonly ChipScope[] _scopes;
    bool _updating;

    /// <summary>Rows for <paramref name="chip"/>'s channels; <paramref name="gate"/> is the lock its sound thread renders under,
    /// <paramref name="tips"/> the window's tooltip.</summary>
    public ChipLoopPanel(SoundChip chip, object gate, ToolTip tips)
    {
        _chip = chip;
        Lock = gate;
        int n = chip.ChannelCount;
        _mute = new CheckBox[n];
        _solo = new CheckBox[n];
        _scopes = new ChipScope[n + 1];
        ColumnCount = 4;
        RowCount = n + 1;
        AutoScroll = true;
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        lock (gate) chip.Scopes = true;
        for (int c = 0; c <= n; c++)
        {
            RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            Controls.Add(new Label { Text = c < n ? chip.ChannelName(c) : "Mix", AutoSize = true, Anchor = AnchorStyles.Left, Font = new Font(Font, FontStyle.Bold) }, 0, c);
            if (c < n)
            {
                int ch = c;
                _mute[c] = new CheckBox { Text = "Mute", AutoSize = true, Anchor = AnchorStyles.Left };
                _mute[c].CheckedChanged += (_, _) => { if (!_updating) lock (Lock) _chip.SetMuted(ch, _mute[ch].Checked); Sync(); };
                _solo[c] = new CheckBox { Text = "Solo", AutoSize = true, Anchor = AnchorStyles.Left };
                _solo[c].CheckedChanged += (_, _) => { if (!_updating) lock (Lock) _chip.Solo(_solo[ch].Checked ? ch : -1); Sync(); };
                tips.SetToolTip(_mute[c], "Stop hearing this channel (the registers are not changed).");
                tips.SetToolTip(_solo[c], "Hear this channel alone.");
                Controls.Add(_mute[c], 1, c);
                Controls.Add(_solo[c], 2, c);
            }
            _scopes[c] = new ChipScope { Dock = DockStyle.Fill, Margin = new Padding(2) };
            Controls.Add(_scopes[c], 3, c);
        }
    }

    /// <summary>The lock the chip is read and changed under.</summary>
    public object Lock { get; }

    /// <summary>The boxes from the chip's mutes (a solo shows on the one channel left).</summary>
    void Sync()
    {
        _updating = true;
        lock (Lock)
        {
            int only = -1, heard = 0;
            for (int c = 0; c < _mute.Length; c++) if (!_chip.IsMuted(c)) { heard++; only = c; }
            for (int c = 0; c < _mute.Length; c++)
            {
                _mute[c].Checked = _chip.IsMuted(c);
                _solo[c].Checked = heard == 1 && only == c && _mute.Length > 1;
            }
        }
        _updating = false;
    }

    /// <summary>Redraws the scopes from the chip (UI thread).</summary>
    public void RefreshScopes()
    {
        lock (Lock)
            for (int c = 0; c < _scopes.Length; c++)
            {
                _scopes[c].Count = _chip.ReadScope(c, _scopes[c].Data);
                _scopes[c].Dim = c < _mute.Length && _chip.IsMuted(c);
            }
        foreach (var s in _scopes) s.Invalidate();
    }
}
