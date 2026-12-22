using NesCore.Systems;

namespace NesCore.Media;

/// <summary>What a <see cref="MediaCommand"/> does.</summary>
public enum MediaAction : byte
{
    None = 0,
    /// <summary>Insert image <see cref="MediaCommand.Argument"/> of the game's <see cref="MediaSet"/> (side 0); whatever was in the slot comes out.</summary>
    Insert = 1,
    /// <summary>Take the medium out.</summary>
    Eject = 2,
    /// <summary>Turn the medium to side <see cref="MediaCommand.Argument"/> (a flippy disk, an FDS disk side).</summary>
    Side = 3,
    /// <summary>Write-protect tab on (argument 1) or off (0).</summary>
    WriteProtect = 4,
    /// <summary>The next image of the set (after the last, the first): "next disk".</summary>
    Next = 5,
    /// <summary>The cassette deck's buttons: argument 0 stop, 1 play, 2 rewind, 3 fast forward, 4 record (cores that model them).</summary>
    Tape = 6,
}

/// <summary>
/// A change of media, carried in the input frame (bytes <see cref="InputFrame.MediaOffset"/> and the next) so that it happens on
/// the same frame in a movie's playback, on every netplay peer and after a rewind: byte 0 = action (high 3 bits) and slot (low 5
/// bits), byte 1 = argument. Zero = no command. The host puts at most one command in a frame (<see cref="MediaQueue"/>); the core
/// hands the frame to its <see cref="MediaBay"/>.
/// </summary>
public readonly record struct MediaCommand(MediaAction Action, int Slot, int Argument)
{
    /// <summary>The command in a frame (<see cref="MediaAction.None"/> when there is none).</summary>
    public static MediaCommand From(in InputFrame frame)
    {
        byte a = frame[InputFrame.MediaOffset];
        return a == 0 ? default : new MediaCommand((MediaAction)(a >> 5), a & 31, frame[InputFrame.MediaOffset + 1]);
    }

    /// <summary>Writes the command into a frame (replacing one already there).</summary>
    public void WriteTo(ref InputFrame frame)
    {
        frame[InputFrame.MediaOffset] = Action == MediaAction.None ? (byte)0 : (byte)((int)Action << 5 | (Slot & 31));
        frame[InputFrame.MediaOffset + 1] = Action == MediaAction.None ? (byte)0 : (byte)Argument;
    }

    public bool IsNone => Action == MediaAction.None;
}
