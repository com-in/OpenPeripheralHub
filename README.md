# OpenPeripheralHub

An open-source, vendor-DLL-free Windows **WinUI 3 (.NET 8)** hub for managing peripherals across manufacturers.

## Features

- **100% Pure C# Native Transport (Zero Vendor DLLs)**
  - Unified device inventory with a live-resizing square tile view and a list view.
  - Windows Core Audio volume and mute for active audio input and output endpoints, including supported Windows headset connections.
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

Requires the **.NET 8 SDK** on Windows. The default build targets x64. Pass `-p:Platform=x86` or `-p:Platform=ARM64` for the corresponding Windows runtime.

```powershell
dotnet build OpenPeripheralHub.csproj -c Debug -p:Platform=x64
.\bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64\OpenPeripheralHub.exe
```

To produce a standalone x64 folder that includes both .NET and the Windows App SDK runtime:

```powershell
dotnet publish OpenPeripheralHub.csproj -c Release -p:Platform=x64 --self-contained true
```

Use the entire `bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\publish\` folder when distributing the app.

## XIBERIA USB configuration

Open the device under **键盘与鼠标** to read its onboard settings automatically. Use **重新读取** to refresh them manually.
The app communicates directly with the vendor HID collection.

| Devices | Onboard controls |
| --- | --- |
| X7 / X7S USB and supported receivers | Onboard profiles, per-stage X/Y DPI and RGB, active DPI stage, polling rate, six-button remapping, sensor and power options, battery and charging status |
| GTS68 / GTS68 Pro USB | Onboard profiles, two-layer key remapping, per-key actuation and rapid trigger, per-key RGB, main key lighting effect, speed and brightness, polling rate, keyboard switches |

Reconnect the keyboard if a polling-rate change does not take effect immediately.

## Additional native device adapters

| Device | Available controls |
| --- | --- |
| MCHOSE GX87 with VIA-enabled USB firmware | Read and write per-layer keycodes and the VIA backlight menu: brightness, effect, speed, hue and saturation |
| MCHOSE K7 V2 Ultra / Ultra+ (supported USB IDs) | Select an onboard profile, read and write its wired polling rate and lift-off distance, edit individual DPI stages and select the active stage |
| MCHOSE S9 Pro, G9 Pro, V9 and V9 Pro (10525:14429 variants) | Read battery and charging state, and select a built-in audio mode |
| MCHOSE G9 V2, V9 Pro 2 and R9 (supported USB HID interfaces) | Read battery and charging state, select or restore one of three onboard EQ presets, edit the preset name, ten band gains, frequency, Q, filter type, band enable and total gain, and configure auto-shutdown |
| MCHOSE G9 V2 | Read and change onboard microphone noise reduction and SPI lighting |
| MCHOSE S9 Pro and G9 Pro (10525:14429 variants) | Send static, loop, breathing and music lighting programs, including lights off |
| XIBERIA K06S (supported USB IDs) | Read battery, microphone and prompt-tone status, change onboard EQ presets, and send device volume settings |

Use the Windows capture endpoint in the Audio page to read or change its Windows microphone listening setting. The feature preserves the playback target already configured in Windows.

The Audio page also provides real-time microphone monitoring through OpenPeripheralHub. Refresh the inputs and outputs, select the microphone and headset, and start monitoring. The stream stops when you leave the page.
