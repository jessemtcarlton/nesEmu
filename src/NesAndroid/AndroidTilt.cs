using Android.Content;
using Android.Hardware;
using NesCore.Sensors;

namespace NesAndroid;

/// <summary>
/// Tilt for MBC7 cartridges from the device's gravity sensor (the accelerometer where there is none), registered only while a tilt
/// game reads it (<see cref="Read"/> starts it; <see cref="Stop"/> when the game ends or the app leaves the screen). Readings
/// follow the screen's rotation and are taken relative to <see cref="Level"/> ("set current position as level"), scaled by
/// <see cref="Sensitivity"/> (shared maths: <see cref="TiltMath"/>).
/// </summary>
public sealed class AndroidTilt(Context context) : Java.Lang.Object, ISensorEventListener, ITiltSource
{
    SensorManager? _manager;
    bool _registered;
    volatile float _ax, _ay;
    volatile bool _have;
    volatile int _rotation;

    /// <summary>The screen's rotation in quarter turns (Surface.ROTATION_*), from the activity.</summary>
    public Func<int> DisplayRotation = () => 0;
    /// <summary>The reading that counts as level (screen axes, g).</summary>
    public TiltReading Level;
    /// <summary>Multiplies the tilt (1 = as felt).</summary>
    public volatile float Sensitivity = 1f;
    /// <summary>The device has a gravity sensor or an accelerometer.</summary>
    public bool Available => Manager?.GetDefaultSensor(SensorType.Gravity) != null || Manager?.GetDefaultSensor(SensorType.Accelerometer) != null;

    SensorManager? Manager => _manager ??= context.GetSystemService(Context.SensorService) as SensorManager;

    public TiltReading Read()
    {
        if (!_registered) Start();
        return _have ? TiltMath.Input(_ax, _ay, _rotation, Level, Sensitivity) : TiltReading.Level;
    }

    /// <summary>The current reading in screen axes before calibration (to store as <see cref="Level"/>), or null with no reading yet.</summary>
    public TiltReading? Current => _have ? TiltMath.Screen(_ax, _ay, _rotation) : null;

    void Start()
    {
        _registered = true; // also when there is no sensor: no retry every frame
        var m = Manager;
        var sensor = m?.GetDefaultSensor(SensorType.Gravity) ?? m?.GetDefaultSensor(SensorType.Accelerometer);
        if (m == null || sensor == null) return;
        m.RegisterListener(this, sensor, SensorDelay.Game);
    }

    /// <summary>Stops listening (game ended, app in the background); the next <see cref="Read"/> starts again.</summary>
    public void Stop()
    {
        if (!_registered) return;
        _registered = false;
        _have = false;
        Manager?.UnregisterListener(this);
    }

    public void OnSensorChanged(SensorEvent? e)
    {
        var v = e?.Values;
        if (v == null || v.Count < 2) return;
        _ax = v[0]; _ay = v[1];
        _rotation = DisplayRotation(); // on the main thread, with each reading: rotation changes do not restart the activity
        _have = true;
    }

    public void OnAccuracyChanged(Sensor? sensor, SensorStatus accuracy) { }
}
