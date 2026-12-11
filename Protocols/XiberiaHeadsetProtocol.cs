namespace OpenPeripheralHub.Protocols;

internal sealed class XiberiaHeadsetProtocol(HidDeviceInfo endpoint) : IAudioBoard
{
    private static readonly string[] Modes = ["FPS", "FPS 增强", "音乐", "电影"];
    public IReadOnlyList<string> Presets => Modes;
    public string DevicePath => endpoint.DevicePath;
    public string Name => string.IsNullOrWhiteSpace(endpoint.ProductName)
        ? $"西伯利亚 K06S ({endpoint.VendorId:X4}:{endpoint.ProductId:X4})" : endpoint.ProductName;

    public static bool IsSupportedEndpoint(HidDeviceInfo candidate) =>
        !candidate.IsBluetooth && candidate.UsagePage >= 0xFF00 &&
        candidate.InputReportByteLength == 64 && candidate.OutputReportByteLength == 64 &&
        ((candidate.VendorId == 14073 && candidate.ProductId is 61442 or 53249) ||
         (candidate.VendorId == 14291 && candidate.ProductId == 53961));

    public async Task<XiberiaHeadsetSettings> ReadAsync()
    {
        using var hid = new HidRequestSession(endpoint);
        var state = await ReadAsync(hid);
        if (state.Battery.HasValue) return state;
        try
        {
            byte[] response = await SendAsync(hid, 9, [0]);
            if (response.Length > 0 && response[0] <= 100)
                return state with { Battery = response[0] };
        }
        catch (TimeoutException) { } // Older revisions can expose battery only through the handshake.
        return state;
    }

    public async Task<AudioBoardState> ReadSettingsAsync()
    {
        var state = await ReadAsync();
        var flags = new List<string>();
        flags.Add(state.Battery is int percent ? $"电量 {percent}%" : "电量未知");
        flags.Add(state.MicEnabled ? "麦克风已开启" : "麦克风已静音");
        if (state.MicMonitoring) flags.Add("监听");
        if (state.MicBoost) flags.Add("增益");
        if (state.MicDenoise) flags.Add("降噪");
        flags.Add(state.PromptToneEnabled ? "提示音开启" : "提示音关闭");
        return new AudioBoardState(string.Join(" · ", flags), state.Preset);
    }

    public async Task SetPresetAsync(int eq)
    {
        if (eq is < 0 or > 3) throw new ArgumentOutOfRangeException(nameof(eq));
        using var hid = new HidRequestSession(endpoint);
        var original = await ReadAsync(hid);
        if (original.Preset == eq) return;
        await SendAsync(hid, 3, [(byte)eq, 0]);
        if ((await ReadAsync(hid)).Preset != eq)
            throw new IOException("耳机 EQ 预设回读不一致。");
    }

    public async Task SetVolumeAsync(int percent)
    {
        using var hid = new HidRequestSession(endpoint);
        await ReadAsync(hid);
        await SendAsync(hid, 1, EncodeVolumePayload(percent));
    }

    internal static byte[] EncodeVolumePayload(int percent)
    {
        if (percent is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(percent));
        int level = (int)Math.Round(percent * 65535.0 / 100, MidpointRounding.AwayFromZero);
        return [33, 1, 2, 1, 9, 1, 2, (byte)level, (byte)(level >> 8)];
    }

    private static async Task<XiberiaHeadsetSettings> ReadAsync(HidRequestSession hid) =>
        DecodeStatus(await SendAsync(hid, 1, []));

    internal static XiberiaHeadsetSettings DecodeStatus(byte[] data)
    {
        if (data.Length < 11 || data[0] == 0 || data[4] > 3)
            throw new IOException("耳机离线，或返回了不支持的设置报文。");
        return new XiberiaHeadsetSettings(data[3] <= 100 ? data[3] : null, data[4],
            data[5] == 0, data[6] == 1, data[7] == 1, data[8] == 1, data[9] == 0);
    }

    internal static byte[] Encode(byte command, byte[] payload)
    {
        if (payload.Length > 59) throw new ArgumentOutOfRangeException(nameof(payload));
        var report = new byte[64];
        report[0] = 0x55;
        report[1] = 0x10;
        report[2] = command;
        report[3] = (byte)payload.Length;
        payload.CopyTo(report, 4);
        // For this protocol the final payload slot carries the additive checksum.
        report[4 + Math.Max(0, payload.Length - 1)] = (byte)payload.Sum(value => (int)value);
        return report;
    }

    private static async Task<byte[]> SendAsync(HidRequestSession hid, byte command, byte[] payload)
    {
        byte[] response = await hid.ExchangeAsync(Encode(command, payload), report =>
            report.Length == 64 && report[0] == 0x55 && report[1] == 0x10 &&
            report[2] == command && report[3] <= 59);
        return response[4..(4 + response[3])];
    }
}

internal sealed record XiberiaHeadsetSettings(int? Battery, int Preset,
    bool MicEnabled, bool MicMonitoring, bool MicBoost, bool MicDenoise, bool PromptToneEnabled);
