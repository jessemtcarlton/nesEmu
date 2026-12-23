using NesCore;
using NesCore.Systems;

/// <summary>
/// Hostile save states. The lengths a state carries are checked against the bytes left before anything is allocated
/// (SaveState.cs, StateFormat.cs), and a refused state leaves the console as it was. The probe feeds the raw walker
/// crafted lengths; the mutation walk changes real state files of each core and checks that every mutant either loads or
/// is refused with InvalidDataException, and that a refusal leaves the console unchanged and running.
/// </summary>
static partial class CoreTest
{
    sealed class LengthProbe { public byte[] Bytes = new byte[16]; public int[] Words = new int[4]; }

    static void StateLengths()
    {
        const long AllocLimit = 64L << 20;
        var probe = new LengthProbe();
        static byte[] Stream(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
        static byte[] Len(int n) => BitConverter.GetBytes(n);
        byte[] tagNew = [1]; // the raw walker's TagNew: a new array follows, with its length
        byte[] sixteen = new byte[16];

        // The first array (Bytes) and the second (Words) get a huge, a negative, a cut-short or an oversized length.
        var cases = new (string name, byte[] raw)[]
        {
            ("first length 0x7FFFFFFF", Stream(tagNew, Len(0x7FFFFFFF))),
            ("first length -1", Stream(tagNew, Len(-1))),
            ("first array of 100 bytes with 10 bytes after it", Stream(tagNew, Len(100), new byte[10])),
            ("second array of 0x7FFFFFFF ints", Stream(tagNew, Len(16), sixteen, tagNew, Len(0x7FFFFFFF))),
        };
        foreach (var (name, raw) in cases)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            string got;
            try { StateSnapshot.Load(probe, raw, []); got = "loaded"; }
            catch (InvalidDataException) { got = "refused"; }
            catch (Exception e) { got = "threw " + e.GetType().Name; }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Check(got == "refused" && allocated < AllocLimit, $"state lengths: {name} is refused before allocating ({got}, {allocated >> 10} KB allocated)");
        }
        var ok = Stream(tagNew, Len(16), sixteen, tagNew, Len(4), new byte[16]);
        try { StateSnapshot.Load(probe, ok, []); Check(true, "state lengths: a well-formed probe state loads"); }
        catch (Exception e) { Check(false, $"state lengths: a well-formed probe state loads ({e.GetType().Name}: {e.Message})"); }

        // a refused load that already nulled an object (the state said "no object" there) gives the object back on the undo load
        var holder = new Holder();
        byte[] failing = Stream(tagNew, Len(4), new byte[4], new byte[] { 0 }, tagNew, Len(0x7FFFFFFF)); // Data; Kid: TagNull; Tail: a huge length
        byte[] undo = Stream(tagNew, Len(4), new byte[4], tagNew, Len(7), tagNew, Len(0)); // Data; Kid: its Value 7; Tail: empty
        try { StateSnapshot.Load(holder, failing, []); } catch (InvalidDataException) { }
        bool nulled = holder.Kid == null;
        string restored = "not loaded";
        try { StateSnapshot.Load(holder, undo, []); restored = holder.Kid?.Value.ToString() ?? "null"; }
        catch (Exception e) { restored = e.GetType().Name; }
        Check(nulled && restored == "7", $"state lengths: a refused load's nulled object is back after the undo load (nulled {nulled}, Kid.Value {restored})");
    }

    sealed class Child { public int Value; }
    sealed class Holder { public byte[] Data = new byte[4]; public Child? Kid = new() { Value = 7 }; public int[] Tail = new int[1]; } // walked in name order

    /// <summary>
    /// Mutates a real state file of a core: random bytes past the header, and 0x7FFFFFFF written over a random 4-byte run.
    /// Most mutants of a compressed file fail in the decompressor; the walker sees the rest. Every mutant must load or be
    /// refused with InvalidDataException; after a refusal the console is unchanged and still runs.
    /// </summary>
    static void StateFileMutations(Func<IConsoleCore?> make, string sys, int tries)
    {
        var core = make()!;
        for (int k = 0; k < 30; k++) { core.ApplyInput(Script(k)); core.RunFrame(); }
        byte[] file = core.SaveState();
        uint h = core.StateHash();
        var rnd = new Random(11);
        int loaded = 0, refused = 0, other = 0, changed = 0;
        string firstOther = "";
        for (int t = 0; t < tries; t++)
        {
            var mut = (byte[])file.Clone();
            int at = 20 + rnd.Next(mut.Length - 24);
            if (t % 2 == 0) BitConverter.GetBytes(0x7FFFFFFF).CopyTo(mut, at);
            else mut[at] ^= (byte)(1 + rnd.Next(255));
            try { core.LoadState(mut); loaded++; }
            catch (InvalidDataException)
            {
                refused++;
                try { if (core.StateHash() != h) changed++; }
                catch (Exception) { changed++; } // a console that cannot even be hashed is not the one it was
            }
            catch (Exception e) { other++; firstOther = firstOther.Length == 0 ? e.GetType().Name : firstOther; }
            // the console still runs after a refusal (a mutant that loaded may run into the state it was given: counted, and the
            // walk goes on on a fresh console, so the other cores are still checked)
            try { core.RunFrame(); }
            catch (Exception e)
            {
                other++; firstOther = firstOther.Length == 0 ? "run after load: " + e.GetType().Name : firstOther;
                core = make()!;
            }
            try { core.LoadState(file); }
            catch (Exception e) { other++; firstOther = firstOther.Length == 0 ? "restore: " + e.GetType().Name : firstOther; core = make()!; core.LoadState(file); }
        }
        Check(other == 0 && changed == 0 && refused > 0,
            $"{sys}: {tries} mutated state files: {loaded} loaded, {refused} refused, {other} other exceptions{(firstOther.Length > 0 ? " (" + firstOther + ")" : "")}, {changed} refusals changed the console");
    }
}
