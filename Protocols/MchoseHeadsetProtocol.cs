namespace OpenPeripheralHub.Protocols;

internal sealed class MchoseHeadsetProtocol(HidDeviceInfo endpoint) : IAudioBoard
{
    private static readonly string[] Models = ["MCHOSE S9 PRO", "MCHOSE G9 PRO", "MCHOSE V9", "MCHOSE V9 PRO"];
    private static readonly string[] Modes = ["游戏 1", "游戏 2", "音乐"];
    public string DevicePath => endpoint.DevicePath;
    public string Name => endpoint.ProductName;
    public IReadOnlyList<string> Presets => Modes;

    public static bool IsSupportedEndpoint(HidDeviceInfo candidate) =>
        candidate.VendorId == 10525 && candidate.ProductId == 14429 && !candidate.IsBluetooth &&
        candidate.UsagePage >= 0xFF00 && candidate.InputReportByteLength == 64 && candidate.OutputReportByteLength == 64 &&
        Models.Contains(candidate.ProductName.Trim(), StringComparer.OrdinalIgnoreCase);

    public async Task<AudioBoardState> ReadSettingsAsync()
    {
        using var hid = new HidRequestSession(endpoint);
        var battery = await QueryAsync(hid, 101, 64);
        if (battery[3] == 26) throw new IOException("耳机已休眠，请唤醒后重试。");
        string display = battery[2] <= 100 ? $"电量 {battery[2]}%" : "电量未知";
        if (battery[3] == 3) display += " · 充电中";
        return new AudioBoardState(display, await ReadModeAsync(hid));
    }

    public async Task SetPresetAsync(int preset)
    {
        if (preset < 0 || preset >= Modes.Length) throw new ArgumentOutOfRangeException(nameof(preset));
        using var hid = new HidRequestSession(endpoint);
        if (await ReadModeAsync(hid) == preset) return;
        await hid.WriteAsync(Encode(33, 16, (byte)preset));
        if (await ReadModeAsync(hid) != preset) throw new IOException("耳机模式回读不一致。");
    }

    private static async Task<int> ReadModeAsync(HidRequestSession hid)
    {
        var response = await QueryAsync(hid, 17, 16);
        int mode = response[2];
        return mode < Modes.Length ? mode : throw new IOException("耳机返回了未知模式。");
    }

    private static Task<byte[]> QueryAsync(HidRequestSession hid, byte command, int length) =>
        hid.ExchangeAsync(Encode(command, length),
            response => response.Length >= 4 && response[0] == 85 && response[1] == command);

    internal static byte[] Encode(byte command, int length, byte value = 0)
    {
        byte[] report = new byte[length];
        report[0] = 85;
        report[1] = command;
        if (command is 101 or 33) report[2] = 1;
        if (command == 33) report[3] = value;
        return report;
    }
}
