using System.Buffers.Binary;

namespace OpenPeripheralHub.Protocols;

internal sealed class MchoseMouseProtocol(HidDeviceInfo endpoint)
{
    internal static IReadOnlyList<int> PollingRates { get; } = [125, 500, 1000, 2000, 4000, 8000];
    public string DevicePath => endpoint.DevicePath;

    public static MchoseMouseProtocol? Find(IEnumerable<HidDeviceInfo> collections)
    {
        var matches = collections.Where(h => h.VendorId == 14391 && !h.IsBluetooth &&
            h.ProductId is 16424 or 16444 &&
            h.UsagePage is 0xFF01 or 0xFF0B &&
            h.InputReportByteLength == 64 && h.OutputReportByteLength == 64).ToArray();
        if (matches.Length > 1) matches = matches.Where(h => h.UsagePage == 0xFF01).ToArray();
        return matches.Length == 1 ? new MchoseMouseProtocol(matches[0]) : null;
    }

    public async Task<MchoseMouseSettings> ReadAsync()
    {
        using var session = new HidRequestSession(endpoint);
        return await ReadAsync(session);
    }

    public async Task<MchoseMouseSettings> SelectProfileAsync(int profile)
    {
        if (profile is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(profile));
        using var session = new HidRequestSession(endpoint);
        if ((await ReadPerformanceAsync(session))[0] != profile)
            await SendAsync(session, 0x0906, [(byte)profile]);
        var current = await ReadAsync(session);
        if (current.Profile != profile) throw new IOException("鼠标板载方案回读不一致。");
        return current;
    }

    public async Task<MchoseMouseSettings> SetPollingRateAsync(MchoseMouseSettings expected, int rateIndex)
    {
        if (rateIndex < 0 || rateIndex >= PollingRates.Count) throw new ArgumentOutOfRangeException(nameof(rateIndex));
        using var session = new HidRequestSession(endpoint);
        byte[] performance = await ReadPerformanceAsync(session);
        if (performance[0] != expected.Profile || (performance[1] & 15) != expected.Stage)
            throw new IOException("鼠标方案或 DPI 档位已切换，请重新读取。");
        if (DecodePollingIndex(performance[1]) != rateIndex)
            await SendAsync(session, 0x0102, EncodePollingSettings(performance, rateIndex));
        var current = await ReadAsync(session);
        if (current.Profile != expected.Profile || current.PollingIndex != rateIndex)
            throw new IOException("鼠标有线回报率回读不一致。");
        return current;
    }

    internal static byte[] EncodePollingSettings(byte[] performance, int rateIndex)
    {
        byte[] payload = new byte[19];
        performance.AsSpan(0, 9).CopyTo(payload);
        int encodedRate = rateIndex == 0 ? 0 : rateIndex + 1;
        payload[1] = (byte)((payload[1] & 15) | (encodedRate << 4));
        payload[2] = (byte)((payload[2] & 0xF0) | (payload[1] & 15));
        payload[4] &= 1;
        return payload;
    }

    private static int DecodePollingIndex(byte packed)
    {
        int index = packed >> 4;
        return index > 1 ? index - 1 : index;
    }

    public async Task SetDpiAsync(MchoseMouseSettings expected, int xDpi, int? yDpi)
    {
        if (xDpi is < 200 or > 50000 || yDpi is < 200 or > 50000)
            throw new ArgumentOutOfRangeException(nameof(xDpi), "DPI 应在 200–50000 之间。");
        using var session = new HidRequestSession(endpoint);
        var current = await ReadAsync(session);
        if (current.Profile != expected.Profile || current.Stage != expected.Stage || current.DpiY.HasValue != yDpi.HasValue)
            throw new IOException("鼠标配置或档位已切换，请重新读取。");
        if (current.DpiX != xDpi)
            await SendAsync(session, 0x0104, DpiPayload(current, 0, xDpi));
        if (yDpi.HasValue && current.DpiY != yDpi)
            await SendAsync(session, 0x0104, DpiPayload(current, 1, yDpi.Value));
        var verified = await ReadAsync(session);
        if (verified.Profile != current.Profile || verified.Stage != current.Stage ||
            verified.DpiX != xDpi || verified.DpiY != yDpi)
            throw new IOException("鼠标 DPI 回读不一致。");
    }

    private static async Task<MchoseMouseSettings> ReadAsync(HidRequestSession session)
    {
        byte[] performance = await ReadPerformanceAsync(session);
        byte profile = performance[0];
        byte[] horizontal = await SendAsync(session, 0x0003, [profile, 0]);
        if (horizontal.Length < 17 || horizontal[0] != profile || horizontal[1] != 0 ||
            horizontal[2] is < 1 or > 6 || horizontal[3] >= horizontal[2] || horizontal[4] > 1)
            throw new IOException("鼠标 DPI 报文无效。");
        byte stage = horizontal[3];
        int dpiX = BinaryPrimitives.ReadUInt16LittleEndian(horizontal.AsSpan(5 + stage * 2));
        int? dpiY = null;
        if (horizontal[4] == 1)
        {
            byte[] vertical = await SendAsync(session, 0x0003, [profile, 1]);
            if (vertical.Length < 17 || vertical[0] != profile || vertical[1] != 1 ||
                vertical[2] != horizontal[2] || vertical[3] != stage)
                throw new IOException("鼠标 Y 轴 DPI 报文与当前档位不匹配。");
            dpiY = BinaryPrimitives.ReadUInt16LittleEndian(vertical.AsSpan(5 + stage * 2));
        }
        return new MchoseMouseSettings(profile, stage, dpiX, dpiY, DecodePollingIndex(performance[1]));
    }

    private static async Task<byte[]> ReadPerformanceAsync(HidRequestSession session)
    {
        byte[] performance = await SendAsync(session, 0x0002, []);
        if (performance.Length < 9 || performance[0] > 2)
            throw new IOException("鼠标配置报文无效。");
        return performance;
    }

    private static byte[] DpiPayload(MchoseMouseSettings settings, byte direction, int value) =>
        [settings.Profile, settings.Stage, direction, (byte)value, (byte)(value >> 8)];

    internal static byte[] Encode(ushort command, byte[] data)
    {
        if (data.Length > 55) throw new ArgumentOutOfRangeException(nameof(data));
        byte[] packet = new byte[64];
        packet[0] = 77;
        packet[1] = 1;
        packet[2] = 1;
        packet[3] = (byte)data.Length;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4), command);
        data.CopyTo(packet, 8);
        byte checksum = 0;
        foreach (byte value in packet.AsSpan(2, 6 + data.Length)) checksum ^= value;
        packet[8 + data.Length] = checksum;
        return packet;
    }

    private static async Task<byte[]> SendAsync(HidRequestSession session, ushort command, byte[] data)
    {
        byte[] response = await session.ExchangeAsync(Encode(command, data), packet =>
            packet.Length == 64 && packet[0] == 77 && packet[1] == 1 && packet[3] <= 56 &&
            BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(4)) == command);
        return response[8..(8 + response[3])];
    }
}

internal sealed record MchoseMouseSettings(byte Profile, byte Stage, int DpiX, int? DpiY, int PollingIndex);
