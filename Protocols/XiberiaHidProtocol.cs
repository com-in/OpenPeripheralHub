using System.Buffers.Binary;
using OpenPeripheralHub.Models;

namespace OpenPeripheralHub.Protocols;

internal sealed class XiberiaHidProtocol
{
    private const ushort VendorId = 0x36F9;
    private const byte MouseStatus = 0x12;
    private const byte ReadDpi = 0x19;
    private const byte WriteDpi = 0x1A;
    private const byte ReadMouseRate = 0x25;
    private const byte WriteMouseRate = 0x26;
    private const byte ReadKeyboardRate = 0x32;
    private const byte WriteKeyboardRate = 0x33;
    private const byte ReadLighting = 0x08;
    private const byte WriteLighting = 0x07;
    private const byte SaveLighting = 0x09;
    private const byte ReadMousePerformance = 0x17;
    private const byte WriteMousePerformance = 0x18;
    private const byte ReadKeyboardSwitches = 0x54;
    private const byte WriteKeyboardSwitches = 0x55;
    private const byte ReadMouseBindings = 0x15;
    private const byte WriteMouseBindings = 0x16;
    private const byte ReadKeyboardBinding = 0x04;
    private const byte WriteKeyboardBinding = 0x05;
    private const byte ReadKeyboardTravel = 0x1A;
    private const byte WriteKeyboardTravel = 0x19;
    private const byte ReadMouseProfile = 0x23;
    private const byte WriteMouseProfile = 0x24;
    private const byte ReadKeyboardProfile = 0x39;
    private const byte WriteKeyboardProfile = 0x40;
    private const byte ReadKeyLighting = 0x38;
    private const byte WriteKeyLighting = 0x37;
    private const byte SaveCustomLighting = 0x41;
    private static readonly int[] MouseRates = [125, 250, 500, 1000, 2000, 4000, 8000];
    private static readonly int[] KeyboardRates = [1000, 2000, 4000, 8000];

    private readonly HidDeviceInfo _device;
    public string DevicePath => _device.DevicePath;
    public bool IsMouse => _device.UsagePage == 0xFF0A;
    public bool IsReceiver => _device.ProductId is 0xAA20 or 0xAA22;
    public IReadOnlyList<XiberiaKey> Keys => IsMouse ? MouseKeys : KeyboardKeys;
    public IReadOnlyList<int> ReportRates => IsMouse ? MouseRates : KeyboardRates;
    public IReadOnlyList<XiberiaOption> Options => IsMouse ? MouseOptions : KeyboardOptions;
    private static readonly XiberiaOption[] MouseOptions =
    [
        new("静默高度（0.1 mm，255 为默认）", 0, 7, 255, [7, 9, 10, 12, 14, 16, 20, 255]),
        new("消抖（ms）", 1, 0, 30),
        new("Motion Sync", 2, 0, 1),
        new("灯光休眠（10 秒）", 3, 0, 255),
        new("直线修正", 4, 0, 1),
        new("波纹抑制", 5, 0, 1),
        new("移动时熄灯（1 开，2 关）", 6, 1, 2),
        new("自定义传感器休眠", 7, 0, 1),
        new("传感器休眠（10 秒）", 8, 0, 255),
        new("省电模式", 9, 0, 3),
        new("落地检测", 11, 0, 1),
        new("角度偏移（°）", 12, -30, 30),
        new("玻璃追踪", 13, 0, 1),
        new("虚拟传感器偏移", 14, 0, 1),
        new("传感器偏移（%）", 15, -100, 100)
    ];
    private static readonly XiberiaOption[] KeyboardOptions =
    [
        new("Mac 布局", 0, 0, 1),
        new("WASD 与方向键互换", 1, 0, 1),
        new("锁定 Windows 键", 2, 0, 1),
        new("全键无冲", 3, 0, 1),
        new("磁轴消抖", 4, 0, 1)
    ];

    private static readonly XiberiaKey[] MouseKeys =
        new[] { "左键", "右键", "中键", "后退键", "前进键", "DPI 键" }
            .Select((name, index) => new XiberiaKey(name, 0, index)).ToArray();

    private static readonly XiberiaKey[] KeyboardKeys = CreateKeyboardKeys();

