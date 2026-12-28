using NesEmu.ChipStudio;

namespace NesEmu;

// Tools > Chip Studio (a tracker for any emulated sound chip, independent of the game) and Debug > Chip Debugger (the running
// game's sound chip: registers, writes, capture and loop). Each is one line in MainForm's menu build.
public sealed partial class MainForm
{
    ChipDebuggerForm? _chipDebugger;
    ChipStudioForm? _chipStudio;

    /// <summary>Tools > Chip Studio.</summary>
    ToolStripMenuItem BuildChipStudioItem() =>
        new("Chip &Studio…", null, (_, _) => ShowChipStudio()) { ToolTipText = "Write music for any emulated sound chip; import MIDI; export WAV, VGM, NSF." };

    /// <summary>Debug > Chip Debugger: offered on the systems whose sound chip the debugger knows.</summary>
    ToolStripMenuItem BuildChipDebuggerItem() => ForSystemsWhere(
        new ToolStripMenuItem("C&hip Debugger", null, (_, _) => ShowChipDebugger()) { ToolTipText = "The sound chip's registers and writes; capture and loop them." },
        r => r == null || MusicCore.Studio.LiveChips.Find(Host.Core).Count > 0);

    /// <summary>Opens (or brings forward) the chip debugger.</summary>
    internal ChipDebuggerForm ShowChipDebugger() => Show(ref _chipDebugger, () => new ChipDebuggerForm(Host), new Point(140, 140));

    /// <summary>Opens (or brings forward) the chip studio.</summary>
    internal ChipStudioForm ShowChipStudio()
    {
        if (_chipStudio == null || _chipStudio.IsDisposed)
        {
            _chipStudio = new ChipStudioForm();
            _chipStudio.Show(this);
        }
        else
        {
            if (_chipStudio.WindowState == FormWindowState.Minimized) _chipStudio.WindowState = FormWindowState.Normal;
            _chipStudio.Activate();
        }
        return _chipStudio;
    }
}
