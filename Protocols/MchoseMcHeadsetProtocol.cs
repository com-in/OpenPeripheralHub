using System.Buffers.Binary;
using System.Text;

namespace OpenPeripheralHub.Protocols;

internal sealed class MchoseMcHeadsetProtocol(HidDeviceInfo endpoint) : IAudioBoard
{
    private const byte ReadMode = 12;
    private const byte WriteMode = 1;
    private const byte Battery = 11;
    private const byte ReadEq = 4;
    private const byte WriteGains = 18;
    private const byte ReadSleep = 14;
    private const byte WriteSleep = 26;
    private const byte ReadModeName = 5;
    private const byte WriteModeName = 24;
    private const byte ReadEqGains = 253;
    internal const int BandCount = 10;
    private static readonly string[] Modes = ["游戏 1", "游戏 2", "游戏 3"];

    private byte ReportId => endpoint.ProductId == 24591 ? (byte)2 : (byte)85;
    public string DevicePath => endpoint.DevicePath;
    public string Name => endpoint.ProductName;
    public IReadOnlyList<string> Presets => Modes;
    public bool SupportsMicNoiseReduction => endpoint.ProductId == 24591;

    public static bool IsSupportedEndpoint(HidDeviceInfo h)
    {
        if (h.VendorId != 14391 || h.IsBluetooth || h.UsagePage < 0xFF00 ||
            h.InputReportByteLength != 64 || h.OutputReportByteLength != 64) return false;
        var name = h.ProductName.Trim();
        return (h.ProductId, name.ToUpperInvariant()) switch
        {
            (24591, "MCHOSE G9 V2") => h.UsagePage == 0xFF02,
            (24593, "MCHOSE V9 PRO 2") or (24595, "MCHOSE R9") => true,
            _ => false
        };
    }

    public async Task<AudioBoardState> ReadSettingsAsync()
    {
        using var hid = new HidRequestSession(endpoint);
        byte[] battery = await QueryAsync(hid, Battery, []);
        if (battery.Length < 2) throw new IOException("耳机电量报文不完整。");
        if (battery[0] == 0) throw new IOException("耳机已休眠，请唤醒后重试。");
        int percent = battery[1] & 0x7F;
        string display = percent <= 100 ? $"电量 {percent}%" : "电量未知";
        if ((battery[1] & 0x80) != 0) display += " · 充电中";
        return new AudioBoardState(display, await ReadModeAsync(hid));
    }

    public async Task SetPresetAsync(int preset)
    {
        ValidateMode(preset);
        using var hid = new HidRequestSession(endpoint);
        if (await ReadModeAsync(hid) == preset) return;
        await WriteAndConfirmAsync(hid, WriteMode, [(byte)preset], async () => await ReadModeAsync(hid) == preset,
            "耳机预设回读不一致。");
    }

    public async Task<MchoseEqPreset> ReadEqualizerAsync(int mode)
    {
        ValidateMode(mode);
        using var hid = new HidRequestSession(endpoint);
        var gains = await ReadGainsAsync(hid, mode);
        return new MchoseEqPreset(await ReadNameAsync(hid, mode), gains);
    }

    public async Task SaveEqualizerAsync(int mode, MchoseEqPreset preset)
    {
        ValidateMode(mode);
        byte[] gains = EncodeGains(mode, preset.Gains);
        byte[] name = Encoding.UTF8.GetBytes(preset.Name);
        if (name.Length > 54 || preset.Name.Contains('\0'))
            throw new ArgumentOutOfRangeException(nameof(preset), "预设名称最多 54 个 UTF-8 字节，且不能含空字符。");

        using var hid = new HidRequestSession(endpoint);
        short[] desired = DecodeGainValues(gains.AsSpan(2));
        if (!(await ReadGainsAsync(hid, mode)).SequenceEqual(desired))
            await WriteAndConfirmAsync(hid, WriteGains, gains,
                async () => (await ReadGainsAsync(hid, mode)).SequenceEqual(desired), "EQ 增益回读不一致。");
        if (!string.Equals(await ReadNameAsync(hid, mode), preset.Name, StringComparison.Ordinal))
            await WriteAndConfirmAsync(hid, WriteModeName, [(byte)mode, .. name],
                async () => await ReadNameAsync(hid, mode) == preset.Name, "EQ 名称回读不一致。");
    }

    public async Task<int> ReadSleepAsync()
    {
        using var hid = new HidRequestSession(endpoint);
        return await ReadSleepAsync(hid);
    }

    public async Task SetSleepAsync(int minutes)
    {
        if (minutes is < 0 or > ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(minutes));
        using var hid = new HidRequestSession(endpoint);
        if (await ReadSleepAsync(hid) == minutes) return;
        await WriteAndConfirmAsync(hid, WriteSleep, [(byte)(minutes >> 8), (byte)minutes],
            async () => await ReadSleepAsync(hid) == minutes, "自动关机时间回读不一致。");
    }

    public async Task<bool> ReadMicNoiseReductionAsync()
    {
        EnsureMicNoiseReduction();
        using var hid = new HidRequestSession(endpoint);
        return await ReadMicNoiseReductionAsync(hid);
    }

    public async Task<bool> SetMicNoiseReductionAsync(bool enabled)
    {
        EnsureMicNoiseReduction();
        using var hid = new HidRequestSession(endpoint);
        if (await ReadMicNoiseReductionAsync(hid) != enabled)
            await WriteAndConfirmAsync(hid, 41, [enabled ? (byte)1 : (byte)0],
                async () => await ReadMicNoiseReductionAsync(hid) == enabled, "麦克风降噪回读不一致。");
        return enabled;
    }

