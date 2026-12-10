namespace OpenPeripheralHub.Protocols;

internal interface IAudioBoard
{
    string DevicePath { get; }
    string Name { get; }
    IReadOnlyList<string> Presets { get; }
    Task<AudioBoardState> ReadSettingsAsync();
    Task SetPresetAsync(int preset);
}

internal sealed record AudioBoardState(string Status, int Preset);
