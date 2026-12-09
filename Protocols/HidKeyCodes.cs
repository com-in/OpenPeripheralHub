using System;
using System.Collections.Generic;

namespace OpenPeripheralHub.Protocols;

public static class HidKeyCodes
{
    private static readonly Dictionary<string, byte> KeyMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["A"] = 0x01,
        ["B"] = 0x02,
        ["X"] = 0x03,
        ["Y"] = 0x04,
        ["LB"] = 0x05,
        ["RB"] = 0x06,
        ["LT"] = 0x07,
        ["RT"] = 0x08,
        ["LS"] = 0x09,
        ["RS"] = 0x0A,
        ["D-Pad Up"] = 0x0B,
        ["D-Pad Down"] = 0x0C,
        ["D-Pad Left"] = 0x0D,
        ["D-Pad Right"] = 0x0E,
        ["Start"] = 0x0F,
        ["Back"] = 0x10,
        ["Home"] = 0x11,
        ["M1 (L4)"] = 0x24,
        ["M1"] = 0x24,
        ["M2 (R4)"] = 0x25,
        ["M2"] = 0x25,
        ["M3 (FL2)"] = 0x26,
        ["M3"] = 0x26,
        ["M4 (FR2)"] = 0x27,
        ["M4"] = 0x27,
        ["None"] = 0xFF,
        ["Disabled"] = 0xFF
    };

    public static byte Resolve(string? keyName, byte fallback = 0x00)
    {
        if (string.IsNullOrWhiteSpace(keyName)) return fallback;
        string trimmed = keyName.Trim();
        if (KeyMap.TryGetValue(trimmed, out byte code)) return code;
        if (trimmed.Length == 1)
        {
            char c = char.ToUpperInvariant(trimmed[0]);
            if (c is >= 'A' and <= 'Z') return (byte)(0x40 + (c - 'A'));
            if (c is >= '0' and <= '9') return (byte)(0x60 + (c - '0'));
        }
        return fallback;
    }
}