    private void EnsureMicNoiseReduction()
    {
        if (!SupportsMicNoiseReduction) throw new IOException("这款耳机不支持该麦克风降噪协议。");
    }

    private async Task<bool> ReadMicNoiseReductionAsync(HidRequestSession hid)
    {
        var body = await QueryAsync(hid, 20, []);
        if (body.Length == 0 || body[0] > 1) throw new IOException("麦克风降噪报文无效。");
        return body[0] == 1;
    }

    private async Task<int> ReadModeAsync(HidRequestSession hid)
    {
        var body = await QueryAsync(hid, ReadMode, []);
        return body.Length > 0 && body[0] < Modes.Length ? body[0] : throw new IOException("耳机返回了未知 EQ 模式。");
    }

    private async Task<int> ReadSleepAsync(HidRequestSession hid)
    {
        var body = await QueryAsync(hid, ReadSleep, []);
        return body.Length >= 2 ? BinaryPrimitives.ReadUInt16BigEndian(body) : throw new IOException("关机时间报文不完整。");
    }

    private async Task<short[]> ReadGainsAsync(HidRequestSession hid, int mode)
    {
        var body = await QueryAsync(hid, ReadEq, [(byte)mode, ReadEqGains], matchPrefix: true);
        return DecodeGains(body);
    }

    private async Task<string> ReadNameAsync(HidRequestSession hid, int mode)
    {
        var body = await QueryAsync(hid, ReadModeName, [(byte)mode], matchPrefix: true);
        int terminator = Array.IndexOf(body, (byte)0, 1);
        return Encoding.UTF8.GetString(body, 1, (terminator < 0 ? body.Length : terminator) - 1);
    }

    private async Task WriteAndConfirmAsync(HidRequestSession hid, byte command, byte[] body,
        Func<Task<bool>> verify, string error)
    {
        await hid.WriteAsync(Encode(ReportId, 2, command, body));
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (await verify()) return;
            await Task.Delay(60);
        }
        throw new IOException(error);
    }

    private static void ValidateMode(int mode)
    {
        if (mode < 0 || mode >= Modes.Length) throw new ArgumentOutOfRangeException(nameof(mode));
    }

    internal static byte[] EncodeGains(int mode, IReadOnlyList<short> gains)
    {
        ValidateMode(mode);
        if (gains.Count != BandCount || gains.Any(value => value is < -120 or > 120))
            throw new ArgumentOutOfRangeException(nameof(gains), "EQ 必须为 10 段，各段范围为 −12 至 +12 dB。");
        var body = new byte[2 + 2 * BandCount];
        body[0] = (byte)mode;
        body[1] = BandCount;
        for (int i = 0; i < BandCount; i++)
            BinaryPrimitives.WriteInt16BigEndian(body.AsSpan(2 + 2 * i), gains[i]);
        return body;
    }

    internal static short[] DecodeGains(byte[] body)
    {
        if (body.Length < 3 + 2 * BandCount || body[0] >= Modes.Length ||
            body[1] != ReadEqGains || body[2] != BandCount)
            throw new IOException("未收到完整的十段 EQ 报文。");
        int offset = body.Length == 3 + 2 * BandCount ? 3 : 4;
        if (body.Length != offset + 2 * BandCount ||
            (offset == 4 && (body[3] >> 4 > 1 || (body[3] & 15) != 0)))
            throw new IOException("EQ 报文分包无效。");
        var values = DecodeGainValues(body.AsSpan(offset));
        if (values.Any(value => value is < -120 or > 120)) throw new IOException("EQ 报文增益越界。");
        return values;
    }

    private static short[] DecodeGainValues(ReadOnlySpan<byte> data)
    {
        var values = new short[BandCount];
        for (int i = 0; i < values.Length; i++)
            values[i] = BinaryPrimitives.ReadInt16BigEndian(data[(2 * i)..]);
        return values;
    }

    internal static byte[] Encode(byte reportId, byte type, byte command, byte[] body)
    {
        if (body.Length > 55) throw new ArgumentOutOfRangeException(nameof(body));
        byte[] report = new byte[64];
        report[0] = reportId;
        report[1] = 0xAA;
        report[2] = 1;
        report[4] = (byte)(body.Length + 1);
        report[6] = type;
        report[7] = command;
        body.CopyTo(report, 8);
        return report;
    }

    internal static byte[]? Decode(byte reportId, byte command, byte[] frame)
    {
        if (frame.Length < 9 || frame[0] != reportId || frame[1] != 0xAA || frame[2] != 1 ||
            frame[5] != 0 || frame[6] != 1 || frame[7] != command || frame[4] == 0)
            return null;
        int checksumIndex = 7 + frame[4];
        if (checksumIndex >= frame.Length) return null;
        byte checksum = 0;
        if (frame[3] == 1)
            foreach (byte value in frame.AsSpan(3, checksumIndex - 3)) checksum ^= value;
        return checksum == frame[checksumIndex] ? frame[8..checksumIndex] : null;
    }

    private async Task<byte[]> QueryAsync(HidRequestSession hid, byte command, byte[] arguments, bool matchPrefix = false)
    {
        byte[]? result = null;
        await hid.ExchangeAsync(Encode(ReportId, 1, command, arguments), frame =>
        {
            byte[]? body = Decode(ReportId, command, frame);
            if (body == null || (matchPrefix && !body.AsSpan().StartsWith(arguments))) return false;
            result = body;
            return true;
        });
        return result!;
    }
}

internal sealed record MchoseEqPreset(string Name, short[] Gains);
