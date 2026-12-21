using Android.Content;
using Android.Hardware;
using Android.OS;

namespace NesAndroid;

/// <summary>
/// The Pokémon Mini's motion hardware on the phone: its shock sensor from the accelerometer (a jolt: the change in acceleration
/// between two readings above <see cref="Threshold"/>, then quiet for <see cref="HoldMs"/> so one shake is one press) and its
/// rumble motor on the phone's vibrator. The sensor is registered only while a Pokémon Mini game reads it (<see cref="Shaking"/>
/// starts it, as AndroidTilt does for the Game Boy's tilt cartridges); <see cref="Stop"/> when the game ends or the app leaves
/// the screen, which also stops the vibrator.
/// </summary>
public sealed class AndroidMotion(Context context) : Java.Lang.Object, ISensorEventListener
{
    /// <summary>A change of acceleration (m/s², between two readings) that counts as a shake: a firm flick of the phone, not walking.</summary>
    public const float Threshold = 12f;
    /// <summary>How long a shake is held pressed (ms); the core reacts on the press, so a longer jolt is still one shake.</summary>
    public const int HoldMs = 120;
    /// <summary>After a shake, readings are ignored this long (ms): the phone's swing back is not a second shake.</summary>
    public const int QuietMs = 350;

    SensorManager? _manager;
    bool _registered, _have;
    float _x, _y, _z;
    long _pressedUntil, _quietUntil;
    Vibrator? _vibrator;
    bool _vibrating;
    readonly Lock _vibLock = new();

    SensorManager? Manager => _manager ??= context.GetSystemService(Context.SensorService) as SensorManager;
    /// <summary>The device has an accelerometer.</summary>
    public bool Available => Manager?.GetDefaultSensor(SensorType.Accelerometer) != null;

    /// <summary>The shake is held this frame (emulation thread); the first call starts listening.</summary>
    public bool Shaking
    {
        get
        {
            if (!_registered) Start();
            return System.Environment.TickCount64 < Interlocked.Read(ref _pressedUntil);
        }
    }

    void Start()
    {
        _registered = true; // also when there is no sensor: no retry every frame
        var m = Manager;
        var sensor = m?.GetDefaultSensor(SensorType.Accelerometer);
        if (m == null || sensor == null) return;
        m.RegisterListener(this, sensor, SensorDelay.Game);
    }

    /// <summary>Stops listening and the vibrator (game ended, app in the background); the next <see cref="Shaking"/> starts again.</summary>
    public void Stop()
    {
        Vibrate(false);
        if (!_registered) return;
        _registered = false;
        _have = false;
        Manager?.UnregisterListener(this);
    }

    public void OnSensorChanged(SensorEvent? e)
    {
        var v = e?.Values;
        if (v == null || v.Count < 3) return;
        float x = v[0], y = v[1], z = v[2];
        long now = System.Environment.TickCount64;
        if (_have && now >= _quietUntil)
        {
            float dx = x - _x, dy = y - _y, dz = z - _z;
            if (dx * dx + dy * dy + dz * dz > Threshold * Threshold)
            {
                Interlocked.Exchange(ref _pressedUntil, now + HoldMs);
                _quietUntil = now + QuietMs;
            }
        }
        _x = x; _y = y; _z = z; _have = true;
    }

    public void OnAccuracyChanged(Sensor? sensor, SensorStatus accuracy) { }

    /// <summary>Runs or stops the vibrator (any thread; only a change reaches the system).</summary>
    public void Vibrate(bool on)
    {
        lock (_vibLock)
        {
            if (on == _vibrating) return;
            _vibrating = on;
            try
            {
                var vib = _vibrator ??= DefaultVibrator();
                if (vib == null || !vib.HasVibrator) return;
                if (!on) { vib.Cancel(); return; }
                // on until cancelled: a 1 s pulse repeated from the start
                if (OperatingSystem.IsAndroidVersionAtLeast(26)) vib.Vibrate(VibrationEffect.CreateWaveform([0, 1000], 0));
                else VibrateLegacy(vib);
            }
            catch (Java.Lang.Exception) { } // no vibrator service, or a vendor's refusal: the game runs without it
        }
    }

    Vibrator? DefaultVibrator()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
            return (context.GetSystemService(Context.VibratorManagerService) as VibratorManager)?.DefaultVibrator;
        return LegacyVibrator();
    }

    [System.Runtime.Versioning.ObsoletedOSPlatform("android31.0")]
    Vibrator? LegacyVibrator() => context.GetSystemService(Context.VibratorService) as Vibrator;

    [System.Runtime.Versioning.ObsoletedOSPlatform("android26.0")]
    static void VibrateLegacy(Vibrator vib) => vib.Vibrate([0, 1000], 0);
}
