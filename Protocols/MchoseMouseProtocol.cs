using System.Buffers.Binary;

namespace OpenPeripheralHub.Protocols;

internal sealed class MchoseMouseProtocol(HidDeviceInfo endpoint)
{
    internal static IReadOnlyList<int> PollingRates { get; } = [125, 500, 1000, 2000, 4000, 8000];
    internal static IReadOnlyList<string> LiftOffDistances { get; } = ["0.7 mm", "0.9 mm", "1.2 mm", "1.4 mm", "1.7 mm"];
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

    public async Task<int> ReadLiftOffDistanceAsync(byte profile)
    {
        using var session = new HidRequestSession(endpoint);
        return await ReadLiftOffDistanceAsync(session, profile);
    }

    public async Task<int> SetLiftOffDistanceAsync(byte profile, int index)
    {
        if (index < 0 || index >= LiftOffDistances.Count) throw new ArgumentOutOfRangeException(nameof(index));
        using var session = new HidRequestSession(endpoint);
        if (await ReadLiftOffDistanceAsync(session, profile) != index)
            await SendAsync(session, 0x0109, [profile, (byte)index]);
        int verified = await ReadLiftOffDistanceAsync(session, profile);
        if (verified != index) throw new IOException("鼠标静默高度回读不一致。");
        return verified;
    }

    private static async Task<int> ReadLiftOffDistanceAsync(HidRequestSession session, byte profile)
    {
        if ((await ReadPerformanceAsync(session))[0] != profile)
            throw new IOException("鼠标方案已切换，请重新读取。");
        byte[] response = await SendAsync(session, 0x0009, [profile]);
        if (response.Length == 0 || response[0] >= LiftOffDistances.Count)
            throw new IOException("鼠标返回了未知的静默高度。");
        return response[0];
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

    public async Task<MchoseMouseSettings> SetDpiAsync(MchoseMouseSettings expected, int stage, int xDpi, int? yDpi)
    {
        if (xDpi is < 200 or > 50000 || yDpi is < 200 or > 50000)
            throw new ArgumentOutOfRangeException(nameof(xDpi), "DPI 应在 200–50000 之间。");
        using var session = new HidRequestSession(endpoint);
        var current = await ReadAsync(session);
        ValidateDpiTarget(expected, current, stage);
        if ((current.Vertical != null) != yDpi.HasValue)
            throw new IOException("鼠标 DPI 轴设置已切换，请重新读取。");
        if (current.Horizontal[stage] != xDpi)
            await SendAsync(session, 0x0104, DpiPayload(current.Profile, stage, 0, xDpi));
        if (yDpi is int y && current.Vertical![stage] != y)
            await SendAsync(session, 0x0104, DpiPayload(current.Profile, stage, 1, y));
        var verified = await ReadAsync(session);
        ValidateDpiTarget(expected, verified, stage);
        if (verified.Horizontal[stage] != xDpi || verified.Vertical?[stage] != yDpi)
            throw new IOException("鼠标 DPI 回读不一致。");
        return verified;
    }

    public async Task<MchoseMouseSettings> SelectDpiStageAsync(MchoseMouseSettings expected, int stage)
    {
        using var session = new HidRequestSession(endpoint);
        var current = await ReadAsync(session);
        ValidateDpiTarget(expected, current, stage);
        if (current.Stage == stage) return current;
        await SendAsync(session, 0x0103, EncodeDpiTable(current, stage, 0));
        if (current.Vertical != null)
            await SendAsync(session, 0x0103, EncodeDpiTable(current, stage, 1));
        var verified = await ReadAsync(session);
        if (verified.Profile != expected.Profile || verified.Stage != stage)
            throw new IOException("鼠标 DPI 档位回读不一致。");
        return verified;
    }

    private static void ValidateDpiTarget(MchoseMouseSettings expected, MchoseMouseSettings current, int stage)
    {
        if (current.Profile != expected.Profile || current.StageCount != expected.StageCount ||
            stage < 0 || stage >= current.StageCount)
            throw new IOException("鼠标方案或可用档位已改变，请重新读取。");
    }

    internal static byte[] EncodeDpiTable(MchoseMouseSettings settings, int stage, byte direction)
    {
        var table = direction == 0 ? settings.Horizontal : settings.Vertical!;
        byte[] report = new byte[17];
        report[0] = settings.Profile;
        report[1] = direction;
        report[2] = settings.Vertical != null ? (byte)1 : (byte)0;
        report[3] = settings.StageCount;
        report[4] = (byte)stage;
        for (int i = 0; i < table.Length; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(report.AsSpan(5 + i * 2), table[i]);
        return report;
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
        ushort[]? dpiY = null;
        if (horizontal[4] == 1)
        {
            byte[] vertical = await SendAsync(session, 0x0003, [profile, 1]);
            if (vertical.Length < 17 || vertical[0] != profile || vertical[1] != 1 ||
                vertical[2] != horizontal[2] || vertical[3] != stage)
                throw new IOException("鼠标 Y 轴 DPI 报文与当前档位不匹配。");
            dpiY = DecodeDpiTable(vertical);
        }
        return new MchoseMouseSettings(profile, stage, horizontal[2], DecodeDpiTable(horizontal), dpiY, DecodePollingIndex(performance[1]));
    }

    private static ushort[] DecodeDpiTable(byte[] response) =>
        Enumerable.Range(0, 6).Select(index => BinaryPrimitives.ReadUInt16LittleEndian(response.AsSpan(5 + index * 2))).ToArray();

    private static async Task<byte[]> ReadPerformanceAsync(HidRequestSession session)
    {
        byte[] performance = await SendAsync(session, 0x0002, []);
        if (performance.Length < 9 || performance[0] > 2)
            throw new IOException("鼠标配置报文无效。");
        return performance;
    }

    private static byte[] DpiPayload(byte profile, int stage, byte direction, int value) =>
        [profile, (byte)stage, direction, (byte)value, (byte)(value >> 8)];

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

internal sealed record MchoseMouseSettings(byte Profile, byte Stage, byte StageCount, ushort[] Horizontal, ushort[]? Vertical, int PollingIndex);
