using NesCore.Library;

/// <summary>The shelf's letter index and play statistics (NesCore.Library.Shelf.cs): the Android library's A-Z picker and its
/// Recent / Most played orders.</summary>
static partial class LibraryTest
{
    static void Shelf()
    {
        Eq("letter: The Legend of Zelda files under L", ShelfLetters.Of("The Legend of Zelda"), 'L');
        Eq("letter: 1942 under #", ShelfLetters.Of("1942"), '#');
        Eq("letter: Élite under E (accent folded)", ShelfLetters.Of("Élite"), 'E');
        Eq("letter: an empty title under #", ShelfLetters.Of(""), '#');
        Eq("letter: '\"Bomberman\"' under B (punctuation skipped)", ShelfLetters.Of("\"Bomberman\""), 'B');
        string[] titles = ["10-Yard Fight", "1942", "Adventure Island", "Air Fortress", "Castlevania", "Contra", "Zelda II"];
        var starts = ShelfLetters.Starts(titles.Length + 1, i => i == 0 ? '\0' : ShelfLetters.Of(titles[i - 1])); // a header first
        Eq("starts: # at the first game after the header", starts[0], 1);
        Eq("starts: A", starts[ShelfLetters.All.IndexOf('A')], 3);
        Eq("starts: C", starts[ShelfLetters.All.IndexOf('C')], 5);
        Eq("starts: B has none", starts[ShelfLetters.All.IndexOf('B')], -1);
        Eq("target: B lands on C", ShelfLetters.Target(starts, ShelfLetters.All.IndexOf('B')), 5);
        Eq("target: Y lands on Z", ShelfLetters.Target(starts, ShelfLetters.All.IndexOf('Y')), 7);
        Eq("target: an empty shelf", ShelfLetters.Target(ShelfLetters.Starts(0, _ => 'A'), 3), -1);
        var tail = ShelfLetters.Starts(2, i => i == 0 ? 'A' : 'C');
        Eq("target: past the last letter lands on the last one", ShelfLetters.Target(tail, ShelfLetters.All.IndexOf('X')), 1);

        var ps = new PlayStats();
        ps.Played("crc:1", 1000);
        ps.Played("crc:1", 3000);
        ps.Played("crc:2", 2000);
        ps.Played("crc:3", 5000);
        Eq("plays: counted", (ps.Plays("crc:1"), ps.Plays("crc:2"), ps.Plays("none")), (2, 1, 0));
        Eq("plays: last kept", ps.Last("crc:1"), 3000L);
        var back = PlayStats.Parse(ps.Serialize() + "bad line\nx\t-1\t5\n");
        Eq("plays: round trip, bad lines skipped", (back.Count, back.Plays("crc:1"), back.Last("crc:3")), (3, 2, 5000L));
        string[] keys = ["crc:0", "crc:1", "crc:2", "crc:3"];
        Eq("order: most played", string.Join(",", ps.Order(keys, ShelfSort.MostPlayed, k => k)), "crc:1,crc:3,crc:2,crc:0");
        Eq("order: recent", string.Join(",", ps.Order(keys, ShelfSort.Recent, k => k)), "crc:3,crc:1,crc:2,crc:0");
        Eq("order: name keeps the list", string.Join(",", ps.Order(keys, ShelfSort.Name, k => k)), "crc:0,crc:1,crc:2,crc:3");
        var many = new PlayStats();
        for (int i = 0; i < PlayStats.Max + 10; i++) many.Played("k" + i, i);
        Check("plays: at most Max games, the oldest dropped", many.Count == PlayStats.Max && many.Plays("k0") == 0 && many.Plays("k" + (PlayStats.Max + 9)) == 1);
    }
}
