using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;

namespace MouseCore.Services;

public delegate void MouseHookHandler(int message, int x, int y, uint mouseData, ref bool handled);

/// <summary>
/// Low-level global mouse hook via user32.dll.
/// Uses a zero-allocation callback fast-path on a dedicated message-loop thread
/// so 1000Hz+ gaming mice incur virtually 0% CPU and zero GC pressure in the background.
/// </summary>
public sealed class Win32HookService : IDisposable
{
    public const int WM_MOUSEMOVE = 0x0200;
    public const int WM_LBUTTONDOWN = 0x0201;
    public const int WM_LBUTTONUP = 0x0202;
    public const int WM_RBUTTONDOWN = 0x0204;
    public const int WM_RBUTTONUP = 0x0205;
    public const int WM_MBUTTONDOWN = 0x0207;
    public const int WM_MBUTTONUP = 0x0208;
    public const int WM_MOUSEWHEEL = 0x020A;
    public const int WM_XBUTTONDOWN = 0x020B;
    public const int WM_XBUTTONUP = 0x020C;
    public const int WM_MOUSEHWHEEL = 0x020E;

    public const ushort XBUTTON1 = 0x0001;
    public const ushort XBUTTON2 = 0x0002;

    private const int WH_MOUSE_LL = 14;
    private const uint LLMHF_INJECTED = 0x00000001;
    private const uint LLMHF_LOWER_IL_INJECTED = 0x00000002;

    private const uint WM_APP_START_HOOK = 0x8001;
    private const uint WM_APP_STOP_HOOK = 0x8002;
    private const uint WM_APP_QUIT = 0x8003;

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    private readonly LowLevelMouseProc _hookProc;
    private readonly Thread _hookThread;
    private readonly Thread _dispatchThread;
    private readonly BlockingCollection<Action> _actionQueue = new();
    private readonly ManualResetEventSlim _threadReady = new(false);

    private IntPtr _hookHandle;
    private uint _hookThreadId;
    private bool _disposed;

    public volatile bool TrackMouseMove;
    public event MouseHookHandler? MouseEvent;
    public event Action<bool>? HookStateChanged;

    public bool IsRunning => _hookHandle != IntPtr.Zero;
    public int LastWin32Error { get; private set; }

    public Win32HookService()
    {
        _hookProc = HookCallback;

        _dispatchThread = new Thread(DispatchLoop)
        {
            IsBackground = true,
            Name = "MouseControl Action Dispatcher",
            Priority = ThreadPriority.AboveNormal
        };
        _dispatchThread.Start();

        _hookThread = new Thread(HookMessageLoop)
        {
            IsBackground = true,
            Name = "MouseControl Hook Thread",
            Priority = ThreadPriority.Highest
        };
        _hookThread.Start();
        _threadReady.Wait();
    }

    public void EnqueueAction(Action action)
    {
        if (!_disposed && !_actionQueue.IsAddingCompleted)
        {
            try { _actionQueue.Add(action); }
            catch (InvalidOperationException) { }
        }
    }

    private void DispatchLoop()
    {
        foreach (var action in _actionQueue.GetConsumingEnumerable())
        {
            try
            {
                action();
            }
            catch
            {
            }
        }
    }

    private void HookMessageLoop()
    {
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
        _hookThreadId = GetCurrentThreadId();
        _threadReady.Set();

        int ret;
        while ((ret = GetMessage(out var msg, IntPtr.Zero, 0, 0)) != 0)
        {
            if (ret == -1)
                break;

            if (msg.hwnd == IntPtr.Zero)
            {
                switch (msg.message)
                {
                    case WM_APP_START_HOOK:
                        InstallHookOnThread();
                        continue;
                    case WM_APP_STOP_HOOK:
                        UninstallHookOnThread();
                        continue;
                    case WM_APP_QUIT:
                        UninstallHookOnThread();
                        PostQuitMessage(0);
                        continue;
                }
            }

            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }

        UninstallHookOnThread();
    }

    private void InstallHookOnThread()
    {
        if (_hookHandle != IntPtr.Zero)
            return;

        IntPtr hMod = GetModuleHandle(null);
        _hookHandle = SetWindowsHookEx(WH_MOUSE_LL, _hookProc, hMod, 0);
        LastWin32Error = _hookHandle == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
        HookStateChanged?.Invoke(_hookHandle != IntPtr.Zero);
    }

    private void UninstallHookOnThread()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
            HookStateChanged?.Invoke(false);
        }
    }

    private unsafe IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = unchecked((int)wParam.ToInt64());

            // Fast-path: skip 1000Hz+ WM_MOUSEMOVE completely when Live Tester isn't open.
            if (msg == WM_MOUSEMOVE && !TrackMouseMove)
                return CallNextHookEx(_hookHandle, nCode, wParam, lParam);

            MSLLHOOKSTRUCT* hookPtr = (MSLLHOOKSTRUCT*)lParam;
            bool isInjected = (hookPtr->flags & (LLMHF_INJECTED | LLMHF_LOWER_IL_INJECTED)) != 0
                              || hookPtr->dwExtraInfo == InputSimulator.MouseCoreTag;

            if (!isInjected)
            {
                var handler = MouseEvent;
                if (handler != null)
                {
                    bool handled = false;
                    handler(msg, hookPtr->pt.X, hookPtr->pt.Y, hookPtr->mouseData, ref handled);
                    if (handled)
                        return (IntPtr)1;
                }
            }
        }

        return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    public void Start()
    {
        if (_disposed || _hookThreadId == 0)
            return;
        PostThreadMessage(_hookThreadId, WM_APP_START_HOOK, IntPtr.Zero, IntPtr.Zero);
    }

    public void Stop()
    {
        if (_disposed || _hookThreadId == 0)
            return;
        PostThreadMessage(_hookThreadId, WM_APP_STOP_HOOK, IntPtr.Zero, IntPtr.Zero);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_hookThreadId != 0)
        {
            PostThreadMessage(_hookThreadId, WM_APP_QUIT, IntPtr.Zero, IntPtr.Zero);
            _hookThread.Join(TimeSpan.FromSeconds(2));
        }

        _actionQueue.CompleteAdding();
        _dispatchThread.Join(TimeSpan.FromSeconds(1));
        _actionQueue.Dispose();
        _threadReady.Dispose();
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostThreadMessage(uint idThread, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);
}
