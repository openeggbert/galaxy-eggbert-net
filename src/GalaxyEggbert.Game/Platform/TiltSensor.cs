using System;
using System.Globalization;
using Microsoft.Xna.Framework;
#if FNA
using SDL3;
#endif

namespace GalaxyEggbert.Game;

/// <summary>An accelerometer: what it feels, in g, in the frame of the screen as it is held (x to the right, y up, z out of it). At rest that
/// is the way up, so that the right side lowered reads x &lt; 0.</summary>
public interface ITiltSensor : IDisposable
{
    /// <summary>Whether there is one now; a controller may come and go.</summary>
    bool Supported { get; }

    bool Start();

    void Stop();

    bool TryRead(out Vector3 acceleration);
}

/// <summary>The platform's sensor. The telephone's and the web page's programs set their own before the game is made.</summary>
public static class TiltSensors
{
    public static Func<ITiltSensor>? Create { get; set; }

    public static ITiltSensor Default() => Create?.Invoke() ??
#if FNA
        new SdlTiltSensor();
#else
        new NoTiltSensor();
#endif
}

public sealed class NoTiltSensor : ITiltSensor
{
    public bool Supported => false;
    public bool Start() => false;
    public void Stop() { }

    public bool TryRead(out Vector3 acceleration)
    {
        acceleration = default;
        return false;
    }

    public void Dispose() { }
}

/// <summary>A sensor for trying things out without one: GALAXY_TILT=0,-0.2,0.2 leans it by each of the numbers (x, in g) for a second, the last
/// one for good.</summary>
public sealed class ScriptedTiltSensor(float[] leans) : ITiltSensor
{
    private double startedAt_;

    public static ScriptedTiltSensor? FromEnvironment()
    {
        if (Environment.GetEnvironmentVariable("GALAXY_TILT") is not { Length: > 0 } script) return null;
        return new ScriptedTiltSensor(Array.ConvertAll(script.Split(','), part => float.Parse(part, CultureInfo.InvariantCulture)));
    }

    public bool Supported => true;

    public bool Start()
    {
        startedAt_ = Clock.Now;
        return true;
    }

    public void Stop() { }

    public bool TryRead(out Vector3 acceleration)
    {
        float x = leans[(int)Math.Min(Clock.Now - startedAt_, leans.Length - 1)];
        acceleration = new Vector3(x, MathF.Sqrt(Math.Max(0.0f, 1.0f - x * x)), 0.0f);
        return true;
    }

    public void Dispose() { }
}

#if FNA
/// <summary>The computer's own accelerometer (a tablet's, a handheld's), else the first controller that has one: it is tilted like a wheel.</summary>
public sealed unsafe class SdlTiltSensor : ITiltSensor
{
    private const float kGravity = 9.80665f;
    private const SDL.SDL_SensorType kAccelerometer = SDL.SDL_SensorType.SDL_SENSOR_ACCEL;

    private readonly bool ready_ = SDL.SDL_InitSubSystem(SDL.SDL_InitFlags.SDL_INIT_SENSOR);
    private IntPtr sensor_;
    private bool started_;

    public bool Supported => BuiltIn() != 0 || Controller() != IntPtr.Zero;

    private uint BuiltIn()
    {
        if (!ready_) return 0;
        uint found = 0;
        IntPtr list = SDL.SDL_GetSensors(out int count);
        if (list == IntPtr.Zero) return 0;
        for (int i = 0; i < count && found == 0; ++i)
            if (SDL.SDL_GetSensorTypeForID(((uint*)list)[i]) == kAccelerometer) found = ((uint*)list)[i];
        SDL.SDL_free(list);
        return found;
    }

    /// <summary>One that FNA has open.</summary>
    private static IntPtr Controller()
    {
        IntPtr found = IntPtr.Zero;
        IntPtr list = SDL.SDL_GetGamepads(out int count);
        if (list == IntPtr.Zero) return found;
        for (int i = 0; i < count && found == IntPtr.Zero; ++i)
        {
            IntPtr gamepad = SDL.SDL_GetGamepadFromID(((uint*)list)[i]);
            if (gamepad != IntPtr.Zero && SDL.SDL_GamepadHasSensor(gamepad, kAccelerometer)) found = gamepad;
        }
        SDL.SDL_free(list);
        return found;
    }

    public bool Start()
    {
        started_ = true;
        if (sensor_ == IntPtr.Zero && BuiltIn() is not 0 and var id) sensor_ = SDL.SDL_OpenSensor(id);
        return sensor_ != IntPtr.Zero || Controller() != IntPtr.Zero;
    }

    public void Stop()
    {
        started_ = false;
        if (sensor_ != IntPtr.Zero) SDL.SDL_CloseSensor(sensor_);
        else if (Controller() is var gamepad && gamepad != IntPtr.Zero) SDL.SDL_SetGamepadSensorEnabled(gamepad, kAccelerometer, false);
        sensor_ = IntPtr.Zero;
    }

    public bool TryRead(out Vector3 acceleration)
    {
        acceleration = default;
        if (!started_) return false;
        float* data = stackalloc float[3];
        if (sensor_ != IntPtr.Zero)
        {
            if (!SDL.SDL_GetSensorData(sensor_, data, 3)) return false;
        }
        else
        {
            IntPtr gamepad = Controller();
            if (gamepad == IntPtr.Zero || !SDL.SDL_SetGamepadSensorEnabled(gamepad, kAccelerometer, true) ||
                !SDL.SDL_GetGamepadSensorData(gamepad, kAccelerometer, data, 3)) return false;
        }
        acceleration = new Vector3(data[0], data[1], data[2]) / kGravity;
        return acceleration != Vector3.Zero; // nothing has come from it yet
    }

    public void Dispose()
    {
        Stop();
        if (ready_) SDL.SDL_QuitSubSystem(SDL.SDL_InitFlags.SDL_INIT_SENSOR);
    }
}
#endif