    private static XiberiaKey[] CreateKeyboardKeys()
    {
        string[][] names =
        [
            ["Esc", "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "=", "Backspace", "Delete"],
            ["Tab", "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P", "[", "]", "\\", "Insert"],
            ["Caps Lock", "A", "S", "D", "F", "G", "H", "J", "K", "L", ";", "'", "Enter", "Page Up"],
            ["左 Shift", "Z", "X", "C", "V", "B", "N", "M", ",", ".", "/", "右 Shift", "↑", "Page Down"],
            ["左 Ctrl", "Win", "左 Alt", "Space", "右 Alt", "Fn", "右 Ctrl", "←", "↓", "→"]
        ];
        int[][] columns =
        [
            Enumerable.Range(0, 15).ToArray(), Enumerable.Range(0, 15).ToArray(),
            [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 14],
            [0, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14],
            [0, 1, 2, 6, 9, 10, 11, 12, 13, 14]
        ];
        return names.SelectMany((row, index) => row.Select((name, key) =>
            new XiberiaKey(name, index, columns[index][key]))).Where(key => key.Name != "Fn").ToArray();
    }
    public int MaxDpi => _device.ProductId switch
    {
        0xAA10 or 0xAA23 => 30000,
        0xAA20 => 40000,
        _ => 42000
    };

    private XiberiaHidProtocol(HidDeviceInfo device) => _device = device;

    public static XiberiaHidProtocol? Find(PeripheralItem item, IEnumerable<HidDeviceInfo> collections)
    {
        if (item.VendorId != VendorId || item.IsBluetooth) return null;
        var endpoints = collections.Where(endpoint => endpoint.VendorId == VendorId && !endpoint.IsBluetooth &&
            endpoint.ProductId == item.ProductId && Matches(item.Category, endpoint)).Take(2).ToArray();
        return endpoints.Length == 1 ? new XiberiaHidProtocol(endpoints[0]) : null;
    }

    private static bool Matches(PeripheralCategory category, HidDeviceInfo endpoint) => category switch
    {
        PeripheralCategory.Mouse => endpoint.ProductId is 0xAA10 or 0xAA20 or 0xAA21 or 0xAA22 or 0xAA23 or 0xAA25 &&
            endpoint.UsagePage == 0xFF0A && endpoint.Usage == 1 &&
            endpoint.InputReportByteLength == 65 && endpoint.OutputReportByteLength == 65,
        PeripheralCategory.Keyboard => endpoint.ProductId is 0xAB17 or 0xAB18 &&
            endpoint.UsagePage >= 0xFF00 && endpoint.Usage == 0x61 &&
            endpoint.InputReportByteLength == 33 && endpoint.OutputReportByteLength == 33,
        _ => false
    };

    public async Task<XiberiaSettings> ReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var hid = Open();
        if (!IsMouse)
        {
            var rate = await ExchangeAsync(hid, ReadKeyboardRate, [], cancellationToken);
            int brightness = await ReadLightingFieldAsync(hid, 1, 100, cancellationToken);
            int effect = await ReadLightingFieldAsync(hid, 2, 45, cancellationToken);
            int speed = await ReadLightingFieldAsync(hid, 3, 100, cancellationToken);
            var switches = await ReadOptionsAsync(hid, cancellationToken);
            return new XiberiaSettings(DecodeKeyboardRate(rate), Brightness: brightness, Options: switches,
                LightingEffect: effect, LightingSpeed: speed, Profile: await ReadProfileAsync(hid, cancellationToken));
        }

        var rawStatus = await ExchangeAsync(hid, MouseStatus, [], cancellationToken);
        var status = DecodeMouseStatus(rawStatus);
        if (!status.Connected)
            throw new IOException("接收器已连接，鼠标未响应。请唤醒鼠标后再读取。");
        var table = await ExchangeAsync(hid, ReadDpi, [], cancellationToken);
        var ratePayload = await ExchangeAsync(hid, ReadMouseRate, [], cancellationToken);
        var stages = DecodeDpiTable(table);
        return new XiberiaSettings(DecodeMouseRate(ratePayload),
            BatteryPercent: status.Battery, IsCharging: status.Charging,
            Profile: DecodeMouseProfile(rawStatus), MouseStage: table[1],
            Options: await ReadOptionsAsync(hid, cancellationToken), DpiStages: stages);
    }

