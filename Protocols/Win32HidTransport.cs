using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace OpenPeripheralHub.Protocols;

public sealed record HidDeviceInfo(
    string DevicePath,
    ushort VendorId,
    ushort ProductId,
    ushort VersionNumber,
    ushort UsagePage,
    ushort Usage,
    ushort InputReportByteLength,
    ushort OutputReportByteLength,
    string ProductName = "",
    string ManufacturerName = "",
    bool IsBluetooth = false
);

public sealed class Win32HidTransport : IDisposable
{
    private SafeFileHandle? _handle;
    private FileStream? _stream;
    private CancellationTokenSource? _readCts;
    private Task? _readLoopTask;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public HidDeviceInfo Info { get; }
    public bool IsOpen => _handle is { IsInvalid: false, IsClosed: false };

    public event Action<byte[]>? ReportReceived;
    public event Action<Exception>? TransportError;

    public Win32HidTransport(HidDeviceInfo info)
    {
        Info = info;
    }

    public bool Open()
    {
        Close();
        _handle = CreateFile(
            Info.DevicePath,
            GENERIC_READ | GENERIC_WRITE,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero,
            OPEN_EXISTING,
            FILE_FLAG_OVERLAPPED,
            IntPtr.Zero);

        if (_handle.IsInvalid)
        {
            int err = Marshal.GetLastWin32Error();
            _handle.Dispose();
            _handle = null;
            TransportError?.Invoke(new IOException($"无法打开 HID 设备句柄 (Win32 Error {err})，可能被其他程序独占或权限不足。"));
            return false;
        }

        int readBufLen = Info.InputReportByteLength > 0 ? Info.InputReportByteLength : 64;
        _stream = new FileStream(_handle, FileAccess.ReadWrite, readBufLen, isAsync: true);
        _readCts = new CancellationTokenSource();
        _readLoopTask = Task.Run(() => ReadLoopAsync(_readCts.Token));
        return true;
    }

    public async Task<bool> WriteReportAsync(byte[] data, CancellationToken ct = default)
    {
        if (_stream == null || !IsOpen) return false;
        await _writeLock.WaitAsync(ct);
        try
        {
            if (_stream == null || !IsOpen) return false;
            int targetLen = Info.OutputReportByteLength > 0 ? Info.OutputReportByteLength : Math.Max(64, data.Length);
            byte[] buffer = new byte[targetLen];
            Buffer.BlockCopy(data, 0, buffer, 0, Math.Min(data.Length, buffer.Length));
            await _stream.WriteAsync(buffer.AsMemory(0, buffer.Length), ct);
            await _stream.FlushAsync(ct);
            return true;
        }
        catch (Exception ex)
        {
            TransportError?.Invoke(ex);
            return false;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        int readLen = Info.InputReportByteLength > 0 ? Info.InputReportByteLength : 64;
        byte[] buffer = new byte[readLen];
        while (!ct.IsCancellationRequested && _stream != null && IsOpen)
        {
            try
            {
                int n = await _stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct);
                if (n > 0)
                {
                    byte[] copy = new byte[n];
                    Buffer.BlockCopy(buffer, 0, copy, 0, n);
                    try { ReportReceived?.Invoke(copy); } catch { }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                TransportError?.Invoke(ex);
                break;
            }
        }
    }

    public void Close()
    {
        try { _readCts?.Cancel(); } catch { }
        try { _stream?.Dispose(); } catch { }
        try { _handle?.Dispose(); } catch { }
        _stream = null;
        _handle = null;
        _readCts?.Dispose();
        _readCts = null;
    }

    public void Dispose() => Close();

    public static List<HidDeviceInfo> EnumerateDevices(ushort? filterVendorId = null)
    {
        var results = new List<HidDeviceInfo>();
        HidD_GetHidGuid(out Guid hidGuid);

        IntPtr devInfoSet = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (devInfoSet == IntPtr.Zero || devInfoSet == new IntPtr(-1))
            return results;

        try
        {
            var ifaceData = new SP_DEVICE_INTERFACE_DATA
            {
                cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>()
            };

            uint index = 0;
            while (SetupDiEnumDeviceInterfaces(devInfoSet, IntPtr.Zero, ref hidGuid, index++, ref ifaceData))
            {
                SetupDiGetDeviceInterfaceDetail(devInfoSet, ref ifaceData, IntPtr.Zero, 0, out uint reqSize, IntPtr.Zero);
                if (reqSize == 0) continue;

                IntPtr detailBuf = Marshal.AllocHGlobal((int)reqSize);
                try
                {
                    Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(devInfoSet, ref ifaceData, detailBuf, reqSize, out _, IntPtr.Zero))
                        continue;

                    string path = Marshal.PtrToStringUni(detailBuf + 4) ?? string.Empty;
                    if (string.IsNullOrEmpty(path)) continue;

                    using var h = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                    if (h.IsInvalid) continue;

                    var attrs = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                    if (!HidD_GetAttributes(h, ref attrs)) continue;
                    if (filterVendorId.HasValue && attrs.VendorID != filterVendorId.Value) continue;

                    ushort usagePage = 0, usage = 0, inLen = 64, outLen = 64;
                    if (HidD_GetPreparsedData(h, out IntPtr preparsed))
                    {
                        try
                        {
                            if (HidP_GetCaps(preparsed, out HIDP_CAPS caps) == HIDP_STATUS_SUCCESS)
                            {
                                usagePage = caps.UsagePage;
                                usage = caps.Usage;
                                inLen = caps.InputReportByteLength;
                                outLen = caps.OutputReportByteLength;
                            }
                        }
                        finally
                        {
                            HidD_FreePreparsedData(preparsed);
                        }
                    }

                    string productName = ReadHidString(h, HidD_GetProductString);
                    string manufacturerName = ReadHidString(h, HidD_GetManufacturerString);
                    bool isBluetooth = path.Contains("BTHENUM", StringComparison.OrdinalIgnoreCase)
                                       || path.Contains("BTHLE", StringComparison.OrdinalIgnoreCase);

                    results.Add(new HidDeviceInfo(
                        path, attrs.VendorID, attrs.ProductID, attrs.VersionNumber,
                        usagePage, usage, inLen, outLen,
                        productName, manufacturerName, isBluetooth));
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuf);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfoSet);
        }

        return results;
    }

    private static string ReadHidString(SafeFileHandle handle, Func<SafeFileHandle, byte[], int, bool> getter)
    {
        try
        {
            byte[] buf = new byte[256];
            if (getter(handle, buf, buf.Length))
            {
                string s = System.Text.Encoding.Unicode.GetString(buf);
                int nul = s.IndexOf('\0');
                return (nul >= 0 ? s[..nul] : s).Trim();
            }
        }
        catch { }
        return string.Empty;
    }

    #region Win32 P/Invoke
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    private const uint DIGCF_PRESENT = 0x00000002;
    private const uint DIGCF_DEVICEINTERFACE = 0x00000010;
    private const int HIDP_STATUS_SUCCESS = 0x00110000;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDD_ATTRIBUTES
    {
        public int Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_CAPS
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [DllImport("hid.dll", SetLastError = true)]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetAttributes(SafeFileHandle hidDeviceObject, ref HIDD_ATTRIBUTES attributes);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetProductString(SafeFileHandle hidDeviceObject, byte[] buffer, int bufferLength);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetManufacturerString(SafeFileHandle hidDeviceObject, byte[] buffer, int bufferLength);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle hidDeviceObject, out IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);
    #endregion
}
