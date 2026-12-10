namespace OpenPeripheralHub.Protocols;

internal sealed class MchoseHeadsetProtocol(HidDeviceInfo endpoint) : IAudioBoard
{
    private static readonly string[] Models = ["MCHOSE S9 PRO", "MCHOSE G9 PRO", "MCHOSE V9", "MCHOSE V9 PRO"];
    private static readonly string[] Modes = ["游戏 1", "游戏 2", "音乐"];
    public string DevicePath => endpoint.DevicePath;
    public string Name => endpoint.ProductName;
    public IReadOnlyList<string> Presets => Modes;
    public bool SupportsLighting => endpoint.ProductName.Trim().Equals("MCHOSE S9 PRO", StringComparison.OrdinalIgnoreCase) ||
        endpoint.ProductName.Trim().Equals("MCHOSE G9 PRO", StringComparison.OrdinalIgnoreCase);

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

    public async Task<MchoseHeadsetLighting> SetLightingAsync(MchoseHeadsetLighting lighting)
    {
        if (!SupportsLighting) throw new IOException("该型号未开放 BLK 灯效。");
        byte[][] program = EncodeLightingProgram(lighting);
        using var hid = new HidRequestSession(endpoint);
        byte[] battery = await QueryAsync(hid, 101, 64);
        if (battery[3] == 26) throw new IOException("耳机已休眠，请唤醒后重试。");
        if (program[1][2] == 0) await Task.Delay(100);
        foreach (byte[] report in program) await hid.WriteAsync(report);
        return lighting;
    }

    internal static byte[][] EncodeLightingProgram(MchoseHeadsetLighting lighting)
    {
        if (lighting.Mode > 3 || lighting.Speed is < 10 or > 100 || lighting.Rgb is < 0 or > 0xFFFFFF)
            throw new ArgumentOutOfRangeException(nameof(lighting));
        byte mode = lighting.Enabled ? lighting.Mode : (byte)0;
        int[] colors = !lighting.Enabled ? new int[128] : mode switch
        {
            0 => [lighting.Rgb, 0, 0, 0, 0xFF0000, 0, 0, 0],
            1 => CreateRainbow(),
            _ => Gradient(lighting.Rgb, 0, 128).ToArray()
        };
        byte[] configure = CreateLightingReport(3);
        configure[2] = mode;
        configure[3] = mode == 0 ? (byte)1 : (byte)colors.Length;
        configure[5] = mode is 1 or 2 ? (byte)(110 - lighting.Speed) : (byte)0;
        var reports = new List<byte[]> { CreateLightingReport(2), configure };
        for (int i = 0; i < colors.Length; i += 4)
        {
            byte[] packet = CreateLightingReport(4);
            packet[2] = (byte)i;
            for (int j = 0; j < Math.Min(4, colors.Length - i); j++)
            {
                int rgb = colors[i + j];
                packet[4 + j * 3] = (byte)(rgb >> 16);
                packet[5 + j * 3] = (byte)(rgb >> 8);
                packet[6 + j * 3] = (byte)rgb;
            }
            reports.Add(packet);
        }
        reports.Add(CreateLightingReport(5));
        reports.Add(CreateLightingReport(1));
        return reports.ToArray();
    }

    private static byte[] CreateLightingReport(byte command)
    {
        byte[] report = new byte[16];
        report[0] = 255;
        report[1] = command;
        return report;
    }

    private static int[] CreateRainbow()
    {
        int[] colors = [0xFE0303, 0xFFA003, 0xFEF605, 0x03FF04, 0x0466D9, 0x04C1FF, 0xFD3BE8];
        return colors.SelectMany((color, index) => Gradient(color, colors[(index + 1) % colors.Length], 18)).ToArray();
    }

    private static IEnumerable<int> Gradient(int start, int end, int steps)
    {
        for (int i = 0; i < steps; i++)
        {
            int color = 0;
            for (int shift = 16; shift >= 0; shift -= 8)
            {
                int from = (start >> shift) & 255;
                int to = (end >> shift) & 255;
                color |= (int)Math.Round(from + i * (to - from) / (steps - 1.0), MidpointRounding.AwayFromZero) << shift;
            }
            yield return color;
        }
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