    public async Task ApplyAsync(XiberiaSettings settings, CancellationToken cancellationToken = default)
    {
        if (!ReportRates.Contains(settings.ReportRate))
            throw new ArgumentOutOfRangeException(nameof(settings), "回报率超出该设备支持范围。");
        if (IsMouse && (settings.DpiStages == null || settings.DpiStages.Length is < 1 or > 8 ||
            settings.ActiveDpiStage < 0 || settings.ActiveDpiStage >= settings.DpiStages.Length ||
            settings.DpiStages.Any(stage => stage.X < 1 || stage.Y < 1 || stage.X > MaxDpi || stage.Y > MaxDpi)))
            throw new ArgumentOutOfRangeException(nameof(settings), "DPI 超出该设备支持范围。");
        if (!IsMouse && (settings.Brightness is < 0 or > 100 || settings.LightingEffect is < 0 or > 45 ||
            settings.LightingSpeed is < 0 or > 100))
            throw new ArgumentOutOfRangeException(nameof(settings), "灯效编号、速度或亮度无效。");

        using var hid = Open();
        if (IsMouse)
        {
            var rawStatus = await ExchangeAsync(hid, MouseStatus, [], cancellationToken);
            if (!DecodeMouseStatus(rawStatus).Connected)
                throw new IOException("鼠标未连接到接收器。");
            var table = await ExchangeAsync(hid, ReadDpi, [], cancellationToken);
            DecodeDpiStage(table);
            if (settings.Profile != DecodeMouseProfile(rawStatus) || settings.MouseStage != table[1])
                throw new IOException("鼠标已切换配置或 DPI 档位，请重新读取设备。");
            int rate = DecodeMouseRate(await ExchangeAsync(hid, ReadMouseRate, [], cancellationToken));
            byte[] desiredTable = EncodeDpiTable(settings.DpiStages!, settings.ActiveDpiStage);
            if (!table.AsSpan(0, 2 + table[0] * 7).SequenceEqual(desiredTable))
            {
                await ExchangeAsync(hid, WriteDpi, desiredTable, cancellationToken);
                var verified = await ExchangeAsync(hid, ReadDpi, [], cancellationToken);
                DecodeDpiStage(verified);
                if (!verified.AsSpan(0, 2 + verified[0] * 7).SequenceEqual(desiredTable))
                    throw new IOException("鼠标 DPI 档位回读不一致。");
            }
            if (rate != settings.ReportRate)
            {
                await ExchangeAsync(hid, WriteMouseRate, [(byte)Array.IndexOf(MouseRates, settings.ReportRate), 0], cancellationToken);
                if (DecodeMouseRate(await ExchangeAsync(hid, ReadMouseRate, [], cancellationToken)) != settings.ReportRate)
                    throw new IOException("鼠标回报率回读不一致。");
            }
            await ApplyOptionsAsync(hid, settings.Options, cancellationToken);
            return;
        }

        if (await ReadProfileAsync(hid, cancellationToken) != settings.Profile)
            throw new IOException("键盘已切换配置，请重新读取设备。");
        int keyboardRate = DecodeKeyboardRate(await ExchangeAsync(hid, ReadKeyboardRate, [], cancellationToken));
        bool lightingChanged = await UpdateLightingFieldAsync(hid, 1, settings.Brightness, 100, cancellationToken);
        lightingChanged |= await UpdateLightingFieldAsync(hid, 2, settings.LightingEffect, 45, cancellationToken);
        lightingChanged |= await UpdateLightingFieldAsync(hid, 3, settings.LightingSpeed, 100, cancellationToken);
        if (lightingChanged)
        {
            var saved = await ExchangeAsync(hid, SaveLighting, [], cancellationToken);
            if (saved.Length == 0 || saved[0] != 0 ||
                await ReadLightingFieldAsync(hid, 1, 100, cancellationToken) != settings.Brightness ||
                await ReadLightingFieldAsync(hid, 2, 45, cancellationToken) != settings.LightingEffect ||
                await ReadLightingFieldAsync(hid, 3, 100, cancellationToken) != settings.LightingSpeed)
                throw new IOException("键盘灯效回读不一致。");
        }
        if (keyboardRate != settings.ReportRate)
        {
            await ExchangeAsync(hid, WriteKeyboardRate, [(byte)(settings.ReportRate / 1000)], cancellationToken);
            if (DecodeKeyboardRate(await ExchangeAsync(hid, ReadKeyboardRate, [], cancellationToken)) != settings.ReportRate)
                throw new IOException("键盘回报率回读不一致。");
        }
        await ApplyOptionsAsync(hid, settings.Options, cancellationToken);
    }

