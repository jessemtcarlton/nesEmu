using Ps1Core;

/// <summary>
/// ps1bios "card events": the events the low-level card functions deliver, per card (none, unformatted, formatted), as
/// SCPH-1001 delivers them when run as a black box. Tail Concerto, Resident Evil 3, Chrono Trigger (Final Fantasy Chronicles)
/// and Final Fantasy VI (Anthology) wait for the SwCARD event of _card_info at their memory card check.
/// </summary>
static partial class Ps1BiosTest
{
    const uint SwCard = 0xF4000001, HwCard = 0xF0000011;
    static readonly uint[] CardSpecs = [4, 0x8000, 0x100, 0x2000];

    /// <summary>What each case does after the card functions are started, and the events it must deliver (the distinct
    /// "Sw spec" / "Hw spec" names, sorted), with the card's fresh flag (Sio.CardFlag bit 3) at the end.</summary>
    static readonly (string Card, string Name, string Want)[] CardEventCases =
    [
        ("none", "_card_info", "Hw100 Sw100"),
        ("none", "_card_info_subfunc", "Hw100"),
        ("none", "_card_load", "Hw100 Sw100"),
        ("none", "_card_read", "Hw100"),
        ("blank", "_card_info", "Hw2000 Sw2000; fresh"),
        ("blank", "_card_info_subfunc", "Hw2000; fresh"),
        ("blank", "_card_load", "Hw2000 Sw2000; fresh"),
        ("blank", "_card_read", "Hw2000; fresh"),
        ("blank", "_card_write", "Hw2000; fresh; not written"),
        ("blank", "_new_card, _card_read", "Hw4; fresh"),
        ("blank", "card_write_test, _card_info", "Hw4 Sw4"),
        ("formatted", "_card_info", "Hw4 Sw4"),
        ("formatted", "_card_info_subfunc", "Hw4"),
        ("formatted", "_card_load", "Hw4 Sw4"),
        ("formatted", "_card_read", "Hw4"),
        ("formatted", "_card_write", "Hw4; written"),
    ];

    static void CardEvents(Ps1Bios bios, Ps1Bios? user)
    {
        foreach (var (card, name, want) in CardEventCases)
        {
            string got = CardEventCase(bios, card, name);
            Check(got == want, $"card events: {card} card, {name}: {got}" + (got == want ? "" : $" (want {want})"));
            if (user != null && CardEventCase(user, card, name) is var u && u != got) Diffs.Add($"card events {card} card, {name}: user BIOS {u}, built-in {got}");
        }
    }

    static string CardEventCase(Ps1Bios bios, string card, string name)
    {
        var m = AtShell(bios);
        var cards = m.Sio.Cards;
        if (card == "none") m.Sio.CardInserted[0] = false;
        Array.Clear(cards, 0, Sio.CardSize);
        if (card == "formatted") Ps1Kernel.FormatCard(cards.AsSpan(0, Sio.CardSize));
        CardsOn(m);
        var h = new uint[8];
        for (int i = 0; i < 8; i++)
        {
            h[i] = B(m, 0x08, i < 4 ? SwCard : HwCard, CardSpecs[i % 4], 0x2000, 0);
            B(m, 0x0C, h[i]);
        }
        var seen = new SortedSet<string>(StringComparer.Ordinal);
        void Watch(int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                m.RunFrame();
                for (int i = 0; i < 8; i++)
                {
                    uint e = EvCb(m, h[i]);
                    if (Peek32(m, e + 4) != EvReady) continue;
                    seen.Add($"{(i < 4 ? "Sw" : "Hw")}{CardSpecs[i % 4]:X}");
                    Poke32(m, e + 4, EvBusy);
                }
            }
        }
        Watch(10);
        seen.Clear(); // the start's own events are not the case's
        for (int i = 0; i < 128; i++) m.Poke8(Buf + (uint)i, 0x5A);
        const int Sector = 0x3F * 128; // the write test frame: no file uses it
        byte before = cards[Sector];
        switch (name)
        {
            case "_card_info": A(m, 0xAB, 0); break;
            case "_card_info_subfunc": B(m, 0x4D, 0); break;
            case "_card_load": A(m, 0xAC, 0); break;
            case "_card_read": B(m, 0x4F, 0, 0, Buf2); break;
            case "_card_write": B(m, 0x4E, 0, 0x3F, Buf); break;
            case "_new_card, _card_read": B(m, 0x50); B(m, 0x4F, 0, 0, Buf2); break;
            case "card_write_test, _card_info": A(m, 0xAF, 0); Watch(60); seen.Clear(); A(m, 0xAB, 0); break;
        }
        Watch(120);
        string s = seen.Count == 0 ? "none" : string.Join(" ", seen);
        if ((m.Sio.CardFlag[0] & 8) != 0 && card != "none") s += "; fresh";
        if (name == "_card_write") s += cards[Sector] != before && cards[Sector] == 0x5A ? "; written" : "; not written";
        return s;
    }
}
