using System;
using System.Collections.Generic;

namespace OpenPeripheralHub.Services;

internal readonly record struct ControllerIdentity(string Path, string? Address, ushort Vendor, ushort Product, bool Bluetooth, Guid Container = default)
{
    internal string ProfileKey(string mode)
    {
        if (!string.IsNullOrEmpty(Address)) return $"BT_{Address.ToUpperInvariant()}";
        if (Container != Guid.Empty) return $"HID_{Vendor:X4}_{Product:X4}_{Container:N}";
        if (Path.StartsWith("xinput://", StringComparison.OrdinalIgnoreCase))
            return $"XInput_{Vendor:X4}_{Product:X4}_{Path.Split('/')[^1]}";
        return $"{mode}_{Vendor:X4}_{Product:X4}";
    }

    // A slot is a route, not a serial number. Prefer a unique hardware match.
    internal int Find(IReadOnlyList<ControllerIdentity> candidates)
    {
        int exact = -1, model = -1;
        for (int i = 0; i < candidates.Count; i++)
        {
            var other = candidates[i];
            if (Bluetooth != other.Bluetooth) continue;
            if (!string.IsNullOrEmpty(Address))
            {
                if (string.Equals(Address, other.Address, StringComparison.OrdinalIgnoreCase))
                    return i;
                continue;
            }
            if (Vendor != other.Vendor || Product != other.Product) continue;
            if (Container != Guid.Empty)
            {
                if (Container == other.Container) return i;
                continue;
            }
            if (string.Equals(Path, other.Path, StringComparison.OrdinalIgnoreCase))
                exact = i;
            if (Vendor != 0 && Product != 0)
                model = model == -1 ? i : -2;
        }
        return exact >= 0 ? exact : model >= 0 ? model : -1;
    }
}
