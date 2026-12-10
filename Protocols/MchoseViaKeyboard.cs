using System.Buffers.Binary;

namespace OpenPeripheralHub.Protocols;

internal sealed class MchoseViaKeyboard(HidDeviceInfo endpoint)
{
    public string DevicePath => endpoint.DevicePath;

    public static MchoseViaKeyboard? Find(IEnumerable<HidDeviceInfo> collections)
    {
        var matches = collections.Where(h => h is
        {
            VendorId: 0xFFFE, ProductId: 0x006F, IsBluetooth: false, UsagePage: 0xFF60, Usage: 0x61,
            InputReportByteLength: 33, OutputReportByteLength: 33
        }).Take(2).ToArray();
        return matches.Length == 1 ? new MchoseViaKeyboard(matches[0]) : null;
    }

    private static readonly int[][] Columns =
    [
        Enumerable.Range(0, 17).ToArray(), Enumerable.Range(0, 17).ToArray(), Enumerable.Range(0, 17).ToArray(),
        [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 13],
        [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 13, 15],
        [0, 1, 2, 5, 9, 10, 11, 13, 14, 15, 16]
    ];

    public static IReadOnlyList<ViaKey> Keys { get; } = CreateKeys();

    private static ViaKey[] CreateKeys()
    {
        string[][] rows =
        [
            ["Esc", "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12", "Print Screen", "Scroll Lock", "Pause", "附加键"],
            ["`", "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "=", "Backspace", "Insert", "Home", "Page Up"],
            ["Tab", "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P", "[", "]", "\\", "Delete", "End", "Page Down"],
            ["Caps", "A", "S", "D", "F", "G", "H", "J", "K", "L", ";", "'", "Enter"],
            ["左 Shift", "Z", "X", "C", "V", "B", "N", "M", ",", ".", "/", "右 Shift", "↑"],
            ["左 Ctrl", "左 Win", "左 Alt", "Space", "右 Alt", "右 Win", "菜单", "右 Ctrl", "←", "↓", "→"]
        ];
        return rows.SelectMany((keys, row) => keys.Select((name, i) => new ViaKey(name, (byte)row, (byte)Columns[row][i]))).ToArray();
    }

    public async Task<(int Layers, ViaLighting Lighting)> ReadSettingsAsync()
    {
        using var session = new HidRequestSession(endpoint);
        int layers = await ReadLayersAsync(session);
        return (layers, await ReadLightingAsync(session));
    }

    public async Task SetLightingAsync(ViaLighting lighting)
    {
        if (lighting.Brightness > 200 || lighting.Effect > 18)
            throw new ArgumentOutOfRangeException(nameof(lighting));
        using var session = new HidRequestSession(endpoint);
        await ReadLayersAsync(session);
        var current = await ReadLightingAsync(session);
        if (current == lighting) return;
        if (lighting.Effect != current.Effect) await SendAsync(session, 0x07, [3, 2, lighting.Effect]);
        if (lighting.Brightness != current.Brightness) await SendAsync(session, 0x07, [3, 1, lighting.Brightness]);
        if (lighting.Speed != current.Speed) await SendAsync(session, 0x07, [3, 3, lighting.Speed]);
        if (lighting.Hue != current.Hue || lighting.Saturation != current.Saturation)
            await SendAsync(session, 0x07, [3, 4, lighting.Hue, lighting.Saturation]);
        if (await ReadLightingAsync(session) != lighting) throw new IOException("键盘灯效回读不一致。");
        await SendAsync(session, 0x09, [3]);
    }

    private static async Task<ViaLighting> ReadLightingAsync(HidRequestSession session)
    {
        byte brightness = (await SendAsync(session, 0x08, [3, 1]))[4];
        byte effect = (await SendAsync(session, 0x08, [3, 2]))[4];
        byte speed = (await SendAsync(session, 0x08, [3, 3]))[4];
        byte[] color = await SendAsync(session, 0x08, [3, 4]);
        if (brightness > 200 || effect > 18) throw new IOException("键盘返回了未知的灯效设置。");
        return new ViaLighting(brightness, effect, speed, color[4], color[5]);
    }

    public async Task<ushort> ReadKeyAsync(ViaKey key, int layer)
    {
        using var session = new HidRequestSession(endpoint);
        await ValidateKeyAsync(session, key, layer);
        return await ReadKeyAsync(session, key, layer);
    }

    public async Task SetKeyAsync(ViaKey key, int layer, ushort code)
    {
        using var session = new HidRequestSession(endpoint);
        await ValidateKeyAsync(session, key, layer);
        await SendAsync(session, 0x05, [(byte)layer, key.Row, key.Column, (byte)(code >> 8), (byte)code]);
        if (await ReadKeyAsync(session, key, layer) != code) throw new IOException("按键映射回读不一致。");
    }

    private static async Task ValidateKeyAsync(HidRequestSession session, ViaKey key, int layer)
    {
        if (!Keys.Contains(key) || layer < 0 || layer >= await ReadLayersAsync(session))
            throw new ArgumentOutOfRangeException(nameof(layer), "键盘层或物理按键无效。");
    }

    private static async Task<int> ReadLayersAsync(HidRequestSession session)
    {
        byte[] version = await SendAsync(session, 0x01, []);
        if (BinaryPrimitives.ReadUInt16BigEndian(version.AsSpan(2)) < 10)
            throw new IOException("此键盘的 VIA 固件版本不受支持。");
        int count = (await SendAsync(session, 0x11, []))[2];
        if (count is < 1 or > 32) throw new IOException("VIA 键盘层数量无效。");
        return count;
    }

    private static async Task<ushort> ReadKeyAsync(HidRequestSession session, ViaKey key, int layer)
    {
        byte[] response = await SendAsync(session, 0x04, [(byte)layer, key.Row, key.Column]);
        return BinaryPrimitives.ReadUInt16BigEndian(response.AsSpan(5));
    }

    private static Task<byte[]> SendAsync(HidRequestSession session, byte command, byte[] arguments)
    {
        byte[] request = new byte[33];
        request[1] = command;
        arguments.CopyTo(request, 2);
        int echoed = command == 0x04 || command == 0x05 ? 3 : command is 0x07 or 0x08 ? 2 : arguments.Length;
        return session.ExchangeAsync(request, response => response.Length == 33 && response[0] == 0 &&
            response[1] == command && response.AsSpan(2, echoed).SequenceEqual(arguments.AsSpan(0, echoed)));
    }
}

internal sealed record ViaKey(string Name, byte Row, byte Column);
internal sealed record ViaLighting(byte Brightness, byte Effect, byte Speed, byte Hue, byte Saturation);
