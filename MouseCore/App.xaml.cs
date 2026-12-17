using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using MouseCore.Services;
using MouseCore.ViewModels;

namespace MouseCore;

public partial class App : Application
{
    private const string MutexName = @"Local\XinmengM1MouseControl_SingleInstance";
    private const string ShowEventName = @"Local\XinmengM1MouseControl_ShowWindow";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _showWaitHandle;
    private MainViewModel? _viewModel;
    private TrayService? _trayService;
    private MainWindow? _mainWindow;
    private bool _isExiting;

    private void OnStartup(object sender, StartupEventArgs e)
    {
        _instanceMutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            // Signal the already-running tray instance to show its window and exit immediately.
            try
            {
                using var existingEvent = EventWaitHandle.OpenExisting(ShowEventName);
                existingEvent.Set();
            }
            catch
            {
            }

            _instanceMutex.Dispose();
            _instanceMutex = null;
            Shutdown();
            return;
        }

        _showEvent = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, ShowEventName);
        _showWaitHandle = ThreadPool.RegisterWaitForSingleObject(
            _showEvent,
            (_, _) => Dispatcher.BeginInvoke(ShowMainWindow),
            state: null,
            millisecondsTimeOutInterval: -1,
            executeOnlyOnce: false);

        _viewModel = new MainViewModel();
        _trayService = new TrayService();
        _trayService.OpenRequested += () => Dispatcher.BeginInvoke(ShowMainWindow);
        _trayService.ToggleHookRequested += () => Dispatcher.BeginInvoke(() => _viewModel?.ToggleHook());
        _trayService.SwitchProfileRequested += name => Dispatcher.BeginInvoke(() => _viewModel?.SwitchProfileByName(name));
        _trayService.ExitRequested += () => Dispatcher.BeginInvoke(ExitApplication);

        _viewModel.ProfilesOrHookChanged += SyncTrayState;
        SyncTrayState();

        bool startInTray = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase))
                           || _viewModel.Settings.StartMinimized;

        if (startInTray)
            TrimMemory();
        else
            ShowMainWindow();
    }

    private void SyncTrayState()
    {
        if (_viewModel == null || _trayService == null)
            return;

        string activeName = _viewModel.CurrentProfile?.Name ?? "Default";
        _trayService.UpdateHookState(_viewModel.IsHookActive, activeName);
        _trayService.UpdateProfiles(_viewModel.Profiles.Select(p => p.Name), activeName);
    }

    private void ShowMainWindow()
    {
        if (_isExiting || _viewModel == null)
            return;

        if (_mainWindow == null)
        {
            _mainWindow = new MainWindow(_viewModel, ExitApplication);
            _mainWindow.Closed += OnMainWindowClosed;
            _mainWindow.Show();
        }
        else
        {
            if (!_mainWindow.IsVisible)
                _mainWindow.Show();
            if (_mainWindow.WindowState == WindowState.Minimized)
                _mainWindow.WindowState = WindowState.Normal;
            _mainWindow.Activate();
        }
    }

    private void OnMainWindowClosed(object? sender, EventArgs e)
    {
        if (_mainWindow != null)
        {
            _mainWindow.Closed -= OnMainWindowClosed;
            _mainWindow = null;
        }

        if (_isExiting || _viewModel == null || !_viewModel.Settings.MinimizeToTray)
        {
            ExitApplication();
            return;
        }

        // Release WPF visual tree memory so background idle footprint stays tiny.
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(TrimMemory));
    }

    public void ExitApplication()
    {
        if (_isExiting)
            return;
        _isExiting = true;

        if (_mainWindow != null)
        {
            _mainWindow.Closed -= OnMainWindowClosed;
            _mainWindow.Close();
            _mainWindow = null;
        }

        _showWaitHandle?.Unregister(null);
        _showWaitHandle = null;
        _showEvent?.Dispose();
        _showEvent = null;

        _trayService?.Dispose();
        _trayService = null;

        _viewModel?.Dispose();
        _viewModel = null;

        if (_instanceMutex != null)
        {
            try { _instanceMutex.ReleaseMutex(); } catch { }
            _instanceMutex.Dispose();
            _instanceMutex = null;
        }

        Shutdown();
    }

    private static void TrimMemory()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
            SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, new IntPtr(-1), new IntPtr(-1));
        }
        catch
        {
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);
}
