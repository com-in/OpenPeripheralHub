using System;
using System.Runtime.InteropServices;

namespace OpenPeripheralHub.Services;

public sealed class Win32InputSettingsService
{
    private const uint SPI_GETMOUSESPEED = 0x0070;
    private const uint SPI_SETMOUSESPEED = 0x0071;
    private const uint SPI_GETWHEELSCROLLLINES = 0x0068;
    private const uint SPI_SETWHEELSCROLLLINES = 0x0069;
    private const uint SPI_GETMOUSE = 0x0003;
    private const uint SPI_SETMOUSE = 0x0004;
    private const uint SPI_SETMOUSEBUTTONSWAP = 0x0021;
    private const uint SPI_GETKEYBOARDDELAY = 0x0016;
    private const uint SPI_SETKEYBOARDDELAY = 0x0017;
    private const uint SPI_GETKEYBOARDSPEED = 0x000A;
    private const uint SPI_SETKEYBOARDSPEED = 0x000B;
    private const uint SPIF_UPDATEINIFILE = 0x01;
    private const uint SPIF_SENDCHANGE = 0x02;
    private const int SM_SWAPBUTTON = 23;

    public int GetMouseSpeed()
    {
        int speed = 10;
        SystemParametersInfo(SPI_GETMOUSESPEED, 0, ref speed, 0);
        return Math.Clamp(speed, 1, 20);
    }

    public bool SetMouseSpeed(int speed)
    {
        speed = Math.Clamp(speed, 1, 20);
        return SystemParametersInfo(SPI_SETMOUSESPEED, 0, new IntPtr(speed), SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
    }

    public int GetWheelScrollLines()
    {
        uint lines = 3;
        SystemParametersInfo(SPI_GETWHEELSCROLLLINES, 0, ref lines, 0);
        return lines == uint.MaxValue ? -1 : (int)Math.Min(lines, int.MaxValue);
    }

    public bool SetWheelScrollLines(int lines)
    {
        uint value = lines < 0 ? uint.MaxValue : (uint)Math.Clamp(lines, 0, 20);
        return SystemParametersInfo(SPI_SETWHEELSCROLLLINES, value, IntPtr.Zero, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
    }

    public bool GetEnhancePointerPrecision()
    {
        int[] mouseParams = new int[3];
        if (SystemParametersInfo(SPI_GETMOUSE, 0, mouseParams, 0))
            return mouseParams[2] != 0;
        return false;
    }

    public bool SetEnhancePointerPrecision(bool enabled)
    {
        int[] mouseParams = new int[3];
        if (!SystemParametersInfo(SPI_GETMOUSE, 0, mouseParams, 0))
            return false;
        mouseParams[2] = enabled ? 1 : 0;
        return SystemParametersInfo(SPI_SETMOUSE, 0, mouseParams, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
    }

    public bool GetSwapMouseButtons() => GetSystemMetrics(SM_SWAPBUTTON) != 0;

    public bool SetSwapMouseButtons(bool swapped) =>
        SystemParametersInfo(SPI_SETMOUSEBUTTONSWAP, swapped ? 1u : 0u, IntPtr.Zero, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);

    public int GetKeyboardDelay()
    {
        int delay = 1;
        SystemParametersInfo(SPI_GETKEYBOARDDELAY, 0, ref delay, 0);
        return Math.Clamp(delay, 0, 3);
    }

    public bool SetKeyboardDelay(int delay)
    {
        delay = Math.Clamp(delay, 0, 3);
        return SystemParametersInfo(SPI_SETKEYBOARDDELAY, (uint)delay, IntPtr.Zero, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
    }

    public int GetKeyboardSpeed()
    {
        int speed = 31;
        SystemParametersInfo(SPI_GETKEYBOARDSPEED, 0, ref speed, 0);
        return Math.Clamp(speed, 0, 31);
    }

    public bool SetKeyboardSpeed(int speed)
    {
        speed = Math.Clamp(speed, 0, 31);
        return SystemParametersInfo(SPI_SETKEYBOARDSPEED, (uint)speed, IntPtr.Zero, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, ref int pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, ref uint pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, int[] pvParam, uint fWinIni);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

}
