using System;
using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;
using OpenPeripheralHub.Models;

namespace OpenPeripheralHub.Views;

public sealed partial class DiagnosticsDfuPage : Page
{
    public DiagnosticsDfuPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private bool _loading;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loading = true;
        TestModeToggle.IsOn = false;
        _loading = false;

        PacketLogList.ItemsSource = App.DeviceManager.PacketLogs;
        App.DeviceManager.LiveStateUpdated += OnLiveStateUpdated;
        App.DeviceManager.DfuService.ProgressChanged += OnDfuProgress;
        OnLiveStateUpdated(App.DeviceManager.LatestState);
    }

    private async void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.DeviceManager.LiveStateUpdated -= OnLiveStateUpdated;
        App.DeviceManager.DfuService.ProgressChanged -= OnDfuProgress;
        if (TestModeToggle.IsOn && App.DeviceManager.ActiveDevice != null)
        {
            try { await App.DeviceManager.ActiveDevice.SendHeartbeatAsync(false); } catch { }
        }
    }

    private void OnLiveStateUpdated(GamepadLiveState s)
    {
        var raw = App.DeviceManager.LatestRawState;
        Canvas.SetLeft(LsDot, 54 + s.LeftStickX * 50);
        Canvas.SetTop(LsDot, 54 - s.LeftStickY * 50);
        LsCoordText.Text = $"LS: {s.LeftStickX:F2}, {s.LeftStickY:F2} (Raw {raw.LeftStickX:F2}, {raw.LeftStickY:F2})";

        Canvas.SetLeft(RsDot, 54 + s.RightStickX * 50);
        Canvas.SetTop(RsDot, 54 - s.RightStickY * 50);
        RsCoordText.Text = $"RS: {s.RightStickX:F2}, {s.RightStickY:F2} (Raw {raw.RightStickX:F2}, {raw.RightStickY:F2})";

        LtProgress.Value = s.LeftTrigger * 100.0;
        RtProgress.Value = s.RightTrigger * 100.0;
        GyroText.Text = $"陀螺仪: X={s.GyroX:F1}°  Y={s.GyroY:F1}°  Z={s.GyroZ:F1}°";
        PressedBtnsText.Text = s.PressedButtons.Count > 0
            ? $"当前按下按键: {string.Join(", ", s.PressedButtons)}"
            : "当前按下按键: 无";
    }

    private void OnDfuProgress(int percent, string message)
    {
        DispatcherQueue?.TryEnqueue(() =>
        {
            DfuProgress.Value = percent;
            DfuStatusText.Text = message;
        });
    }

    private async void TestModeToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (App.DeviceManager.ActiveDevice == null)
        {
            _loading = true;
            TestModeToggle.IsOn = false;
            _loading = false;
            App.MainWindowInstance?.ShowToast("未连接手柄", "请先在主页连接手柄后再开启测试模式。", InfoBarSeverity.Warning);
            return;
        }
        await App.DeviceManager.ActiveDevice.SendHeartbeatAsync(TestModeToggle.IsOn);
    }

    private async void StartStickCal_Click(object sender, RoutedEventArgs e)
    {
        var dev = App.DeviceManager.ActiveDevice;
        if (dev == null || !dev.SupportsHardwareConfig)
        {
            App.MainWindowInstance?.ShowToast("无法开始校准", "请先通过支持硬件配置的 HID 通道连接手柄。", InfoBarSeverity.Warning);
            return;
        }
        await dev.SetCalibrationAsync(true, "StickTrigger");
        App.MainWindowInstance?.ShowToast("校准开始", "请缓慢旋转左右摇杆并将扳机按到底部。", InfoBarSeverity.Informational);
    }

    private async void StartGyroCal_Click(object sender, RoutedEventArgs e)
    {
        var dev = App.DeviceManager.ActiveDevice;
        if (dev == null || !dev.SupportsHardwareConfig)
        {
            App.MainWindowInstance?.ShowToast("无法开始校准", "请先通过支持硬件配置的 HID 通道连接手柄。", InfoBarSeverity.Warning);
            return;
        }
        await dev.SetCalibrationAsync(true, "Gyro");
        App.MainWindowInstance?.ShowToast("陀螺仪校准", "请将手柄静止平放于桌面 3 秒。", InfoBarSeverity.Informational);
    }

    private async void StopCal_Click(object sender, RoutedEventArgs e)
    {
        var dev = App.DeviceManager.ActiveDevice;
        if (dev == null || !dev.SupportsHardwareConfig)
        {
            App.MainWindowInstance?.ShowToast("未连接可校准设备", "当前没有正在进行硬件校准的手柄。", InfoBarSeverity.Warning);
            return;
        }
        await dev.SetCalibrationAsync(false, "StickTrigger");
        App.MainWindowInstance?.ShowToast("校准已结束", "校准数据已保存至手柄闪存。", InfoBarSeverity.Success);
    }

    private async void PickFirmware_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".bin");
        picker.FileTypeFilter.Add(".ufw");
        picker.FileTypeFilter.Add(".uf2");
        picker.FileTypeFilter.Add(".hex");
        if (App.MainWindowInstance != null)
        {
            IntPtr hwnd = WindowNative.GetWindowHandle(App.MainWindowInstance);
            InitializeWithWindow.Initialize(picker, hwnd);
        }
        var file = await picker.PickSingleFileAsync();
        if (file != null)
            FirmwarePathBox.Text = file.Path;
    }

    private bool _dfuRunning;

    private async void StartDfu_Click(object sender, RoutedEventArgs e)
    {
        if (_dfuRunning) return;
        var dev = App.DeviceManager.ActiveDevice;
        if (dev == null || !dev.SupportsHardwareConfig)
        {
            App.MainWindowInstance?.ShowToast("无法执行固件升级", "请先使用 USB 有线连接支持 DFU 的 HID 手柄。", InfoBarSeverity.Warning);
            return;
        }

        string path = FirmwarePathBox.Text.Trim();
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            App.MainWindowInstance?.ShowToast("未选择固件包", "请先选择有效的 .bin / .ufw / .uf2 固件文件。", InfoBarSeverity.Warning);
            return;
        }

        _dfuRunning = true;
        try
        {
            var info = App.DeviceManager.DfuService.InspectFirmwareFile(path);
            await App.DeviceManager.DfuService.ExecuteUpgradeAsync(dev, info);
            App.MainWindowInstance?.ShowToast("DFU 流程完成", $"固件 {info.FileName} (CRC32: 0x{info.Crc32:X8}) 升级流程已执行完毕。", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            DfuStatusText.Text = $"升级失败：{ex.Message}";
            App.MainWindowInstance?.ShowToast("DFU 升级异常", ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            _dfuRunning = false;
        }
    }

    private void ClearLogs_Click(object sender, RoutedEventArgs e)
    {
        App.DeviceManager.PacketLogs.Clear();
    }
}
