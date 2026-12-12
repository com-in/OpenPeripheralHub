using System;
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
Console.WriteLine($"{passed} reconnect checks passed");

void Check(string name, ControllerIdentity target, int expected, params ControllerIdentity[] devices)
{
    int actual = target.Find(devices);
    if (actual != expected) throw new Exception($"{name}: expected {expected}, got {actual}");
    passed++;
}