    private async Task<byte[]> ReadOptionsAsync(Win32HidTransport hid, CancellationToken token)
    {
        byte[] data = await ExchangeAsync(hid, IsMouse ? ReadMousePerformance : ReadKeyboardSwitches, [], token);
        if (data.Length < (IsMouse ? 13 : 5))
            throw new IOException("设备设置报文不完整。");
        return IsMouse ? data : data[..5];
    }

    public async Task SwitchProfileAsync(int profile)
    {
        if (profile is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(profile));
        using var hid = Open();
        if (IsMouse && !DecodeMouseStatus(await ExchangeAsync(hid, MouseStatus, [], default)).Connected)
            throw new IOException("鼠标未连接到接收器。");
        if (await ReadProfileAsync(hid, default) == profile) return;
        await ExchangeAsync(hid, IsMouse ? WriteMouseProfile : WriteKeyboardProfile,
            IsMouse ? [(byte)profile, 0] : [(byte)profile], default);
        if (await ReadProfileAsync(hid, default) != profile)
            throw new IOException("配置槽位回读不一致。");
    }

    private async Task<int> ReadProfileAsync(Win32HidTransport hid, CancellationToken token)
    {
        var data = await ExchangeAsync(hid, IsMouse ? ReadMouseProfile : ReadKeyboardProfile, [], token);
        return data.Length > 0 && data[0] <= 2 ? data[0] : throw new IOException("设备配置槽位报文无效。");
    }

    private async Task ApplyOptionsAsync(Win32HidTransport hid, byte[]? settings, CancellationToken token)
    {
        if (settings == null) return;
        byte[] existing = await ReadOptionsAsync(hid, token);
        byte[] updated = UpdateOptions(existing, settings);
        if (updated.AsSpan().SequenceEqual(existing)) return;
        await ExchangeAsync(hid, IsMouse ? WriteMousePerformance : WriteKeyboardSwitches, updated, token);
        byte[] verified = await ReadOptionsAsync(hid, token);
        if (!verified.AsSpan().SequenceEqual(updated))
            throw new IOException("设备的高级设置回读不一致。");
    }

    internal byte[] UpdateOptions(byte[] existing, byte[] settings)
    {
        byte[] updated = (byte[])existing.Clone();
        foreach (var option in Options)
        {
            if (option.Offset >= existing.Length || option.Offset >= settings.Length) continue;
            byte next = settings[option.Offset];
            if (existing[option.Offset] == next) continue;
            int value = option.Decode(next);
            if (!option.Allows(value))
                throw new ArgumentOutOfRangeException(nameof(settings), option.Label);
            updated[option.Offset] = next;
        }
        return updated;
    }

    public async Task<int> ReadBindingAsync(XiberiaKey key, int layer)
    {
        ValidateBinding(key, layer);
        using var hid = Open();
        return await ReadBindingAsync(hid, key, layer);
    }

    public async Task WriteBindingAsync(XiberiaKey key, int layer, int code)
    {
        ValidateBinding(key, layer);
        if (code < 0 || code > (IsMouse ? 0xFFFFFF : 0xFFFF))
            throw new ArgumentOutOfRangeException(nameof(code));
        using var hid = Open();
        if (IsMouse)
        {
            byte[] bindings = await ReadMouseBindingsAsync(hid);
            int offset = key.Column * 3;
            bindings[offset] = (byte)(code >> 16);
            bindings[offset + 1] = (byte)(code >> 8);
            bindings[offset + 2] = (byte)code;
            await ExchangeAsync(hid, WriteMouseBindings, bindings, default);
        }
        else
        {
            await ExchangeAsync(hid, WriteKeyboardBinding,
                [(byte)layer, (byte)key.Row, (byte)key.Column, (byte)(code >> 8), (byte)code], default);
        }
        if (await ReadBindingAsync(hid, key, layer) != code)
            throw new IOException("按键映射回读不一致。");
    }

