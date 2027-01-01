using System;

namespace BifrostReceiver.Input;

/// <summary>Conversions from Apple Pencil units to the Windows Ink pen model.</summary>
public static class PenMath
{
    private const double RadToDeg = 180.0 / Math.PI;
    private const double HalfPi = Math.PI / 2.0;

    /// <summary>
    /// Converts Apple's altitude/azimuth pair to Windows pen tilt X/Y in degrees.
    /// The spherical -> planar formula follows the W3C Pointer Events algorithm
    /// (tiltX = atan2(cos(azimuth), tan(altitude)), tiltY = ...), so large tilts
    /// stay accurate instead of using the common (and wrong) 90 - altitude plan
    /// approximation.
    /// </summary>
    public static (int TiltX, int TiltY) TiltFromApple(float altitudeRadians, float azimuthRadians)
    {
        (double x, double y) = TiltFromAppleDegrees(altitudeRadians, azimuthRadians);
        return (ClampTilt((int)Math.Round(x)), ClampTilt((int)Math.Round(y)));
    }

    public static (double TiltX, double TiltY) TiltFromAppleDegrees(float altitudeRadians, float azimuthRadians)
    {
        double altitude = Math.Clamp(altitudeRadians, 0.0, HalfPi);
        double azimuth = azimuthRadians;

        double tanAltitude = Math.Tan(altitude);
        double cosAzimuth = Math.Cos(azimuth);
        double sinAzimuth = Math.Sin(azimuth);

        if (tanAltitude < 1e-7)
        {
            // The pen is lying flat. The spec's cardinal cases are the limits
            // of atan2; handle them explicitly so 90-degree tilts survive.
            // Float radians from UIKit are not exactly pi/2; treat values
            // within ~1e-6 as the cardinal case instead of leaking a -90 tilt.
            double x = Math.Abs(cosAzimuth) < 1e-6 ? 0.0 : Math.Sign(cosAzimuth) * 90.0;
            double y = Math.Abs(sinAzimuth) < 1e-6 ? 0.0 : Math.Sign(sinAzimuth) * 90.0;
            return (x, y);
        }

        double tiltX = Math.Atan2(cosAzimuth, tanAltitude) * RadToDeg;
        double tiltY = Math.Atan2(sinAzimuth, tanAltitude) * RadToDeg;
        return (tiltX, tiltY);
    }

    /// <summary>Rotates radians into the Windows 0..359 degree representation.</summary>
    public static ushort RotationToWindows(float rollRadians)
    {
        double degrees = rollRadians * RadToDeg;
        int normalized = (int)Math.Round(degrees) % 360;
        if (normalized < 0)
        {
            normalized += 360;
        }

        return (ushort)normalized;
    }

    /// <summary>Applies the pressure curve (gamma) and scales to Windows' 0..1024.</summary>
    public static ushort PressureToWindows(float pressure, double gamma)
    {
        double shaped = ApplyPressureCurve(pressure, gamma);
        return (ushort)Math.Round(shaped * 1024.0);
    }

    public static float ApplyPressureCurve(float pressure, double gamma)
    {
        double p = Math.Clamp(pressure, 0f, 1f);
        if (!double.IsFinite(gamma) || gamma <= 0.0 || Math.Abs(gamma - 1.0) < 1e-9)
        {
            return (float)p;
        }

        return (float)Math.Pow(p, gamma);
    }

    private static int ClampTilt(int value) => Math.Clamp(value, -90, 90);
}
