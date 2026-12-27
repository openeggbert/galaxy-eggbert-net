using GalaxyEggbert.Game;
using Microsoft.Xna.Framework;

namespace GalaxyEggbert.Web;

/// <summary>The telephone's accelerometer as the page gets it (the devicemotion event); galaxy.js turns it to the screen as it is held.</summary>
internal sealed class WebTiltSensor : ITiltSensor
{
    private bool started_;

    public bool Supported => Page.TiltPresent();

    public bool Start()
    {
        if (!Supported) return false;
        Page.TiltStart();
        return started_ = true;
    }

    public void Stop() => started_ = false;

    public bool TryRead(out Vector3 acceleration)
    {
        acceleration = new Vector3((float)Page.Tilt(0), (float)Page.Tilt(1), (float)Page.Tilt(2));
        return started_ && !float.IsNaN(acceleration.X);
    }

    public void Dispose() => Stop();
}