    private void ValidateBinding(XiberiaKey key, int layer)
    {
        if (!Keys.Contains(key) || layer < 0 || layer > (IsMouse ? 0 : 1))
            throw new ArgumentOutOfRangeException(nameof(key), "按键或层无效。");
    }

    public async Task<XiberiaKeyTravel> ReadKeyTravelAsync(XiberiaKey key)
    {
        ValidateTravelKey(key);
        using var hid = Open();
        return await ReadKeyTravelAsync(hid, key);
    }

    public async Task<XiberiaKeyColor> ReadKeyColorAsync(XiberiaKey key)
    {
        ValidateTravelKey(key);
        using var hid = Open();
        return await ReadKeyColorAsync(hid, key);
    }

    public async Task WriteKeyColorAsync(XiberiaKey key, XiberiaKeyColor color)
    {
        ValidateTravelKey(key);
        using var hid = Open();
        var payload = new byte[] { (byte)key.Row, (byte)key.Column, color.Hue, color.Saturation, color.Value };
        var reply = DecodeKeyColor(key, await ExchangeAsync(hid, WriteKeyLighting, payload, default));
        if (!reply.Matches(color) || !(await ReadKeyColorAsync(hid, key)).Matches(color))
            throw new IOException("单键灯光回读不一致。");
        var saved = await ExchangeAsync(hid, SaveCustomLighting, [1], default);
        if (saved.Length == 0 || saved[0] != 1)
            throw new IOException("设备未确认保存自定义灯光。");
    }

    private async Task<XiberiaKeyColor> ReadKeyColorAsync(Win32HidTransport hid, XiberiaKey key) =>
        DecodeKeyColor(key, await ExchangeAsync(hid, ReadKeyLighting, [(byte)key.Row, (byte)key.Column], default));

    internal static XiberiaKeyColor DecodeKeyColor(XiberiaKey key, byte[] data)
    {
        if (data.Length < 5 || data[0] != key.Row || data[1] != key.Column)
            throw new IOException("单键灯光报文与请求不匹配。");
        return new XiberiaKeyColor(data[2], data[3], data[4]);
    }

    public async Task WriteKeyTravelAsync(XiberiaKey key, XiberiaKeyTravel desired)
    {
        ValidateTravelKey(key);
        using var hid = Open();
        var current = await ReadKeyTravelAsync(hid, key);
        desired = desired with { SwitchId = current.SwitchId };
        if (current == desired) return;
        await ExchangeAsync(hid, WriteKeyboardTravel, EncodeKeyTravel(key, desired), default);
        if (await ReadKeyTravelAsync(hid, key) != desired)
            throw new IOException("磁轴行程回读不一致。");
    }

    private void ValidateTravelKey(XiberiaKey key)
    {
        if (IsMouse || !Keys.Contains(key))
            throw new ArgumentOutOfRangeException(nameof(key), "请选择受支持的磁轴按键。");
    }

    private async Task<XiberiaKeyTravel> ReadKeyTravelAsync(Win32HidTransport hid, XiberiaKey key) =>
        DecodeKeyTravel(key, await ExchangeAsync(hid, ReadKeyboardTravel, [(byte)key.Row, (byte)key.Column], default));

