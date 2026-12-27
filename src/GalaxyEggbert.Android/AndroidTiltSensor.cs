using System;
using Android.App;
using Android.Content;
using Android.Hardware;
using Android.Runtime;
using Android.Views;
using GalaxyEggbert.Game;
using Microsoft.Xna.Framework;

namespace GalaxyEggbert.Droid;

/// <summary>The telephone's accelerometer, turned into the frame of the screen: the two landscapes are held the other way round.</summary>
public sealed class AndroidTiltSensor(Activity activity) : Java.Lang.Object, ITiltSensor, ISensorEventListener
{
    private const float kGravity = 9.80665f;

    private readonly SensorManager? manager_ = activity.GetSystemService(Context.SensorService) as SensorManager;
    private readonly object lock_ = new();
    private Vector3 device_;
    private bool read_;

    public bool Supported => manager_?.GetDefaultSensor(SensorType.Accelerometer) != null;

    public bool Start()
    {
        read_ = false;
        return manager_?.GetDefaultSensor(SensorType.Accelerometer) is { } sensor && manager_.RegisterListener(this, sensor, SensorDelay.Game);
    }

    public void Stop() => manager_?.UnregisterListener(this);

    public void OnSensorChanged(SensorEvent? e)
    {
        if (e?.Values is not { Count: >= 3 } values) return;
        lock (lock_) (device_, read_) = (new Vector3(values[0], values[1], values[2]) / kGravity, true);
    }

    public void OnAccuracyChanged(Sensor? sensor, [GeneratedEnum] SensorStatus accuracy) { }

    public bool TryRead(out Vector3 acceleration)
    {
        Vector3 v;
        bool read;
        lock (lock_) (v, read) = (device_, read_);
        acceleration = activity.WindowManager?.DefaultDisplay?.Rotation switch
        {
            SurfaceOrientation.Rotation90 => new Vector3(-v.Y, v.X, v.Z),
            SurfaceOrientation.Rotation180 => new Vector3(-v.X, -v.Y, v.Z),
            SurfaceOrientation.Rotation270 => new Vector3(v.Y, -v.X, v.Z),
            _ => v,
        };
        return read;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Stop();
        base.Dispose(disposing);
    }
}
