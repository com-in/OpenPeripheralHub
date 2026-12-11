using Windows.Devices.Enumeration;
using Windows.Media.Audio;
using Windows.Media.Capture;
using Windows.Media.Render;

namespace OpenPeripheralHub.Services;

internal sealed class MicrophoneMonitor(
    AudioGraph graph,
    AudioDeviceInputNode input,
    AudioDeviceOutputNode output) : IDisposable
{
    public static async Task<MicrophoneMonitor> CreateAsync(DeviceInformation capture, DeviceInformation playback)
    {
        var settings = new AudioGraphSettings(AudioRenderCategory.Communications)
        {
            PrimaryRenderDevice = playback,
            QuantumSizeSelectionMode = QuantumSizeSelectionMode.LowestLatency
        };
        var graphResult = await AudioGraph.CreateAsync(settings);
        if (graphResult.Status != AudioGraphCreationStatus.Success)
            throw new IOException($"无法创建监听音频流（{graphResult.Status}）。");
        AudioGraph graph = graphResult.Graph;
        AudioDeviceInputNode? input = null;
        AudioDeviceOutputNode? output = null;
        try
        {
            if (!string.Equals(graph.PrimaryRenderDevice?.Id, playback.Id, StringComparison.OrdinalIgnoreCase))
                throw new IOException("所选监听输出已断开。");
            var inputResult = await graph.CreateDeviceInputNodeAsync(MediaCategory.Other, graph.EncodingProperties, capture);
            if (inputResult.Status != AudioDeviceNodeCreationStatus.Success)
                throw new IOException($"无法打开麦克风（{inputResult.Status}）。");
            input = inputResult.DeviceInputNode;
            var outputResult = await graph.CreateDeviceOutputNodeAsync();
            if (outputResult.Status != AudioDeviceNodeCreationStatus.Success)
                throw new IOException($"无法打开监听输出（{outputResult.Status}）。");
            output = outputResult.DeviceOutputNode;
            input.AddOutgoingConnection(output);
            return new MicrophoneMonitor(graph, input, output);
        }
        catch
        {
            input?.Dispose();
            output?.Dispose();
            graph.Dispose();
            throw;
        }
    }

    public void Start(double gain, Action<string> onFailure)
    {
        SetGain(gain);
        graph.UnrecoverableErrorOccurred += (_, error) => onFailure(error.Error.ToString());
        graph.Start();
    }

    public void SetGain(double gain) => input.OutgoingGain = Math.Clamp(gain, 0, 1);

    public void Dispose()
    {
        try { graph.Stop(); }
        finally
        {
            input.Dispose();
            output.Dispose();
            graph.Dispose();
        }
    }
}
