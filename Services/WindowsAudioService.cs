using System.Runtime.InteropServices;
using OpenPeripheralHub.Models;

namespace OpenPeripheralHub.Services;

internal static class WindowsAudioService
{
    private const uint ActiveState = 1;
    private static readonly Guid EnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly PropertyKey FriendlyName = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);
    private static readonly PropertyKey ListenEnabled = new(new Guid("24DBB0FC-9311-4B3D-9CF0-18FF155639D4"), 1);
    private const ushort VariantBool = 11;

    public static List<PeripheralItem> Enumerate()
    {
        var results = new List<PeripheralItem>();
        var enumerator = CreateEnumerator();
        try
        {
            ReadEndpoints(0, enumerator, results);
            ReadEndpoints(1, enumerator, results);
            return results;
        }
        finally { Release(enumerator); }
    }

    private static void ReadEndpoints(int flow, IMMDeviceEnumerator enumerator, List<PeripheralItem> results)
    {
        enumerator.EnumAudioEndpoints(flow, ActiveState, out var collection);
        try
        {
            collection.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                collection.Item(i, out var device);
                try
                {
                    device.GetId(out string id);
                    device.OpenPropertyStore(0, out var properties);
                    try
                    {
                        string? name = ReadName(properties);
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        results.Add(new PeripheralItem
                        {
                            Id = id,
                            Name = name,
                            Category = PeripheralCategory.Audio,
                            ConnectionMode = ConnectionMode.SystemAudio,
                            IsConnected = true,
                            Subtitle = flow == 1 ? "音频输入" : "音频输出",
                            ProtocolBadge = "Windows Core Audio",
                            AudioEndpointId = id,
                            IsAudioCapture = flow == 1
                        });
                    }
                    finally { Release(properties); }
                }
                catch (COMException) { } // The endpoint can disappear during enumeration.
                finally { Release(device); }
            }
        }
        finally { Release(collection); }
    }

    public static (int Volume, bool Muted) Read(string id) =>
        WithVolume(id, endpoint =>
        {
            endpoint.GetMasterVolumeLevelScalar(out float volume);
            endpoint.GetMute(out bool muted);
            return ((int)Math.Round(volume * 100), muted);
        });

    public static void Apply(string id, int volume, bool mute) =>
        WithVolume(id, endpoint =>
        {
            endpoint.GetMasterVolumeLevelScalar(out float currentVolume);
            endpoint.GetMute(out bool currentMute);
            float target = Math.Clamp(volume, 0, 100) / 100f;
            if (Math.Abs(currentVolume - target) >= 0.005f)
                endpoint.SetMasterVolumeLevelScalar(target, IntPtr.Zero);
            if (mute != currentMute)
                endpoint.SetMute(mute, IntPtr.Zero);
            return true;
        });

    public static bool? ReadMicrophoneListen(string id) => WithCaptureProperties(id, 0, ReadMicrophoneListen);

    public static bool SetMicrophoneListen(string id, bool enabled)
    {
        WithCaptureProperties(id, 2, properties =>
        {
            if (ReadMicrophoneListen(properties) is not bool current)
                throw new COMException("Windows 返回了未知的麦克风监听属性。");
            if (current != enabled)
            {
                var key = ListenEnabled;
                var value = new PropVariant { Type = VariantBool, Boolean = enabled ? (short)-1 : (short)0 };
                properties.SetValue(ref key, ref value);
                properties.Commit();
            }
            return true;
        });
        return ReadMicrophoneListen(id) == enabled;
    }

    private static bool? ReadMicrophoneListen(IPropertyStore properties)
    {
        var key = ListenEnabled;
        properties.GetValue(ref key, out var value);
        try
        {
            return value.Type switch { 0 => false, VariantBool => value.Boolean != 0, _ => null };
        }
        finally { PropVariantClear(ref value); }
    }

    private static T WithCaptureProperties<T>(string id, uint access, Func<IPropertyStore, T> read)
    {
        var enumerator = CreateEnumerator();
        try
        {
            enumerator.GetDevice(id, out var device);
            try
            {
                if (device is not IMMEndpoint endpoint) throw new COMException("音频端点不支持侦听设置。");
                endpoint.GetDataFlow(out int flow);
                if (flow != 1) throw new COMException("侦听设置仅适用于麦克风端点。");
                device.OpenPropertyStore(access, out var properties);
                try { return read(properties); }
                finally { Release(properties); }
            }
            finally { Release(device); }
        }
        finally { Release(enumerator); }
    }

    private static T WithVolume<T>(string id, Func<IAudioEndpointVolume, T> callback)
    {
        var enumerator = CreateEnumerator();
        try
        {
            enumerator.GetDevice(id, out var device);
            try
            {
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                device.Activate(ref iid, 23, IntPtr.Zero, out object endpoint);
                try { return callback((IAudioEndpointVolume)endpoint); }
                finally { Release(endpoint); }
            }
            finally { Release(device); }
        }
        finally { Release(enumerator); }
    }

    private static IMMDeviceEnumerator CreateEnumerator() =>
        (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(EnumeratorClass, throwOnError: true)!)!;

    private static string? ReadName(IPropertyStore properties)
    {
        var key = FriendlyName;
        properties.GetValue(ref key, out var value);
        try { return value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) : null; }
        finally { PropVariantClear(ref value); }
    }

    private static void Release(object value) => Marshal.ReleaseComObject(value);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey(Guid formatId, uint id)
    {
        public Guid FormatId = formatId;
        public uint Id = id;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public IntPtr Pointer;
        [FieldOffset(8)] public short Boolean;
        // The union includes variants made of a count and an aligned pointer.
        [FieldOffset(8)] public CountedPointer Vector;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CountedPointer
    {
        public uint Count;
        public IntPtr Pointer;
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, uint stateMask, out IMMDeviceCollection devices);
        void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        void GetCount(out uint count);
        void Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid iid, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object value);
        void OpenPropertyStore(uint access, out IPropertyStore properties);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
        void SetValue(ref PropertyKey key, ref PropVariant value);
        void Commit();
    }

    [ComImport, Guid("1BE09788-6894-4089-8586-9A2A6C265AC5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMEndpoint
    {
        void GetDataFlow(out int flow);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify(IntPtr notify);
        void UnregisterControlChangeNotify(IntPtr notify);
        void GetChannelCount(out uint count);
        void SetMasterVolumeLevel(float level, IntPtr context);
        void SetMasterVolumeLevelScalar(float level, IntPtr context);
        void GetMasterVolumeLevel(out float level);
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel(uint channel, float level, IntPtr context);
        void SetChannelVolumeLevelScalar(uint channel, float level, IntPtr context);
        void GetChannelVolumeLevel(uint channel, out float level);
        void GetChannelVolumeLevelScalar(uint channel, out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