    internal static XiberiaKeyTravel DecodeKeyTravel(XiberiaKey key, byte[] data)
    {
        if (data.Length < 14 || data[0] != key.Row || data[1] != key.Column || data[2] > 1)
            throw new IOException("磁轴行程报文与请求不匹配。");
        int[] travel = Enumerable.Range(0, 5)
            .Select(i => (int)BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(3 + 2 * i))).ToArray();
        if (travel.Any(value => value > 4000))
            throw new IOException("磁轴行程数值超出范围。");
        return new XiberiaKeyTravel(data[2] == 1, travel[0], travel[1], travel[2], travel[3], travel[4], data[13]);
    }

    internal static byte[] EncodeKeyTravel(XiberiaKey key, XiberiaKeyTravel travel)
    {
        if (travel.TopDeadZone is < 0 or > 500 || travel.BottomDeadZone is < 0 or > 500 ||
            travel.Actuation is < 0 or > 4000 || travel.Press is < 0 or > 4000 || travel.Release is < 0 or > 4000)
            throw new ArgumentOutOfRangeException(nameof(travel), "磁轴行程超出范围。");
        int[] values = [travel.TopDeadZone, travel.Actuation, travel.Press, travel.Release, travel.BottomDeadZone];
        byte[] payload = new byte[14];
        payload[0] = (byte)key.Row;
        payload[1] = (byte)key.Column;
        payload[2] = travel.RapidTrigger ? (byte)1 : (byte)0;
        for (int i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(3 + 2 * i), (ushort)values[i]);
        payload[13] = travel.SwitchId;
        return payload;
    }

    private async Task<byte[]> ReadMouseBindingsAsync(Win32HidTransport hid)
    {
        if (!DecodeMouseStatus(await ExchangeAsync(hid, MouseStatus, [], default)).Connected)
            throw new IOException("鼠标未连接到接收器。");
        byte[] bindings = await ExchangeAsync(hid, ReadMouseBindings, [], default);
        if (bindings.Length < 18) throw new IOException("鼠标按键映射报文不完整。");
        return bindings[..18];
    }

    private async Task<int> ReadBindingAsync(Win32HidTransport hid, XiberiaKey key, int layer)
    {
        if (IsMouse)
        {
            byte[] bindings = await ReadMouseBindingsAsync(hid);
            int start = key.Column * 3;
            return bindings[start] << 16 | bindings[start + 1] << 8 | bindings[start + 2];
        }

        byte[] data = await ExchangeAsync(hid, ReadKeyboardBinding,
            [(byte)layer, (byte)key.Row, (byte)key.Column], default);
        if (data.Length < 5 || data[0] != layer || data[1] != key.Row || data[2] != key.Column)
            throw new IOException("键盘按键映射报文与请求不匹配。");
        return BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(3));
    }

    private Win32HidTransport Open()
    {
        var transport = new Win32HidTransport(_device);
        if (transport.Open()) return transport;
        transport.Dispose();
        throw new IOException(transport.LastError ?? "无法打开设备的配置接口。");
    }

    private async Task<byte[]> ExchangeAsync(Win32HidTransport hid, byte command, byte[] payload, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var reply = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Receive(byte[] report)
        {
            try
            {
                if (DecodeResponse(command, report) is { } data) reply.TrySetResult(data);
            }
            catch (IOException ex)
            {
                reply.TrySetException(ex);
            }
        }

        hid.ReportReceived += Receive;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(1500));
        try
        {
            if (!await hid.WriteReportAsync(EncodeRequest(command, payload), timeout.Token))
                throw new IOException(hid.LastError ?? "写入 HID 请求失败。");
            return await reply.Task.WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException($"设备未响应命令 0x{command:X2}。");
        }
        finally
        {
            hid.ReportReceived -= Receive;
        }
    }

    internal byte[] EncodeRequest(byte command, byte[] payload)
    {
        var report = new byte[_device.OutputReportByteLength];
        if (IsMouse)
        {
            report[1] = 0xAA;
            report[2] = command;
            report[3] = (byte)payload.Length;
            payload.CopyTo(report, 5);
        }
        else
        {
            report[1] = command;
            payload.CopyTo(report, 2);
        }
        return report;
    }

    internal byte[]? DecodeResponse(byte command, byte[] report)
    {
        if (report.Length != _device.InputReportByteLength || report[0] != 0) return null;
        if (!IsMouse) return report[1] == command ? report[2..] : null;
        if (report[1] != 0x55 || report[2] != command || report[3] > report.Length - 5) return null;
        if (report[4] != 0)
            throw new IOException($"鼠标拒绝命令 0x{command:X2}（状态 0x{report[4]:X2}）。");
        return report[5..(5 + report[3])];
    }

    internal (bool Connected, int? Battery, bool Charging) DecodeMouseStatus(byte[] data)
    {
        if (data.Length < 5) throw new IOException("鼠标状态报文长度无效。");
        bool connected = !IsReceiver || data[4] == 1;
        return (connected, connected && data[1] <= 100 ? data[1] : null, connected && data[0] == 1);
    }

    internal static int DecodeDpiStage(byte[] data)
    {
        if (data.Length < 2 || data[0] is < 1 or > 8 || data[1] >= data[0] || data.Length < 2 + data[0] * 7)
            throw new IOException("鼠标 DPI 档位报文无效。");
        return 2 + data[1] * 7;
    }

    internal static XiberiaDpiStage[] DecodeDpiTable(byte[] data)
    {
        DecodeDpiStage(data);
        return Enumerable.Range(0, data[0]).Select(index =>
        {
            int offset = 2 + index * 7;
            return new XiberiaDpiStage(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset)),
                BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + 2)),
                data[offset + 4], data[offset + 5], data[offset + 6]);
        }).ToArray();
    }

    internal static byte[] EncodeDpiTable(XiberiaDpiStage[] stages, int active)
    {
        byte[] data = new byte[2 + stages.Length * 7];
        data[0] = (byte)stages.Length;
        data[1] = (byte)active;
        for (int index = 0; index < stages.Length; index++)
        {
            int offset = 2 + index * 7;
            var stage = stages[index];
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), (ushort)stage.X);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset + 2), (ushort)stage.Y);
            data[offset + 4] = stage.Red;
            data[offset + 5] = stage.Green;
            data[offset + 6] = stage.Blue;
        }
        return data;
    }

    private static int DecodeMouseProfile(byte[] data) => data.Length >= 8
        ? data[7] & 0x0F : throw new IOException("鼠标配置编号未上报。");

    private static int DecodeMouseRate(byte[] data) => data.Length > 0 && data[0] < MouseRates.Length
        ? MouseRates[data[0]] : throw new IOException("鼠标回报率报文无效。");

    private static int DecodeKeyboardRate(byte[] data) => data.Length > 0 && KeyboardRates.Contains(data[0] * 1000)
        ? data[0] * 1000 : throw new IOException("键盘回报率报文无效。");

    private async Task<int> ReadLightingFieldAsync(Win32HidTransport hid, byte field, int max, CancellationToken token)
    {
        byte[] data = await ExchangeAsync(hid, ReadLighting, [3, field], token);
        return data.Length >= 3 && data[0] == 3 && data[1] == field && data[2] <= max
            ? data[2] : throw new IOException("键盘灯效报文与请求不匹配。");
    }

    private async Task<bool> UpdateLightingFieldAsync(Win32HidTransport hid, byte field, int value, int max, CancellationToken token)
    {
        if (await ReadLightingFieldAsync(hid, field, max, token) == value) return false;
        await ExchangeAsync(hid, WriteLighting, [3, field, (byte)value], token);
        return true;
    }
}

