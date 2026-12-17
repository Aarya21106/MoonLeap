namespace MoonLeap.Core.Ui;

/// <summary>A point or offset in screen pixels (y grows downward).</summary>
public readonly record struct Vec2(double X, double Y)
{
    public static Vec2 operator +(Vec2 a, Vec2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec2 operator -(Vec2 a, Vec2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec2 operator *(Vec2 a, double k) => new(a.X * k, a.Y * k);
    public double Length => Math.Sqrt(X * X + Y * Y);
}

/// <summary>
/// The shapes and timings of the Moon companion's movement, with no window code, so they can be tested. Positions are
/// the companion window's top-left corner in screen pixels. The flight (a gentle arc with smoothstep easing) follows
/// the ideas of Clicky (MIT).
/// </summary>
public static class CompanionMotion
{
    /// <summary>How long one error shake lasts.</summary>
    public const double ShakeSeconds = 0.45;

    /// <summary>How long Done keeps animating while it settles.</summary>
    public const double SettleSeconds = 0.6;

    /// <summary>Where the moon rests relative to the pointer, at 100% scale.</summary>
    public static readonly Vec2 FollowOffset = new(18, 22);

    /// <summary>Seconds for a flight of this many pixels: distance/800, kept between 0.6 and 1.4.</summary>
    public static double Duration(double distance) => Math.Clamp(distance / 800.0, 0.6, 1.4);

    /// <summary>How far the control point sits off the straight path: 20% of the distance, at most 80 px.</summary>
    public static double ArcHeight(double distance) => Math.Min(Math.Max(distance, 0) * 0.2, 80);

    /// <summary>Smoothstep easing, t clamped to 0..1.</summary>
    public static double Smoothstep(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Where the moon rests beside the pointer. <paramref name="scale"/> is the display scale (1.0 = 96 dpi).</summary>
    public static Vec2 FollowTarget(Vec2 cursor, double scale) => cursor + FollowOffset * scale;

    /// <summary>
    /// Top-left position for a <paramref name="size"/>-pixel companion in the bottom-right corner of a work area,
    /// <paramref name="margin"/> pixels in from the edges, never outside the area's top-left.
    /// </summary>
    public static Vec2 CornerTarget(double left, double top, double right, double bottom, double size, double margin = 24)
    {
        var x = Math.Max(left, right - margin - size);
        var y = Math.Max(top, bottom - margin - size);
        return new Vec2(x, y);
    }

    /// <summary>Horizontal offset of the single damped error shake; 0 after <see cref="ShakeSeconds"/> and when motion is off.</summary>
    public static double ShakeOffset(double secondsSinceError, bool motion)
    {
        if (!motion || secondsSinceError < 0 || secondsSinceError >= ShakeSeconds) return 0;
        var t = secondsSinceError / ShakeSeconds;
        return 8 * (1 - t) * Math.Sin(2 * Math.PI * 3 * t);
    }

    /// <summary>
    /// Resting breath: Idle swells very slowly between 0.97 and 1.0 (a 4 s cycle). Other states return 1 (Listening's
    /// pulse follows the microphone level and is driven separately). Always 1 when motion is off.
    /// </summary>
    public static double BreathScale(double seconds, CompanionState state, bool motion)
    {
        if (!motion || state != CompanionState.Idle) return 1;
        return 0.985 + 0.015 * Math.Cos(2 * Math.PI * seconds / 4.0);
    }

    /// <summary>
    /// Whether the window has to keep repainting. False at rest, so the frame timer can stop and use no CPU.
    /// </summary>
    public static bool NeedsFrames(CompanionState state, bool flying, bool motion, double secondsInState)
    {
        if (flying) return true;
        if (!motion) return false;
        return state switch
        {
            CompanionState.Listening or CompanionState.Thinking or CompanionState.Working => true,
            CompanionState.Error => secondsInState < ShakeSeconds,
            CompanionState.Done => secondsInState < SettleSeconds,
            _ => false,
        };
    }
}

/// <summary>
/// One flight of the companion from <see cref="From"/> to <see cref="To"/>: a quadratic bezier through
/// <see cref="Control"/>, timed with smoothstep easing. With motion off (or no distance to cover) it lands instantly.
/// </summary>
public sealed class CompanionFlight
{
    private CompanionFlight(Vec2 from, Vec2 to, Vec2 control, double start, double duration, bool motion)
    {
        From = from;
        To = to;
        Control = control;
        StartSeconds = start;
        Duration = duration;
        Motion = motion;
    }

    public Vec2 From { get; }
    public Vec2 To { get; }
    public Vec2 Control { get; }
    public double StartSeconds { get; }

    /// <summary>Seconds the flight takes; 0 when motion is off or the distance is under a pixel.</summary>
    public double Duration { get; }

    public bool Motion { get; }

    public static CompanionFlight Start(Vec2 from, Vec2 to, double startSeconds, bool motion)
    {
        var delta = to - from;
        var distance = delta.Length;
        if (!motion || distance < 1 || double.IsNaN(distance)) return new CompanionFlight(from, to, to, startSeconds, 0, motion);

        // Unit perpendicular to the path, chosen to point up the screen (negative y); for a vertical path, to the left.
        var n = new Vec2(-delta.Y / distance, delta.X / distance);
        if (n.Y > 0 || (n.Y == 0 && n.X > 0)) n = n * -1;
        var mid = new Vec2((from.X + to.X) / 2, (from.Y + to.Y) / 2);
        var control = mid + n * CompanionMotion.ArcHeight(distance);
        return new CompanionFlight(from, to, control, startSeconds, CompanionMotion.Duration(distance), motion);
    }

    /// <summary>Eased progress, 0..1, never decreasing with time.</summary>
    public double ProgressAt(double nowSeconds)
    {
        if (Duration <= 0) return 1;
        return CompanionMotion.Smoothstep((nowSeconds - StartSeconds) / Duration);
    }

    public bool IsDoneAt(double nowSeconds) => Duration <= 0 || nowSeconds >= StartSeconds + Duration;

    public Vec2 PositionAt(double nowSeconds)
    {
        if (IsDoneAt(nowSeconds)) return To;
        var u = ProgressAt(nowSeconds);
        if (u <= 0) return From;
        var a = (1 - u) * (1 - u);
        var b = 2 * (1 - u) * u;
        var c = u * u;
        return new Vec2(a * From.X + b * Control.X + c * To.X, a * From.Y + b * Control.Y + c * To.Y);
    }

    /// <summary>Direction of travel in radians (screen coordinates, 0 = right, positive = clockwise/down).</summary>
    public double AngleAt(double nowSeconds)
    {
        var u = ProgressAt(nowSeconds);
        var d = (Control - From) * (2 * (1 - u)) + (To - Control) * (2 * u);
        if (d.Length < 1e-9) d = To - From;
        return d.Length < 1e-9 ? 0 : Math.Atan2(d.Y, d.X);
    }

    /// <summary>A small swell mid-flight: 1 + 0.12·sin(π·progress). Exactly 1 when motion is off or the flight is instant.</summary>
    public double ScaleAt(double nowSeconds)
    {
        if (!Motion || Duration <= 0) return 1;
        return 1 + 0.12 * Math.Sin(Math.PI * ProgressAt(nowSeconds));
    }
}
