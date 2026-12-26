using System.Diagnostics;
using System.Reflection;
using MdCore;
using NesCore;
using NesCore.Media;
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
        byte[] undo = Stream(tagNew, Len(4), new byte[4], tagNew, Len(7), tagNew, Len(1), new byte[4]); // Data; Kid: its Value 7; Tail: the console's one item
        try { StateSnapshot.Load(holder, failing, []); } catch (InvalidDataException) { }
        bool nulled = holder.Kid == null;
        string restored = "not loaded";
        try { StateSnapshot.Load(holder, undo, []); restored = holder.Kid?.Value.ToString() ?? "null"; }
        catch (Exception e) { restored = e.GetType().Name; }
        Check(nulled && restored == "7", $"state lengths: a refused load's nulled object is back after the undo load (nulled {nulled}, Kid.Value {restored})");
        StateNulls();
        StateCraftedLayouts();
        MdClosedCdState();
    }

    /// <summary>
    /// A Mega Drive state made after the Sega CD was closed (its Mcd is null, so the walk empties a field the console has) loads on
    /// a console that still has the Sega CD: <c>[StateNullable]</c> on <c>Md.Mcd</c>. The file is the header of a state made with the
    /// Sega CD in, then the body of the closed console (the header size says whether a Sega CD is in the file).
    /// </summary>
    static void MdClosedCdState()
    {
        string dir = Path.Combine(Path.GetTempPath(), "brstate-mdcd-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        SegaCdTestDisc.WriteDisc(dir);
        string cue = Path.Combine(dir, "BRTEST.cue");
        Md Make()
        {
            var md = new Md { DiscardOutput = true, SampleRate = 48000, McdBiosOverride = McdBios.BuiltIn };
            md.LoadDiscs([CdImage.Open(cue)], [("Disc 1", "BRTEST.cue")], 0, cue);
            return md;
        }
        var attached = Make();
        for (int k = 0; k < 30; k++) attached.RunFrame();
        byte[] withCd = attached.SaveState();
        using var attachedBody = new MemoryStream();
        attached.SaveStateRaw(attachedBody);
        int head = HeaderLength(withCd, attachedBody.ToArray());

        var closed = Make();
        for (int k = 0; k < 30; k++) closed.RunFrame();
        closed.CloseDiscs();
        using var closedBody = new MemoryStream();
        closed.SaveStateRaw(closedBody);
        var packed = new MemoryStream();
        packed.Write(withCd, 0, head);
        using (var z = new System.IO.Compression.BrotliStream(packed, System.IO.Compression.CompressionLevel.Fastest, true)) z.Write(closedBody.ToArray());

        var live = Make();
        for (int k = 0; k < 30; k++) live.RunFrame();
        string got;
        try { live.LoadState(packed.ToArray()); got = live.Mcd == null ? "loaded, the Sega CD closed" : "loaded"; }
        catch (InvalidDataException e) { got = "refused: " + e.Message; }
        catch (Exception e) { got = "threw " + e.GetType().Name; }
        try { live.RunFrame(); } catch (Exception e) { got += $", then a frame threw {e.GetType().Name}"; }
        Check(got.StartsWith("loaded", StringComparison.Ordinal), $"mega drive: a state made after the Sega CD was closed loads on a console that has it ({got})");
        try { Directory.Delete(dir, true); } catch (IOException) { } // a scratch copy of the test disc: leaving it is harmless
    }

    /// <summary>A named NES state that empties an object field the console always has (the picture unit) is refused, and the
    /// console keeps every byte of its state (the walk set the fields before it; the undo load puts them back).</summary>
    static void StateEmptiesObject(Nes live)
    {
        var src = new Nes();
        src.LoadCartridge(Cartridge.FromBytes(src, StateCompatTest.MakeRom()));
        for (int k = 0; k < 10; k++) src.RunFrame();
        typeof(Nes).GetField("Ppu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!.SetValue(src, null);
        byte[] bad = src.SaveState();

        for (int k = 0; k < 10; k++) live.RunFrame();
        using var before = new MemoryStream();
        live.SaveStateRaw(before);
        string got;
        try { live.LoadState(bad); got = "loaded"; }
        catch (InvalidDataException e) { got = e.Message.Contains("Ppu", StringComparison.Ordinal) ? "refused" : "refused for another reason: " + e.Message; }
        catch (Exception e) { got = "threw " + e.GetType().Name; }
        using var after = new MemoryStream();
        live.SaveStateRaw(after);
        Check(got == "refused" && before.ToArray().AsSpan().SequenceEqual(after.ToArray()),
            $"state nulls: a named state that empties the picture unit is refused and the console unchanged ({got})");
    }

    /// <summary>
    /// A named (version 2) NES state whose layout table comes from the file: an array of structs with no fields (every element reads
    /// no bytes) and an array longer than its body can hold. Both are refused before the arrays are allocated, so a 110-byte file
    /// that means 30 million elements costs the emulator a few megabytes, not gigabytes.
    /// </summary>
    static void StateCraftedLayouts()
    {
        const long AllocLimit = 64L << 20;
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.FromBytes(nes, StateCompatTest.MakeRom()));
        uint crc = nes.Cart!.Crc;
        StateEmptiesObject(nes);
        RawLoadAllocation(nes, "NES", 512);

        // the root (NesCore.Nes) has one field, Items: an array of EmptyStruct, which has no fields; the body is padded to its length
        static byte[] Wrap(uint crc, MemoryStream body)
        {
            var file = new MemoryStream();
            using (var h = new BinaryWriter(file, System.Text.Encoding.UTF8, true))
            {
                h.Write(0x53534E45u); h.Write(2); h.Write(crc); h.Write(0u); h.Write((int)body.Length);
            }
            using (var z = new System.IO.Compression.BrotliStream(file, System.IO.Compression.CompressionLevel.Fastest, true))
                z.Write(body.GetBuffer(), 0, (int)body.Length);
            return file.ToArray();
        }
        static byte[] Craft(uint crc, int count, int bodyLength)
        {
            var body = new MemoryStream();
            using (var w = new BinaryWriter(body, System.Text.Encoding.UTF8, true))
            {
                w.Write((ushort)2);
                w.Write("NesCore.Nes"); w.Write((ushort)1); w.Write(""); w.Write("Items"); w.Write("asEmptyStruct");
                w.Write("EmptyStruct"); w.Write((ushort)0);
                w.Write((byte)1); w.Write(count); // TagNew, the length of the array
            }
            while (body.Length < bodyLength) body.WriteByte(0);
            return Wrap(crc, body);
        }
        // the same root with a second field, Pad: a 4000-byte byte array after the 16 empty structs. It makes the body its own length,
        // so nothing but the empty-layout check refuses the structs (they read no bytes, and a budget of a body's length allows them)
        static byte[] CraftWithPad(uint crc)
        {
            var body = new MemoryStream();
            using (var w = new BinaryWriter(body, System.Text.Encoding.UTF8, true))
            {
                w.Write((ushort)2);
                w.Write("NesCore.Nes"); w.Write((ushort)2); w.Write(""); w.Write("Items"); w.Write("asEmptyStruct"); w.Write(""); w.Write("Pad"); w.Write("ap6");
                w.Write("EmptyStruct"); w.Write((ushort)0);
                w.Write((byte)1); w.Write(16);
                w.Write((byte)1); w.Write(4000); w.Write(new byte[4000]);
            }
            return Wrap(crc, body);
        }
        var cases = new (string Name, byte[] File)[]
        {
            ("an array of 30 million empty structs in a 32 MB body", Craft(crc, 30_000_000, 32 << 20)),
            ("an array of 16 empty structs", Craft(crc, 16, 64)),
            // no bytes after the array: the trailing-data check would refuse a padded body whatever the layout says, so this one only
            // the empty layout refuses (the padded cases above are refused by the budget and the trailing check)
            ("an array of one empty struct, nothing after it", Craft(crc, 1, 0)),
            ("16 empty structs, then a 4000-byte array that makes the body its own length", CraftWithPad(crc)),
        };
        foreach (var (name, file) in cases)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            string got;
            try { nes.LoadState(file); got = "loaded"; }
            catch (InvalidDataException) { got = "refused"; }
            catch (Exception e) { got = "threw " + e.GetType().Name; }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Check(got == "refused" && allocated < AllocLimit, $"state lengths: {name} is refused ({got}, {allocated >> 20} MB allocated)");
        }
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

        // an item of an array of objects the console has: a state that empties it is refused, and the item is kept (the walk would
        // leave a null in a table the console reads; the array's own check does not see it)
        var kids = new Kids();
        string emptiesItem = "";
        try { StateSnapshot.Load(kids, Stream(tagNew, Len(1), tagNull), []); emptiesItem = "loaded"; }
        catch (InvalidDataException) { emptiesItem = "refused"; }
        catch (Exception e) { emptiesItem = "threw " + e.GetType().Name; }
        Check(emptiesItem == "refused" && kids.Items[0] is { Value: 1 },
            $"state nulls: an item of an array the console has is refused, and kept ({emptiesItem}, item {(kids.Items[0] == null ? "null" : kids.Items[0].Value)})");

        // an item of a [StateNullable] array of objects is never emptied (only an array of arrays may be): the state is refused, and the
        // object is still there
        var slots = new Slots();
        var keptItem = slots.Items[0];
        string emptiesSlot = "";
        try { StateSnapshot.Load(slots, Stream(tagNew, Len(1), tagNull), []); emptiesSlot = "loaded"; }
        catch (InvalidDataException) { emptiesSlot = "refused"; }
        catch (Exception e) { emptiesSlot = "threw " + e.GetType().Name; }
        Check(emptiesSlot == "refused" && ReferenceEquals(slots.Items[0], keptItem),
            $"state nulls: an item of a [StateNullable] array of objects is refused, and kept ({emptiesSlot})");

        var fine = Stream(tagNew, Len(8), new byte[8], tagNew, Len(9));
        try { StateSnapshot.Load(strict, fine, []); Check(strict.Must?.Value == 9, "state nulls: a state with both fields loads (Value 9)"); }
        catch (Exception e) { Check(false, $"state nulls: a state with both fields loads ({e.GetType().Name}: {e.Message})"); }

        // Holder.Kid is [StateNullable]: the state may empty it, and the load's validation can then refuse the state. The undo load
        // must give the object back (a failed validation is a failed load, as a failed walk is).
        var holder = new Holder();
        byte[] emptiesKid = Stream(tagNew, Len(4), new byte[4], tagNull, tagNew, Len(0));
        byte[] undo = Stream(tagNew, Len(4), new byte[4], tagNew, Len(7), tagNew, Len(1), new byte[4]);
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
    sealed class Kids { public Child[] Items = { new Child { Value = 1 } }; }
    sealed class Slots { [StateNullable] public Child?[] Items = { new Child { Value = 1 } }; }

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
        // The body is mutated and recompressed under the file's own header. Damage to the compressed bytes is Brotli's to refuse
        // (the walker never sees it), so it would test nothing of the walker. The header is the bytes before the Brotli stream.
        var rawMs = new MemoryStream();
        core.SaveStateRaw(rawMs);
        byte[] body = rawMs.ToArray();
        int headLen = HeaderLength(file, body);
        byte[] Repack(int n, byte[] raw)
        {
            var packed = new MemoryStream();
            packed.Write(file, 0, n);
            using (var z = new System.IO.Compression.BrotliStream(packed, System.IO.Compression.CompressionLevel.Fastest, true)) z.Write(raw);
            return packed.ToArray();
        }
        // a file with a named body (the Super NES): that body is mutated, found where it repacks to a file that loads
        if (headLen < 0)
            foreach (var (n, named) in NamedBodies(file))
            {
                try { core.LoadState(Repack(n, named)); (headLen, body) = (n, named); break; }
                catch (InvalidDataException) { }
            }
        byte[] Pack(byte[] raw) => Repack(headLen, raw);
        if (headLen < 0) { Check(false, $"{sys}: the state file's header is found before its body"); return; }
        try { core.LoadState(Pack(body)); }
        catch (Exception e) { Check(false, $"{sys}: the body repacked under its header does not load ({e.GetType().Name}: {e.Message})"); return; }
        // A length of 0x7FFFFFFF at every byte place of the first KB: the walker's lengths are there, and each must be refused (or load)
        // without allocating a length's worth of memory.
        // The cores turn the walker's failures into InvalidDataException, so the walker is judged by what it allocates before it refuses:
        // the bytes a load allocates (its own packing is not counted) must stay under 64 MB at every place.
        int sweepRefused = 0, sweepLoaded = 0, sweepOther = 0; string sweepFirst = "";
        long sweepMax = 0;
        for (int at = 0; at + 4 <= Math.Min(body.Length, 1024); at++)
        {
            var sweptBody = (byte[])body.Clone();
            BitConverter.GetBytes(0x7FFFFFFF).CopyTo(sweptBody, at);
            byte[] packed = Pack(sweptBody);
            long before = GC.GetAllocatedBytesForCurrentThread();
            try { core.LoadState(packed); sweepLoaded++; }
            catch (InvalidDataException) { sweepRefused++; }
            catch (Exception e) { sweepOther++; if (sweepFirst.Length == 0) sweepFirst = $"at byte {at}: {e.GetType().Name}"; }
            sweepMax = Math.Max(sweepMax, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Check(sweepOther == 0 && sweepMax < (64L << 20), $"{sys}: a length of 0x7FFFFFFF at any byte place of the first KB is refused or loads without allocating 64 MB ({sweepRefused} refused, {sweepLoaded} loaded, {sweepOther} other, most allocated {sweepMax >> 20} MB{(sweepOther > 0 ? ", first " + sweepFirst : "")})");
        core.LoadState(Pack(body)); // back to the state the refusals are compared with
        var rnd = new Random(11);
        int loaded = 0, refused = 0, other = 0, changed = 0, done = 0;
        string firstOther = "";
        for (int t = 0; t < tries; t++)
        {
            var mutBody = (byte[])body.Clone();
            // a third of the mutants land in the first kilobyte, where the walk's tags and lengths are: a random byte is mostly in a
            // big array of numbers, which loads whatever it says
            int at = t % 3 == 2 ? rnd.Next(mutBody.Length - 4) : rnd.Next(Math.Min(1024, mutBody.Length - 4));
            if (t % 2 == 0) BitConverter.GetBytes(0x7FFFFFFF).CopyTo(mutBody, at);
            else mutBody[at] ^= (byte)(1 + rnd.Next(255));
            byte[] mut = Pack(mutBody);
            var left = WalkLimit - started.Elapsed;
            if (left <= TimeSpan.Zero) break; // the walk's time is up: the check below counts the mutants not run
            var limit = left < WalkMutantLimit ? left : WalkMutantLimit;
            var console = core;
            var task = Task.Run(() => RunMutant(console, mut, h));
            if (!task.Wait(limit))
            {
                // the call is still running on its thread: the console it used is given up, and the walk goes on on a fresh one
                done++; other++; firstOther = firstOther.Length == 0 ? $"mutant {t} did not finish in {limit.TotalSeconds:F0} s (at {_mutantStage})" : firstOther;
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

    /// <summary>
    /// A state that empties an object the console always has (<paramref name="field"/>) is refused after the walk has set the fields
    /// before it, and the console keeps its state: the core's load catch undoes whatever the walk did, for any failure. The state is
    /// the emptied raw body packed under the destination's own header, so the header is not what refuses it: the walker is. A
    /// core whose files hold a named body (the Super NES) gets the emptied console's own file, which the named walk refuses.
    /// </summary>
    static void EmptiedObjectRefused(Func<IConsoleCore?> make, string sys, string field)
    {
        var src = make()!;
        for (int k = 0; k < 30; k++) { src.ApplyInput(Script(k)); src.RunFrame(); }
        var f = FieldOf(src.GetType(), field);
        object? keep = f.GetValue(src);
        f.SetValue(src, null);
        var emptied = new MemoryStream();
        src.SaveStateRaw(emptied);
        byte[] emptiedFile = src.SaveState();
        f.SetValue(src, keep);
        var dst = make()!;
        for (int k = 0; k < 40; k++) { dst.ApplyInput(Script(k)); dst.RunFrame(); } // another picture, so the walk changes fields
        uint h = dst.StateHash();
        var dstRaw = new MemoryStream();
        dst.SaveStateRaw(dstRaw);
        byte[] dstFile = dst.SaveState();
        byte[] bad = HeaderLength(dstFile, dstRaw.ToArray()) >= 0 ? WithHeaderOf(dstFile, dstRaw.ToArray(), emptied.ToArray()) : emptiedFile;
        string got, message = "";
        try { dst.LoadState(bad); got = "loaded"; }
        catch (InvalidDataException e) { got = "refused"; message = e.Message; }
        catch (Exception e) { got = "threw " + e.GetType().Name; }
        Check(got == "refused" && message.Contains(field) && dst.StateHash() == h,
            $"{sys}: a state that empties {field}, which the console always has, is refused by the walker naming it and the console unchanged ({got}: {message})");
    }

    /// <summary>The state file with <paramref name="raw"/> as its body: the bytes of <paramref name="file"/> before its Brotli stream
    /// (whose body is <paramref name="body"/>), then <paramref name="raw"/> compressed.</summary>
    static byte[] WithHeaderOf(byte[] file, byte[] body, byte[] raw)
    {
        int headLen = HeaderLength(file, body);
        if (headLen < 0) throw new InvalidOperationException("the state file's header is not found before its body");
        var packed = new MemoryStream();
        packed.Write(file, 0, headLen);
        using (var z = new System.IO.Compression.BrotliStream(packed, System.IO.Compression.CompressionLevel.Fastest, true)) z.Write(raw);
        return packed.ToArray();
    }

    static FieldInfo FieldOf(Type t, string name)
    {
        for (var b = t; b != null; b = b.BaseType)
            if (b.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } f) return f;
        throw new MissingFieldException(t.FullName, name);
    }

    /// <summary>Bytes a raw load allocates (rewind, run-ahead and rollback make one every frame): the least of five batches of 20 loads
    /// after warm-up (a batch can be raised by the runtime's own allocations, never lowered), at most <paramref name="limit"/>.</summary>
    static void RawLoadAllocation(IConsoleCore core, string sys, long limit)
    {
        for (int k = 0; k < 30; k++) { core.ApplyInput(Script(k)); core.RunFrame(); }
        using var ms = new MemoryStream();
        core.SaveStateRaw(ms);
        byte[] body = ms.ToArray();
        for (int i = 0; i < 3; i++) core.LoadStateRaw(body);
        long per = long.MaxValue;
        for (int batch = 0; batch < 5; batch++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) core.LoadStateRaw(body);
            per = Math.Min(per, (GC.GetAllocatedBytesForCurrentThread() - before) / 20);
        }
        Check(per <= limit, $"{sys}: a raw load allocates {per} bytes (the least of 5 batches; at most {limit})");
    }

    /// <summary>The length of a state file's header: the offset where its Brotli stream starts, the one that inflates to <paramref name="body"/>
    /// (-1 if none does).</summary>
    static int HeaderLength(byte[] file, byte[] body)
    {
        for (int n = 0; n < Math.Min(64, file.Length); n++)
        {
            try
            {
                using var z = new System.IO.Compression.BrotliStream(new MemoryStream(file, n, file.Length - n), System.IO.Compression.CompressionMode.Decompress);
                var inflated = new MemoryStream();
                z.CopyTo(inflated);
                if (inflated.ToArray().AsSpan().SequenceEqual(body)) return n;
            }
            catch (Exception e) when (e is IOException or InvalidOperationException) { } // not a Brotli stream at this offset: try the next
        }
        return -1;
    }

    /// <summary>For a core whose file does not hold its raw body (the Super NES writes a named one): the first place in the file's
    /// first 64 bytes where a Brotli stream may start, and what it inflates to (a stream started inside the header can inflate
    /// too: the caller takes the one that loads).</summary>
    static IEnumerable<(int HeadLength, byte[] Body)> NamedBodies(byte[] file)
    {
        for (int n = 4; n < Math.Min(64, file.Length); n++)
        {
            byte[] body;
            try
            {
                using var z = new System.IO.Compression.BrotliStream(new MemoryStream(file, n, file.Length - n), System.IO.Compression.CompressionMode.Decompress);
                var inflated = new MemoryStream();
                z.CopyTo(inflated);
                if (inflated.Length <= 64) continue;
                body = inflated.ToArray();
            }
            catch (Exception e) when (e is IOException or InvalidOperationException) { continue; }
            yield return (n, body);
        }
    }

    /// <summary>One mutant: load it, or check its refusal, then run its frames. Runs on the walk's own thread.</summary>
    static volatile string _mutantStage = "";

    static (Mutant Outcome, string Detail) RunMutant(IConsoleCore core, byte[] mut, uint h)
    {
        _mutantStage = "loading";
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
            _mutantStage = $"frame {f}";
            try { core.ApplyInput(Script(30 + f)); core.RunFrame(); }
            catch (Exception e) { return (Mutant.Failed, $"frame {f} after load: {e.GetType().Name} at {e.StackTrace?.Split('\n')[0].Trim()}"); }
            if (sw.Elapsed.TotalMilliseconds > WalkFrameLimitMs) return (Mutant.Failed, $"frame {f} after load took {sw.Elapsed.TotalMilliseconds:F0} ms");
        }
        return (Mutant.Loaded, "");
    }
}
