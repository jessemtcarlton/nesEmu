using System.Diagnostics;
using System.Runtime.InteropServices;

/// <summary>Keeps NesTest from swamping the machine (several runs, e.g. a library diff that launches Mesen
/// per ROM, may be going at once):
/// - the whole process tree (NesTest + any Mesen it starts) runs at below-normal priority inside a Windows
///   job object whose memory is capped (NES_TEST_MEM_MB, default 4096); children die with NesTest;
/// - parallel loops use at most <see cref="MaxThreads"/> workers (NES_TEST_THREADS, at most 8);
/// - each parallel work item also takes one of 8 machine-wide slots (named mutexes), so concurrent NesTest
///   processes together never run more than 8 items. Mutexes rather than a semaphore: a killed process's
///   slot is released (abandoned) instead of leaking.</summary>
static class Limits
{
    public const int Cap = 8;
    public static readonly int MaxThreads = Math.Clamp(
        int.TryParse(Environment.GetEnvironmentVariable("NES_TEST_THREADS"), out var t) ? t : Cap, 1, Math.Min(Cap, Environment.ProcessorCount));
    static readonly long MemoryMb = long.TryParse(Environment.GetEnvironmentVariable("NES_TEST_MEM_MB"), out var m) && m > 0 ? m : 4096;
    static Mutex[]? _slots;
    static IntPtr _job; // kept open for the process lifetime (closing it would kill the tree)

    public static void Init()
    {
        try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            _job = CreateJobObject(IntPtr.Zero, null);
            if (_job == IntPtr.Zero) return;
            var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            info.Basic.LimitFlags = JOB_OBJECT_LIMIT_PRIORITY_CLASS | JOB_OBJECT_LIMIT_JOB_MEMORY | JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
            info.Basic.PriorityClass = BELOW_NORMAL_PRIORITY_CLASS;
            info.JobMemoryLimit = checked((UIntPtr)(ulong)(MemoryMb << 20));
            int size = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
            IntPtr p = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(info, p, false);
                if (SetInformationJobObject(_job, 9 /* JobObjectExtendedLimitInformation */, p, (uint)size))
                    AssignProcessToJobObject(_job, Process.GetCurrentProcess().Handle);
            }
            finally { Marshal.FreeHGlobal(p); }
        }
        catch { /* limits are best effort; never fail a test run over them */ }
    }

    /// <summary>Clamps a requested worker count (--jobs) to the cap.</summary>
    public static int Jobs(int requested) => Math.Clamp(requested, 1, MaxThreads);

    /// <summary>Takes one machine-wide slot (blocks until free); dispose to release. Must be released on the
    /// thread that took it (true for a Parallel loop body).</summary>
    public static IDisposable Slot()
    {
        if (!OperatingSystem.IsWindows()) return new Release(null);
        _slots ??= Enumerable.Range(0, Cap).Select(i => new Mutex(false, @"Local\NesTest.Slot" + i)).ToArray();
        int k;
        try { k = WaitHandle.WaitAny(_slots); }
        catch (AbandonedMutexException e) { k = e.MutexIndex; } // previous owner died: the slot is ours now
        return new Release(_slots[k]);
    }

    sealed class Release(Mutex? m) : IDisposable
    {
        Mutex? _m = m;
        public void Dispose() { _m?.ReleaseMutex(); _m = null; }
    }

    public static void ForEach<T>(IEnumerable<T> items, int jobs, Action<T> body) =>
        Parallel.ForEach(items, new ParallelOptions { MaxDegreeOfParallelism = Jobs(jobs) }, x => { using (Slot()) body(x); });

    public static void For(int from, int to, Action<int> body) =>
        Parallel.For(from, to, new ParallelOptions { MaxDegreeOfParallelism = MaxThreads }, i => { using (Slot()) body(i); });

    const uint JOB_OBJECT_LIMIT_PRIORITY_CLASS = 0x20, JOB_OBJECT_LIMIT_JOB_MEMORY = 0x200,
               JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000, BELOW_NORMAL_PRIORITY_CLASS = 0x4000;

    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct IO_COUNTERS { public ulong R, W, O, RB, WB, OB; }
    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION Basic;
        public IO_COUNTERS Io;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }
    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string? name);
    [DllImport("kernel32", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int cls, IntPtr info, uint len);
    [DllImport("kernel32", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proc);
}
