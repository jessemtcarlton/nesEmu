using System.Diagnostics;
using System.Runtime.InteropServices;
using NesCore;

namespace NesEmu;

/// <summary>Owns the Nes instance, the emulation thread, frame pacing, audio and input.</summary>
public sealed partial class EmulatorHost : IDisposable
{
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

    public const double NtscFps = 60.0988, PalFps = 50.0070;

    public readonly Nes Nes = new();
    /// <summary>Held around RunFrame and around every UI mutation of emulator state.</summary>
    public readonly object EmuLock = new();
    public readonly object FrontLock = new();
    /// <summary>Last completed frame, 0x00RRGGBB ints (copy under FrontLock).</summary>
    public readonly int[] Front = new int[Ppu.Width * Ppu.Height];

    public volatile bool Paused;
    /// <summary>Speed percent; 0 = unlimited.</summary>
    public volatile int SpeedPercent = 100;
    public long FramesRun;
    public double Fps;
    public string? RomPath { get; private set; }
    public string RomName => RomPath == null ? "" : Path.GetFileNameWithoutExtension(RomPath);
    public volatile bool IsFastForwarding;

    public event Action? FrameReady;
    public event Action<string>? Error;

    readonly Input _input = new();
    AudioOutput? _audio;
    Thread? _thread;
    volatile bool _quit;
    int _stepReq;
    readonly float[] _sampleBuf = new float[8192];

    public bool IsLoaded => Nes.IsLoaded;

