using System;
using OpenPeripheralHub.Models;
using OpenPeripheralHub.Protocols;
using OpenPeripheralHub.Services;

var a = new ControllerIdentity("slot0", "AA", 1, 2, true);
var b = a with { Address = "BB" };
var usb = new ControllerIdentity("hid1", null, 1, 2, false);
var moved = usb with { Path = "hid2" };
var slot = new ControllerIdentity("slot1", null, 0, 1, false);
int passed = 0;
Check("offline", a, -1);
Check("slot reused", a, -1, b);
Check("moved to another slot", a, 1, b, a with { Path = "slot1" });
Check("address case", a, 0, a with { Address = "aa" });
Check("missing address", a, -1, a with { Address = null });
Check("different transport", usb, -1, a);
Check("changed path", usb, 0, moved);
Check("ambiguous model", usb, -1, moved, moved with { Path = "hid3" });
Check("exact path", usb, 1, moved, usb with { Path = "HID1" });
Check("different product", usb, -1, usb with { Product = 3 });
Check("anonymous slot", slot, 0, slot);
Check("anonymous slot moved", slot, -1, slot with { Path = "slot2" });
var first = usb with { Container = Guid.NewGuid() };
var second = usb with { Container = Guid.NewGuid() };
Check("same port replaced", first, -1, second);
Check("container follows path", first, 1, second, first with { Path = "hid3" });
for (int i = 0; i < 500; i++)
{
    Check("disconnect", first, -1, second);
    var reconnected = first with { Path = $"hid{i}" };
    if (i % 2 == 0) Check("reconnect", first, 1, second, reconnected);
    else Check("reverse order", first, 0, reconnected, second);
}
var left = first.ProfileKey("Wired");
var right = second.ProfileKey("Wired");
if (left == right || (first with { Path = "xinput://slot/2" }).ProfileKey("XInput") != left ||
    a.ProfileKey("Bluetooth") != (a with { Path = "slot2" }).ProfileKey("Bluetooth"))
    throw new Exception("unstable profile owner");
var folder = Directory.CreateTempSubdirectory("oph-profiles-");
try
{
    var storage = new ProfileStorageService(folder.FullName);
    var profiles = Enumerable.Range(0, 5).Select(i => new GamepadProfile { ProfileIndex = i }).ToList();
    var writes = new List<Task>();
    for (int i = 0; i < 40; i++)
    {
        profiles[0].Name = $"iteration-{i}";
        writes.Add(storage.SaveAllProfilesAsync(profiles, i % 2 == 0 ? left : right));
    }
    await Task.WhenAll(writes);
    if (storage.LoadAllProfiles(left)?[0].Name != "iteration-38" ||
        storage.LoadAllProfiles(right)?[0].Name != "iteration-39" ||
        storage.LoadAllProfiles() != null) throw new Exception("cross-device profile leak");
}
finally { folder.Delete(true); }
Console.WriteLine($"{passed} identity checks and 40 interleaved profile writes passed");
if (OperatingSystem.IsWindows() && args.Contains("--inventory"))
{
    var inventory = Win32HidTransport.EnumerateDevices();
    Console.WriteLine($"HID interfaces: {inventory.Count}, with container: {inventory.Count(h => h.ContainerId != Guid.Empty)}");
}

void Check(string name, ControllerIdentity target, int expected, params ControllerIdentity[] devices)
{
    int actual = target.Find(devices);
    if (actual != expected) throw new Exception($"{name}: expected {expected}, got {actual}");
    passed++;
}