internal sealed record XiberiaSettings(int ReportRate, int Brightness = 0,
    int? BatteryPercent = null, bool IsCharging = false, int Profile = -1, int MouseStage = -1,
    byte[]? Options = null, XiberiaDpiStage[]? DpiStages = null, int LightingEffect = 0, int LightingSpeed = 0)
{
    public int ActiveDpiStage { get; init; } = MouseStage;
}

internal sealed record XiberiaDpiStage(int X, int Y, byte Red, byte Green, byte Blue);

internal sealed record XiberiaOption(string Label, int Offset, int Minimum, int Maximum, int[]? Choices = null)
{
    public int Decode(byte value) => Minimum < 0 ? (sbyte)value : value;
    public bool Allows(int value) => value >= Minimum && value <= Maximum && (Choices?.Contains(value) ?? true);
}

internal sealed record XiberiaKey(string Name, int Row, int Column);
internal sealed record XiberiaKeyTravel(bool RapidTrigger, int TopDeadZone, int Actuation, int Press, int Release,
    int BottomDeadZone, byte SwitchId);
internal sealed record XiberiaKeyColor(byte Hue, byte Saturation, byte Value)
{
    public bool Matches(XiberiaKeyColor other) => Math.Abs(Hue - other.Hue) <= 1 &&
        Math.Abs(Saturation - other.Saturation) <= 1 && Math.Abs(Value - other.Value) <= 1;
}