    public void Start()
    {
        timeBeginPeriod(1);
        try { _audio = new AudioOutput(Nes.Apu.SampleRate); } catch { _audio = null; }
        _thread = new Thread(Loop) { IsBackground = true, Name = "Emulation", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    static string SavePath(string rom) => Path.Combine(Settings.SaveDir, Path.GetFileNameWithoutExtension(rom) + ".sav");

    void SaveBattery()
    {
        try
        {
            var cart = Nes.Cart;
            if (cart == null || !cart.HasBattery || RomPath == null) return;
            Directory.CreateDirectory(Settings.SaveDir);
            File.WriteAllBytes(SavePath(RomPath), cart.Mapper.SaveRam);
        }
        catch { }
    }

    string? StatePath(int slot) => RomPath == null ? null : Path.Combine(Settings.SaveDir, RomName + ".ss" + slot);
    public bool HasState(int slot) { var p = StatePath(slot); return p != null && File.Exists(p); }

    /// <summary>Writes a save state to slot 0-9 (between frames, under EmuLock).</summary>
    public void SaveState(int slot)
    {
        lock (EmuLock)
        {
            var path = StatePath(slot);
            if (!Nes.IsLoaded || path == null) throw new InvalidOperationException("No ROM loaded");
            var data = Nes.SaveState();
            Directory.CreateDirectory(Settings.SaveDir);
            File.WriteAllBytes(path, data);
        }
    }

    /// <summary>Loads a save state from slot 0-9. Throws FileNotFoundException if the slot is empty, InvalidDataException if it does not fit.</summary>
    public void LoadState(int slot)
    {
        lock (EmuLock)
        {
            var path = StatePath(slot);
            if (!Nes.IsLoaded || path == null) throw new InvalidOperationException("No ROM loaded");
            if (!File.Exists(path)) throw new FileNotFoundException("Slot " + slot + " is empty");
            Nes.LoadState(File.ReadAllBytes(path));
            ResetRewind();
            lock (FrontLock) Buffer.BlockCopy(Nes.Ppu.FrameBuffer, 0, Front, 0, Front.Length * 4);
        }
        _audio?.Clear();
    }

    /// <summary>Loads a ROM (throws on failure; the running state is untouched in that case).</summary>
    public void LoadRom(string path, string? patchPath = null)
    {
        lock (EmuLock)
        {
            var cart = patchPath == null ? Cartridge.Load(Nes, path)
                : Cartridge.Load(Nes, File.ReadAllBytes(path), path, File.ReadAllBytes(patchPath), Path.GetFileName(patchPath));
            SaveBattery();
            Nes.LoadCartridge(cart);
            ResetRewind();
            RomPath = path;
            PatchStatus = cart.PatchedWith != null ? "Patched with " + cart.PatchedWith : cart.PatchWarning != null ? "Patch not applied: " + cart.PatchWarning : null;
            LoadCheats();
            try
            {
                if (cart.HasBattery && File.Exists(SavePath(path)))
                {
                    var data = File.ReadAllBytes(SavePath(path));
                    Array.Copy(data, cart.Mapper.SaveRam, Math.Min(data.Length, cart.Mapper.SaveRam.Length));
                }
            }
            catch { }
            lock (FrontLock) Array.Clear(Front);
            Paused = false;
            Interlocked.Exchange(ref FramesRun, 0);
        }
        _audio?.Clear();
    }

    public void Reset() { lock (EmuLock) if (Nes.IsLoaded) Nes.Reset(); }
    public void PowerCycle() { lock (EmuLock) if (Nes.IsLoaded) Nes.PowerOn(); }
    public void Poke(ushort addr, byte value) { lock (EmuLock) if (Nes.IsLoaded) Nes.Poke(addr, value); }
    public void StepFrame() => Interlocked.Exchange(ref _stepReq, 1);

    void Loop()
    {
        var sw = Stopwatch.StartNew();
        long freq = Stopwatch.Frequency;
        long next = sw.ElapsedTicks, fpsStart = next;
        int fpsCount = 0;
        long lastNotify = 0;
        while (!_quit)
        {
            bool step = Interlocked.Exchange(ref _stepReq, 0) != 0;
            if (!Nes.IsLoaded || ((Paused || Nes.Debugger is { Broken: true }) && !step))
            {
                _audio?.Pump();
                Thread.Sleep(5);
                next = sw.ElapsedTicks; fpsStart = next; fpsCount = 0;
                continue;
            }
            bool ff = _input.FastForwardHeld;
            IsFastForwarding = ff;
            int speed = SpeedPercent;
            bool frameDone = true;
            try
            {
                _input.Apply(Nes.Pads);
                lock (EmuLock)
                {
                    // Rewind is suspended while the debugger is attached (its re-render would hit breakpoints).
                    if (Nes.Debugger != null || !RewindTick())
                    {
                        frameDone = Nes.RunFrame();
                        if (frameDone) RewindCapture();
                        int n = Nes.Apu.ReadSamples(_sampleBuf);
                        if (n > 0 && !ff && speed == 100 && !Paused) _audio?.Enqueue(_sampleBuf, n);
                    }
                }
            }
            catch (Exception ex)
            {
                Paused = true;
                Error?.Invoke("Emulation error: " + ex.Message);
                continue;
            }
            lock (FrontLock)
                Buffer.BlockCopy(Nes.Ppu.FrameBuffer, 0, Front, 0, Front.Length * 4);
            if (!frameDone) { FrameReady?.Invoke(); continue; } // stopped mid-frame by the debugger
            Interlocked.Increment(ref FramesRun);
            _audio?.Pump();
            long t = sw.ElapsedTicks;
            if (t - lastNotify >= freq / 60) { lastNotify = t; FrameReady?.Invoke(); }

            fpsCount++;
            if (t - fpsStart >= freq) { Fps = fpsCount * (double)freq / (t - fpsStart); fpsCount = 0; fpsStart = t; }

            if (ff || speed == 0) { next = sw.ElapsedTicks; continue; }
            double ft = freq / ((Nes.Region == NesCore.Region.Pal ? PalFps : NtscFps) * speed / 100.0);
            if (speed == 100 && !IsRewinding && _audio is { Available: true })
            {
                // nudge by queue fill: target ~3 buffers; +-2% max
                double err = (_audio.QueuedSamples - AudioOutput.TargetSamples) / (double)AudioOutput.TargetSamples;
                ft *= 1.0 + Math.Clamp(err * 0.02, -0.02, 0.02);
            }
            next += (long)ft;
            long now = sw.ElapsedTicks;
            if (now > next + freq / 10) { next = now; continue; }
            while (true)
            {
                long rem = next - sw.ElapsedTicks;
                if (rem <= 0) break;
                if (rem > freq / 500) Thread.Sleep(1); else Thread.SpinWait(50);
            }
            _audio?.Pump();
        }
    }

    public void Dispose()
    {
        _quit = true;
        _thread?.Join(1000);
        lock (EmuLock) SaveBattery();
        _audio?.Dispose();
        timeEndPeriod(1);
    }
}
