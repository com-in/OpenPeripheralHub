namespace OpenPeripheralHub.Protocols;

internal sealed class HidRequestSession : IDisposable
{
    private readonly Win32HidTransport _transport;

    public HidRequestSession(HidDeviceInfo endpoint)
    {
        _transport = new Win32HidTransport(endpoint);
        if (_transport.Open()) return;
        _transport.Dispose();
        throw new IOException(_transport.LastError ?? "无法打开设备的配置接口。");
    }

    public async Task<byte[]> ExchangeAsync(byte[] request, Func<byte[], bool> matches,
        CancellationToken cancellationToken = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));
        var response = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnReport(byte[] report)
        {
            if (matches(report)) response.TrySetResult(report);
        }

        _transport.ReportReceived += OnReport;
        try
        {
            if (!await _transport.WriteReportAsync(request, deadline.Token))
                throw new IOException(_transport.LastError ?? "设备未接收 HID 请求。");
            return await response.Task.WaitAsync(deadline.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("设备未在两秒内响应。");
        }
        finally { _transport.ReportReceived -= OnReport; }
    }

    public async Task WriteAsync(byte[] request)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        if (!await _transport.WriteReportAsync(request, deadline.Token))
            throw new IOException(_transport.LastError ?? "设备未接收 HID 请求。");
    }

    public void Dispose() => _transport.Dispose();
}
