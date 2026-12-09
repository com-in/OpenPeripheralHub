# OpenPeripheralHub

An open-source, vendor-DLL-free Windows 11 **WinUI 3 (.NET 8)** peripheral & gamepad control hub.

## Features

- **100% Pure C# Native Transport (Zero Vendor DLLs)**
  - Win32 HID (`setupapi.dll` + `hid.dll`) async I/O supporting Standard HID (`0xFFF0` / `0x0F`), C3 HID (`0xFF7A`), and GS-PC3 HID (`0xFFFF`) protocols.
  - Windows built-in XInput 1.4 (`xinput1_4.dll`) fallback for universal real-time input telemetry, battery status, and rumble testing.
- **Full Configuration Suite (WinUI 3 + Windows 11 Mica)**
  - Multi-profile management (4 onboard profiles + Shift layer) with JSON export.
  - Key remapping, Turbo repeat, and D-Pad diagonal lock / stick swap.
  - Left & right stick deadzone, anti-deadzone, raw square mode, and interactive Bezier curve editor.
  - Trigger deadzone, Hair Trigger mode, and trigger motor sync.
  - 4-channel motor vibration control & live test.
  - RGB lighting effects, color picker, and built-in display settings.
  - 6-axis gyroscope / motion mapping.
  - Hardware macro recorder & 32-step editor.
  - Live stick/trigger/gyro tester, sensor calibration, pure C# DFU/UDisk flasher (MD5 + CRC32), and real-time packet trace console.

## Build & Run

Requires **.NET 8 SDK** on Windows 10/11 (x64):

```powershell
dotnet build OpenPeripheralHub.csproj -c Debug -p:Platform=x64
```
