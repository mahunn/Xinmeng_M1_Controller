using System;
using System.Runtime.InteropServices;

namespace MouseCore.Services;

/// <summary>
/// Reads and applies Windows system mouse and wheel settings via corrected Win32 APIs.
/// </summary>
public sealed class MouseSettingsService : IDisposable
{
    private const uint SPI_GETMOUSE = 0x0003;
    private const uint SPI_SETMOUSE = 0x0004;
    private const uint SPI_SETMOUSEBUTTONSWAP = 0x0021;
    private const uint SPI_GETWHEELSCROLLLINES = 0x0068;
    private const uint SPI_SETWHEELSCROLLLINES = 0x0069;
    private const uint SPI_GETWHEELSCROLLCHARS = 0x006C;
    private const uint SPI_SETWHEELSCROLLCHARS = 0x006D;
    private const uint SPI_GETMOUSESPEED = 0x0070;
    private const uint SPI_SETMOUSESPEED = 0x0071;

    private const int SM_SWAPBUTTON = 23;

    private const uint SPIF_UPDATEINIFILE = 0x01;
    private const uint SPIF_SENDCHANGE = 0x02;
    private const uint SPIF_PERSIST = SPIF_UPDATEINIFILE | SPIF_SENDCHANGE;

    private int _baseMouseSpeed = 10;
    private bool _sniperActive;

    public int ReadMouseSpeed()
    {
        if (SystemParametersInfo(SPI_GETMOUSESPEED, 0, out int speed, 0) && speed is >= 1 and <= 20)
            return speed;
        return 10;
    }

    public void SetMouseSpeed(int speed, bool persist = true)
    {
        int clamped = Math.Clamp(speed, 1, 20);
        if (persist)
            _baseMouseSpeed = clamped;

        if (!_sniperActive || !persist)
        {
            SystemParametersInfo(SPI_SETMOUSESPEED, 0, new IntPtr(clamped), persist ? SPIF_PERSIST : SPIF_SENDCHANGE);
        }
    }

    public void EnterSniperMode(int sniperSpeed)
    {
        if (!_sniperActive)
            _baseMouseSpeed = ReadMouseSpeed();

        _sniperActive = true;
        int clamped = Math.Clamp(sniperSpeed, 1, 20);
        SystemParametersInfo(SPI_SETMOUSESPEED, 0, new IntPtr(clamped), SPIF_SENDCHANGE);
    }

    public void ExitSniperMode()
    {
        if (!_sniperActive)
            return;

        _sniperActive = false;
        SystemParametersInfo(SPI_SETMOUSESPEED, 0, new IntPtr(Math.Clamp(_baseMouseSpeed, 1, 20)), SPIF_SENDCHANGE);
    }

    public uint ReadDoubleClickTime()
    {
        uint time = GetDoubleClickTime();
        return Math.Clamp(time == 0 ? 500u : time, 100u, 900u);
    }

    public void SetDoubleClickTimeMs(uint ms)
    {
        SetDoubleClickTime(Math.Clamp(ms, 100u, 900u));
    }

    public bool ReadEnhancePointerPrecision()
    {
        int[] mouseParams = new int[3];
        if (SystemParametersInfo(SPI_GETMOUSE, 0, mouseParams, 0))
            return mouseParams[2] != 0;
        return true;
    }

    public void SetEnhancePointerPrecision(bool enabled)
    {
        int[] mouseParams = enabled ? new[] { 6, 10, 1 } : new[] { 0, 0, 0 };
        SystemParametersInfo(SPI_SETMOUSE, 0, mouseParams, SPIF_PERSIST);
    }

    public bool ReadSwapMouseButtons() => GetSystemMetrics(SM_SWAPBUTTON) != 0;

    public void SetSwapMouseButtons(bool swap)
    {
        SystemParametersInfo(SPI_SETMOUSEBUTTONSWAP, swap ? 1u : 0u, IntPtr.Zero, SPIF_PERSIST);
    }

    public (int lines, bool pageScroll) ReadScrollLines()
    {
        if (SystemParametersInfo(SPI_GETWHEELSCROLLLINES, 0, out uint lines, 0))
        {
            if (lines == uint.MaxValue)
                return (3, true);
            return (Math.Clamp((int)lines, 1, 20), false);
        }
        return (3, false);
    }

    public void SetScrollLines(int lines, bool pageScroll)
    {
        uint value = pageScroll ? uint.MaxValue : (uint)Math.Clamp(lines, 1, 20);
        SystemParametersInfo(SPI_SETWHEELSCROLLLINES, value, IntPtr.Zero, SPIF_PERSIST);
    }

    public int ReadScrollChars()
    {
        if (SystemParametersInfo(SPI_GETWHEELSCROLLCHARS, 0, out uint chars, 0))
            return Math.Clamp((int)chars, 1, 20);
        return 3;
    }

    public void SetScrollChars(int chars)
    {
        uint value = (uint)Math.Clamp(chars, 1, 20);
        SystemParametersInfo(SPI_SETWHEELSCROLLCHARS, value, IntPtr.Zero, SPIF_PERSIST);
    }

    public void Dispose()
    {
        ExitSniperMode();
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, out int pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, out uint pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, [In, Out] int[] pvParam, uint fWinIni);

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetDoubleClickTime(uint uInterval);
}
