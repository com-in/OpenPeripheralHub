using System;
using System.Collections.Generic;
using System.Linq;
using OpenPeripheralHub.Models;

namespace OpenPeripheralHub.Services;

public static class GamepadSignalProcessor
{
    public static GamepadLiveState Process(GamepadLiveState raw, GamepadProfile profile)
    {
        var result = raw.Clone();

        (result.LeftStickX, result.LeftStickY) = ProcessStick(raw.LeftStickX, raw.LeftStickY, profile.LeftStick);
        (result.RightStickX, result.RightStickY) = ProcessStick(raw.RightStickX, raw.RightStickY, profile.RightStick);
        result.LeftTrigger = ProcessTrigger(raw.LeftTrigger, profile.LeftTrigger);
        result.RightTrigger = ProcessTrigger(raw.RightTrigger, profile.RightTrigger);

        // Apply D-Pad / Left Stick swap if enabled
        if (profile.SwapDpadToLeftStick)
        {
            double sx = 0, sy = 0;
            if (raw.PressedButtons.Contains("D-Pad Left")) sx -= 1.0;
            if (raw.PressedButtons.Contains("D-Pad Right")) sx += 1.0;
            if (raw.PressedButtons.Contains("D-Pad Up")) sy += 1.0;
            if (raw.PressedButtons.Contains("D-Pad Down")) sy -= 1.0;
            if (sx != 0 || sy != 0)
            {
                result.LeftStickX = sx;
                result.LeftStickY = sy;
            }
        }

        // Apply key remapping
        if (profile.KeyMappings.Count > 0 && raw.PressedButtons.Count > 0)
        {
            var mapped = new HashSet<string>();
            foreach (var btn in raw.PressedButtons)
            {
                var rule = profile.KeyMappings.FirstOrDefault(m =>
                    string.Equals(m.SourceKey, btn, StringComparison.OrdinalIgnoreCase));

                if (rule == null)
                {
                    mapped.Add(btn);
                }
                else if (!string.Equals(rule.TargetType, "Disabled", StringComparison.OrdinalIgnoreCase)
                         && !string.IsNullOrWhiteSpace(rule.TargetKey)
                         && !string.Equals(rule.TargetKey, "None", StringComparison.OrdinalIgnoreCase))
                {
                    mapped.Add(rule.TargetKey);
                }
            }
            result.PressedButtons = mapped;
        }

        return result;
    }

    public static (double X, double Y) ProcessStick(double rawX, double rawY, StickSettings s)
    {
        if (s.InvertX) rawX = -rawX;
        if (s.InvertY) rawY = -rawY;

        double inner = Math.Clamp(s.InnerDeadzone / 100.0, 0.0, 0.45);
        double outer = Math.Clamp(s.OuterDeadzone / 100.0, inner + 0.1, 1.0);
        double anti = Math.Clamp(s.AntiDeadzone / 100.0, 0.0, 0.35);

        double mag = Math.Sqrt(rawX * rawX + rawY * rawY);
        if (mag <= inner || mag < 1e-6)
            return (0.0, 0.0);

        double norm = Math.Clamp((mag - inner) / (outer - inner), 0.0, 1.0);
        double curved = EvalCubicBezierY(norm, s.CurveP1Y / 100.0, s.CurveP2Y / 100.0);
        double finalMag = Math.Clamp(anti + curved * (1.0 - anti), 0.0, 1.0);

        double scale = finalMag / mag;
        double outX = Math.Clamp(rawX * scale, -1.0, 1.0);
        double outY = Math.Clamp(rawY * scale, -1.0, 1.0);
        return (outX, outY);
    }

    public static double ProcessTrigger(double rawValue, TriggerSettings s)
    {
        double min = Math.Clamp(s.MinDeadzone / 100.0, 0.0, 0.5);
        double max = Math.Clamp(s.MaxDeadzone / 100.0, min + 0.05, 1.0);

        if (rawValue <= min) return 0.0;
        if (s.HairTrigger) return 1.0;
        return Math.Clamp((rawValue - min) / (max - min), 0.0, 1.0);
    }

    public static (byte Left, byte Right) ScaleVibration(byte rawLeft, byte rawRight, MotorSettings motors)
    {
        double leftScale = Math.Clamp(motors.LeftGripLevel, 0, 4) / 4.0;
        double rightScale = Math.Clamp(motors.RightGripLevel, 0, 4) / 4.0;
        return (
            (byte)Math.Clamp(Math.Round(rawLeft * leftScale), 0, 255),
            (byte)Math.Clamp(Math.Round(rawRight * rightScale), 0, 255)
        );
    }

    private static double EvalCubicBezierY(double t, double p1y, double p2y)
    {
        double u = 1.0 - t;
        return 3 * u * u * t * p1y + 3 * u * t * t * p2y + t * t * t;
    }
}
