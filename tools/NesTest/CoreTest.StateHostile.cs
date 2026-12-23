using System.Diagnostics;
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
        StateNulls();
    }

    /// <summary>A state that empties a field the console always has (an array, an object) is refused before anything is set, and a
    /// field that may be null (<c>[StateNullable]</c>) can be emptied; an emptied one that the load then refuses comes back on the undo.</summary>
    static void StateNulls()
    {
        static byte[] Stream(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
        static byte[] Len(int n) => BitConverter.GetBytes(n);
        byte[] tagNew = [1], tagNull = [0];

        // Strict: Fifo (an array the console always has), Must (an object it always has, Value 3)
        var strict = new Strict();
        string emptyArray = "", emptyObject = "";
        try { StateSnapshot.Load(strict, Stream(tagNull), []); emptyArray = "loaded"; }
        catch (InvalidDataException) { emptyArray = "refused"; }
        catch (Exception e) { emptyArray = "threw " + e.GetType().Name; }
        Check(emptyArray == "refused" && strict.Fifo is { Length: 8 }, $"state nulls: an array the console has is refused, and kept ({emptyArray}, length {strict.Fifo?.Length})");

        try { StateSnapshot.Load(strict, Stream(tagNew, Len(8), new byte[8], tagNull), []); emptyObject = "loaded"; }
        catch (InvalidDataException) { emptyObject = "refused"; }
        catch (Exception e) { emptyObject = "threw " + e.GetType().Name; }
        Check(emptyObject == "refused" && strict.Must != null && strict.Must.Value == 3,
            $"state nulls: an object the console has is refused, and kept ({emptyObject}, Value {strict.Must?.Value})");

        var fine = Stream(tagNew, Len(8), new byte[8], tagNew, Len(9));
        try { StateSnapshot.Load(strict, fine, []); Check(strict.Must?.Value == 9, "state nulls: a state with both fields loads (Value 9)"); }
        catch (Exception e) { Check(false, $"state nulls: a state with both fields loads ({e.GetType().Name}: {e.Message})"); }

        // Holder.Kid is [StateNullable]: the state may empty it, and the load's validation can then refuse the state. The undo load
        // must give the object back (a failed validation is a failed load, as a failed walk is).
        var holder = new Holder();
        byte[] emptiesKid = Stream(tagNew, Len(4), new byte[4], tagNull, tagNew, Len(0));
        byte[] undo = Stream(tagNew, Len(4), new byte[4], tagNew, Len(7), tagNew, Len(0));
        string refusal = "not refused";
        try { StateSnapshot.Load(holder, emptiesKid, [], () => false); refusal = "loaded"; }
        catch (InvalidDataException) { refusal = "refused"; }
        bool emptied = holder.Kid == null;
        try { StateSnapshot.Load(holder, undo, []); }
        catch (Exception e) { Check(false, $"state nulls: the undo load ({e.GetType().Name}: {e.Message})"); return; }
        Check(refusal == "refused" && emptied && holder.Kid?.Value == 7,
            $"state nulls: a nullable field a refused load emptied is back on the undo ({refusal}, emptied {emptied}, Kid.Value {holder.Kid?.Value})");
    }

    sealed class Child { public int Value; }
    /// <summary>Walked in name order. Kid may be null in normal use; the others never are.</summary>
    sealed class Holder { public byte[] Data = new byte[4]; [StateNullable] public Child? Kid = new() { Value = 7 }; public int[] Tail = new int[1]; }
    sealed class Strict { public byte[] Fifo = new byte[8]; public Child Must = new() { Value = 3 }; }

    /// <summary>Frames a mutant that loads is run for, and the slowest frame allowed (a frame over it is a failure to report).</summary>
    const int WalkFrames = 30;
    const double WalkFrameLimitMs = 250;
    /// <summary>Wall-clock limits: one mutant (its load and its frames), and the whole walk of one core.</summary>
    static readonly TimeSpan WalkMutantLimit = TimeSpan.FromSeconds(3), WalkLimit = TimeSpan.FromMinutes(2);

    enum Mutant { Loaded, Refused, Changed, Failed }

    /// <summary>
    /// Mutates a real state file of a core: 0x7FFFFFFF over a random 4-byte run, or one byte flipped, past the header (fixed seed,
    /// <paramref name="tries"/> mutants). Each mutant is loaded and then run for up to <see cref="WalkFrames"/> frames, on its own
    /// thread with a wall-clock limit. A mutant must either load and run (no exception, no frame over the limit) or be refused with
    /// InvalidDataException and leave the console unchanged (the same state hash). Anything else, a timeout included, is reported.
    /// </summary>
    static void StateFileMutations(Func<IConsoleCore?> make, string sys, int tries)
    {
        var started = Stopwatch.StartNew();
        var core = make()!;
        for (int k = 0; k < 30; k++) { core.ApplyInput(Script(k)); core.RunFrame(); }
        byte[] file = core.SaveState();
        uint h = core.StateHash();
        var rnd = new Random(11);
        int loaded = 0, refused = 0, other = 0, changed = 0, done = 0;
        string firstOther = "";
        for (int t = 0; t < tries; t++)
        {
            var mut = (byte[])file.Clone();
            int at = 20 + rnd.Next(mut.Length - 24);
            if (t % 2 == 0) BitConverter.GetBytes(0x7FFFFFFF).CopyTo(mut, at);
            else mut[at] ^= (byte)(1 + rnd.Next(255));
            var left = WalkLimit - started.Elapsed;
            if (left <= TimeSpan.Zero) break; // the walk's time is up: the check below counts the mutants not run
            var limit = left < WalkMutantLimit ? left : WalkMutantLimit;
            var console = core;
            var task = Task.Run(() => RunMutant(console, mut, h));
            if (!task.Wait(limit))
            {
                // the call is still running on its thread: the console it used is given up, and the walk goes on on a fresh one
                done++; other++; firstOther = firstOther.Length == 0 ? $"mutant {t} did not finish in {limit.TotalSeconds:F0} s" : firstOther;
                core = make()!; core.LoadState(file);
                continue;
            }
            Mutant outcome; string detail;
            try { (outcome, detail) = task.Result; }
            catch (AggregateException e) { (outcome, detail) = (Mutant.Failed, "walk: " + e.InnerException?.GetType().Name); }
            done++;
            switch (outcome)
            {
                case Mutant.Loaded: loaded++; break;
                case Mutant.Refused: refused++; break;
                case Mutant.Changed: changed++; firstOther = firstOther.Length == 0 ? detail : firstOther; break;
                default: other++; firstOther = firstOther.Length == 0 ? $"mutant {t}: {detail}" : firstOther; break;
            }
            // the console goes back to the file's state for the next mutant (a restore that fails leaves the walk on a fresh console)
            try { core.LoadState(file); }
            catch (Exception e) { other++; firstOther = firstOther.Length == 0 ? "restore: " + e.GetType().Name : firstOther; core = make()!; core.LoadState(file); }
        }
        Check(done == tries && other == 0 && changed == 0 && refused > 0,
            $"{sys}: {done} of {tries} mutated state files in {started.Elapsed.TotalSeconds:F0} s: {loaded} loaded and run {WalkFrames} frames, {refused} refused, {other} other failures{(firstOther.Length > 0 ? " (" + firstOther + ")" : "")}, {changed} refusals changed the console");
    }

    /// <summary>One mutant: load it, or check its refusal, then run its frames. Runs on the walk's own thread.</summary>
    static (Mutant Outcome, string Detail) RunMutant(IConsoleCore core, byte[] mut, uint h)
    {
        try { core.LoadState(mut); }
        catch (InvalidDataException)
        {
            try { return core.StateHash() == h ? (Mutant.Refused, "") : (Mutant.Changed, "a refusal changed the console"); }
            catch (Exception e) { return (Mutant.Changed, "a refused console cannot be hashed: " + e.GetType().Name); }
        }
        catch (Exception e) { return (Mutant.Failed, "load: " + e.GetType().Name + " " + e.Message); }
        for (int f = 0; f < WalkFrames; f++)
        {
            var sw = Stopwatch.StartNew();
            try { core.ApplyInput(Script(30 + f)); core.RunFrame(); }
            catch (Exception e) { return (Mutant.Failed, $"frame {f} after load: {e.GetType().Name}"); }
            if (sw.Elapsed.TotalMilliseconds > WalkFrameLimitMs) return (Mutant.Failed, $"frame {f} after load took {sw.Elapsed.TotalMilliseconds:F0} ms");
        }
        return (Mutant.Loaded, "");
    }
}
