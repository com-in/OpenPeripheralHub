using System;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using OpenPeripheralHub.Models;

namespace OpenPeripheralHub.Views;

public sealed partial class SticksPage : Page
{
    private bool _loading = true;

    public SticksPage()
    {
        InitializeComponent();
        Loaded += (_, _) => LoadData();
    }

    private void LoadData()
    {
        _loading = true;
        var ls = App.DeviceManager.ActiveProfile.LeftStick;
        var rs = App.DeviceManager.ActiveProfile.RightStick;

        LsInnerSlider.Value = ls.InnerDeadzone;
        LsOuterSlider.Value = ls.OuterDeadzone;
        LsAntiSlider.Value = ls.AntiDeadzone;
        LsCurveSlider.Value = ls.CurveP1Y;
        LsRawToggle.IsOn = ls.RawSquareMode;

        RsInnerSlider.Value = rs.InnerDeadzone;
        RsOuterSlider.Value = rs.OuterDeadzone;
        RsAntiSlider.Value = rs.AntiDeadzone;
        RsCurveSlider.Value = rs.CurveP1Y;
        RsRawToggle.IsOn = rs.RawSquareMode;

        _loading = false;
        RedrawCurves();
    }

    private void StickParam_Changed(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_loading) return;
        SaveToModel();
        RedrawCurves();
    }

    private void StickToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        SaveToModel();
    }

    private void SaveToModel()
    {
        var ls = App.DeviceManager.ActiveProfile.LeftStick;
        ls.InnerDeadzone = (int)LsInnerSlider.Value;
        ls.OuterDeadzone = (int)LsOuterSlider.Value;
        ls.AntiDeadzone = (int)LsAntiSlider.Value;
        ls.CurveP1Y = (int)LsCurveSlider.Value;
        ls.CurveP2Y = Math.Min(100, ls.CurveP1Y + 33);
        ls.RawSquareMode = LsRawToggle.IsOn;

        var rs = App.DeviceManager.ActiveProfile.RightStick;
        rs.InnerDeadzone = (int)RsInnerSlider.Value;
        rs.OuterDeadzone = (int)RsOuterSlider.Value;
        rs.AntiDeadzone = (int)RsAntiSlider.Value;
        rs.CurveP1Y = (int)RsCurveSlider.Value;
        rs.CurveP2Y = Math.Min(100, rs.CurveP1Y + 33);
        rs.RawSquareMode = RsRawToggle.IsOn;
    }

    private void RedrawCurves()
    {
        DrawCurve(LeftCurveCanvas, App.DeviceManager.ActiveProfile.LeftStick);
        DrawCurve(RightCurveCanvas, App.DeviceManager.ActiveProfile.RightStick);
    }

    private static void DrawCurve(Canvas canvas, StickSettings s)
    {
        canvas.Children.Clear();
        double w = canvas.Width;
        double h = canvas.Height;

        canvas.Children.Add(new Line
        {
            X1 = 0, Y1 = h, X2 = w, Y2 = 0,
            Stroke = new SolidColorBrush(Colors.Gray),
            StrokeThickness = 1,
            Opacity = 0.4
        });

        var poly = new Polyline
        {
            Stroke = new SolidColorBrush(Colors.DeepSkyBlue),
            StrokeThickness = 2.5
        };

        double p0x = s.InnerDeadzone / 100.0;
        double p0y = s.AntiDeadzone / 100.0;
        double p1x = 0.35;
        double p1y = s.CurveP1Y / 100.0;
        double p2x = 0.70;
        double p2y = s.CurveP2Y / 100.0;
        double p3x = s.OuterDeadzone / 100.0;
        double p3y = 1.0;

        poly.Points.Add(new Point(0, h));
        poly.Points.Add(new Point(p0x * w, h));

        for (int i = 0; i <= 24; i++)
        {
            double t = i / 24.0;
            double u = 1.0 - t;
            double x = u * u * u * p0x + 3 * u * u * t * p1x + 3 * u * t * t * p2x + t * t * t * p3x;
            double y = u * u * u * p0y + 3 * u * u * t * p1y + 3 * u * t * t * p2y + t * t * t * p3y;
            poly.Points.Add(new Point(Math.Clamp(x, 0, 1) * w, (1.0 - Math.Clamp(y, 0, 1)) * h));
        }

        poly.Points.Add(new Point(w, 0));
        canvas.Children.Add(poly);
    }

    private async void ApplySticks_Click(object sender, RoutedEventArgs e)
    {
        SaveToModel();
        await App.DeviceManager.SaveLocalProfilesAsync();
        var dev = App.DeviceManager.ActiveDevice;
        if (dev != null && dev.SupportsHardwareConfig)
        {
            await dev.ApplySticksAsync(App.DeviceManager.ActiveProfile);
            App.MainWindowInstance?.ShowToast("摇杆参数已应用", "左右摇杆死区与自定义曲线已同步至设备。", InfoBarSeverity.Success);
        }
        else if (dev != null)
        {
            App.MainWindowInstance?.ShowToast("摇杆参数已保存", $"已保存至本地方案（{dev.Descriptor.DisplayName} 当前通道不支持板载曲线写入）。", InfoBarSeverity.Informational);
        }
        else
        {
            App.MainWindowInstance?.ShowToast("摇杆参数已保存", "当前未连接手柄，设置已保存至本地方案。", InfoBarSeverity.Warning);
        }
    }
}
