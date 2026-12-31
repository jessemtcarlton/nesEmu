using NesCore.Systems;

namespace NesCore.Arcade;

/// <summary>
/// The cabinet's own switches beside the players' controls, as one byte of the input frame: the coin slots, Service, Test and
/// Tilt. A core with a coin door puts the byte in its layout (<see cref="Controls"/>), so a coin dropped in replays in movies
/// and netplay like a button. The apps hold the switches from hotkeys (desktop defaults: coin 1 F2, coin 2 F3, coin 3 Shift+F2,
/// coin 4 Shift+F3, Service F4, Test Shift+F4, Tilt none; MAME's 5 / 6 / 1 / 2 / 9 are BeamRacer's state slots, see the
/// manual's controls page), and <see cref="Switches.InsertCoin"/> pulses a coin for a touch screen.
/// </summary>
public static class ArcadePanel
{
    public const byte Coin1 = 0x01, Coin2 = 0x02, Coin3 = 0x04, Coin4 = 0x08, Service = 0x10, Test = 0x20, Tilt = 0x40;

    /// <summary>The device name the input display and scripts use.</summary>
    public const string Device = "Arcade panel";

    /// <summary>Frames a pulsed coin stays in (a coin switch is a short pulse; games debounce it over a few frames).</summary>
    public const int CoinPulseFrames = 8;

    /// <summary>The coin bit of slot <paramref name="slot"/> (0-3).</summary>
    public static byte CoinBit(int slot) => (byte)(Coin1 << Math.Clamp(slot, 0, 3));

    /// <summary>The controls of a panel at frame byte <paramref name="offset"/> with <paramref name="coins"/> slots (1-4), and Test /
    /// Tilt when the cabinet has them.</summary>
    public static IEnumerable<InputControl> Controls(int offset, int coins, bool test, bool tilt)
    {
        for (int i = 0; i < Math.Clamp(coins, 1, 4); i++)
            yield return new(Device, "Coin " + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), InputControlKind.Button, offset, CoinBit(i));
        yield return new(Device, "Service", InputControlKind.Button, offset, Service);
        if (test) yield return new(Device, "Test", InputControlKind.Button, offset, Test);
        if (tilt) yield return new(Device, "Tilt", InputControlKind.Button, offset, Tilt);
    }

    /// <summary>
    /// A host's held panel switches with pulsed coins: <see cref="Sample"/> gives the byte for the next frame. Thread-safe (the
    /// UI sets, the emulation thread samples).
    /// </summary>
    public sealed class Switches
    {
        int _held;
        readonly int[] _pulse = new int[4];

        /// <summary>The switches held now (any of the panel bits). Any thread.</summary>
        public void Hold(int bits) => Volatile.Write(ref _held, bits & 0x7F);

        /// <summary>Drops a coin into slot <paramref name="slot"/> (0-3): the switch closes for <see cref="CoinPulseFrames"/> frames.</summary>
        public void InsertCoin(int slot) => Interlocked.Exchange(ref _pulse[Math.Clamp(slot, 0, 3)], CoinPulseFrames);

        /// <summary>Emulation thread, once per frame: the panel byte.</summary>
        public byte Sample()
        {
            int b = Volatile.Read(ref _held);
            for (int i = 0; i < 4; i++)
            {
                int n = Volatile.Read(ref _pulse[i]);
                if (n <= 0) continue;
                b |= CoinBit(i);
                Interlocked.CompareExchange(ref _pulse[i], n - 1, n);
            }
            return (byte)b;
        }

        /// <summary>Releases everything.</summary>
        public void Clear()
        {
            Volatile.Write(ref _held, 0);
            for (int i = 0; i < 4; i++) Interlocked.Exchange(ref _pulse[i], 0);
        }
    }
}
