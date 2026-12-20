using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using MouseCore.Models;
using MouseCore.Services;

namespace MouseCore.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly Win32HookService _hookService;
    private readonly MouseSettingsService _settingsService;
    private readonly ProfileService _profileService;
    private readonly MacroEngine _macroEngine;
    private readonly XinmengHidService _hidService;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _autoSwitchTimer;

    private readonly SideButtonRuntimeState _side1State = new(MouseButtonId.SideButton1);
    private readonly SideButtonRuntimeState _side2State = new(MouseButtonId.SideButton2);
    private bool _leftDown;
    private bool _rightDown;
    private bool _leftComboSuppressed;
    private bool _rightComboSuppressed;
    private bool _threeButtonFired;
    private IntPtr _lastForegroundHwnd;
    private bool _isWindowOpen;

    private volatile ActiveConfigSnapshot _snapshot;
    private long _lastMoveUiTick;
    private bool _suppressApply;

    private int _selectedTabIndex;
    private ProfileData? _currentProfile;
    private MacroData? _selectedMacro;
    private MacroAction? _selectedMacroAction;
    private bool _isHookActive;
    private string _hookStatusText = "Starting hook...";
    private string _newProfileName = "";
    private string _renameProfileName = "";
    private string _doubleClickTestStatus = "Double-click here to test speed";
    private DateTime _lastTestClickUtc = DateTime.MinValue;
    private int _testClickCount;

    // Live Tester state
    private bool _testerLeftPressed;
    private bool _testerRightPressed;
    private bool _testerMiddlePressed;
    private bool _testerSide1Pressed;
    private bool _testerSide2Pressed;
    private bool _testerWheelUpActive;
    private bool _testerWheelDownActive;
    private int _cursorX;
    private int _cursorY;

    // Xinmeng M1 Hardware Sleep state
    private string _hardwareStatusText = "Click Refresh to read Xinmeng M1 hardware status";
    private string _hardwareSleepText = "2.4G: --  |  Bluetooth: --";
    private string _customSleepValue = "30";
    private string _customSleepUnit = "Minutes";
    private string _sleepActionMessage = "";
    private bool _isSleepBusy;

    public event Action? ProfilesOrHookChanged;

    public MainViewModel()
    {
        _dispatcher = Application.Current.Dispatcher;
        _hookService = new Win32HookService();
        _settingsService = new MouseSettingsService();
        _profileService = new ProfileService(_settingsService);
        _macroEngine = new MacroEngine();
        _hidService = new XinmengHidService();

        _snapshot = BuildSnapshot(_profileService.CurrentProfile);

        _hookService.MouseEvent += OnMouseEvent;
        _hookService.HookStateChanged += OnHookStateChanged;
        _profileService.ProfileSwitched += OnProfileSwitched;
        _macroEngine.MacroStatusChanged += _ =>
        {
            _dispatcher.BeginInvoke(() => OnPropertyChanged(nameof(SelectedMacroRunningText)));
        };

        Settings.PropertyChanged += OnAppSettingsPropertyChanged;
        AttachProfile(_profileService.CurrentProfile);
        _selectedMacro = Macros.FirstOrDefault();

        _autoSwitchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
        _autoSwitchTimer.Tick += OnAutoSwitchTick;
        UpdateAutoSwitchTimerState();

        if (Settings.HookEnabled)
            _hookService.Start();
        else
            UpdateHookStatusDisplay(false);
    }

    public AppSettings Settings => _profileService.Settings;
    public ObservableCollection<ProfileData> Profiles => _profileService.Profiles;
    public ObservableCollection<MacroData> Macros => _macroEngine.Macros;
    public ObservableCollection<HookLogEntry> HookLogs { get; } = new();

    public IReadOnlyList<ButtonActionType> PrimaryActionTypes { get; } =
        Enum.GetValues<ButtonActionType>().Where(t => t != ButtonActionType.None).ToArray();

    public IReadOnlyList<ButtonActionType> SecondaryActionTypes { get; } =
        Enum.GetValues<ButtonActionType>().Where(t => t != ButtonActionType.PassThrough).ToArray();

    public IReadOnlyList<ScrollChordMode> ScrollChordModes { get; } = Enum.GetValues<ScrollChordMode>();
    public IReadOnlyList<MacroExecutionMode> ExecutionModes { get; } = Enum.GetValues<MacroExecutionMode>();
    public IReadOnlyList<MacroActionKind> MacroActionKinds { get; } = Enum.GetValues<MacroActionKind>();

    public IReadOnlyList<string> KeyPresets { get; } = new[]
    {
        "Ctrl+C", "Ctrl+X", "Ctrl+V", "Ctrl+Z", "Ctrl+Y", "Ctrl+A", "Ctrl+S", "Ctrl+F",
        "Win+V", "Ctrl+T", "Ctrl+W", "Ctrl+Shift+T", "Ctrl+Tab", "Ctrl+Shift+Tab",
        "Alt+Tab", "Alt+Left", "Alt+Right", "Alt+F4", "Win+D", "Win+Shift+S",
        "Win+Left", "Win+Right", "Ctrl+Shift+Esc", "PrintScreen", "Enter", "Esc", "Space", "Delete", "F5"
    };

    public IReadOnlyList<string> MediaCommands { get; } = new[]
    {
        "Play/Pause", "Next Track", "Previous Track", "Stop", "Volume Up", "Volume Down", "Mute"
    };

    public IReadOnlyList<string> MouseCommands { get; } = new[]
    {
        "Left Click", "Right Click", "Middle Click", "Double Click", "Triple Click",
        "Back (X1)", "Forward (X2)", "Scroll Up", "Scroll Down", "Scroll Left", "Scroll Right"
    };

    public IReadOnlyList<string> RapidFireTargets { get; } = new[]
    {
        "Left Click", "Right Click", "Middle Click", "Space", "E", "F", "Enter"
    };

    public IReadOnlyList<string> SleepUnits { get; } = new[] { "Minutes", "Seconds" };

    public string HardwareStatusText
    {
        get => _hardwareStatusText;
        private set => SetProperty(ref _hardwareStatusText, value);
    }

    public string HardwareSleepText
    {
        get => _hardwareSleepText;
        private set => SetProperty(ref _hardwareSleepText, value);
    }

    public string CustomSleepValue
    {
        get => _customSleepValue;
        set => SetProperty(ref _customSleepValue, value ?? "");
    }

    public string CustomSleepUnit
    {
        get => _customSleepUnit;
        set => SetProperty(ref _customSleepUnit, value ?? "Minutes");
    }

    public string SleepActionMessage
    {
        get => _sleepActionMessage;
        private set => SetProperty(ref _sleepActionMessage, value);
    }

    public bool IsSleepBusy
    {
        get => _isSleepBusy;
        private set => SetProperty(ref _isSleepBusy, value);
    }

    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set
        {
            if (SetProperty(ref _selectedTabIndex, value))
            {
                UpdateHookTracking();
                if (value == 1 && _isWindowOpen)
                    _ = RefreshHardwareStatusAsync();
            }
        }
    }

    public bool IsWindowOpen
    {
        get => _isWindowOpen;
        set
        {
            if (_isWindowOpen == value)
                return;
            _isWindowOpen = value;
            if (!value)
                HookLogs.Clear();
            UpdateHookTracking();
        }
    }

    private void UpdateHookTracking()
    {
        _hookService.TrackMouseMove = _isWindowOpen && _selectedTabIndex == 4;
    }

    public ProfileData? CurrentProfile
    {
        get => _currentProfile;
        set
        {
            if (value == null || ReferenceEquals(_currentProfile, value))
                return;
            _profileService.SwitchProfile(value);
        }
    }

    public MacroData? SelectedMacro
    {
        get => _selectedMacro;
        set
        {
            if (_selectedMacro != null)
                _selectedMacro.PropertyChanged -= OnMacroChanged;
            SetProperty(ref _selectedMacro, value);
            if (_selectedMacro != null)
                _selectedMacro.PropertyChanged += OnMacroChanged;
            SelectedMacroAction = _selectedMacro?.Actions.FirstOrDefault();
            OnPropertyChanged(nameof(SelectedMacroRunningText));
        }
    }

    public MacroAction? SelectedMacroAction
    {
        get => _selectedMacroAction;
        set => SetProperty(ref _selectedMacroAction, value);
    }

    public bool IsHookActive
    {
        get => _isHookActive;
        private set => SetProperty(ref _isHookActive, value);
    }

    public string HookStatusText
    {
        get => _hookStatusText;
        private set => SetProperty(ref _hookStatusText, value);
    }

    public string NewProfileName
    {
        get => _newProfileName;
        set => SetProperty(ref _newProfileName, value);
    }

    public string RenameProfileName
    {
        get => _renameProfileName;
        set => SetProperty(ref _renameProfileName, value);
    }

    public string DoubleClickTestStatus
    {
        get => _doubleClickTestStatus;
        set => SetProperty(ref _doubleClickTestStatus, value);
    }

    public bool IsAdministrator => IsRunningAsAdministrator();
    public string AdminStatusText => IsAdministrator
        ? "Running as Administrator (works in all apps & elevated games)"
        : "Standard user mode (click 'Restart as Admin' if remaps don't fire inside admin games)";

    public string SelectedMacroRunningText =>
        SelectedMacro != null && _macroEngine.IsMacroRunning(SelectedMacro.Name)
            ? "Running..."
            : "Idle";

    // Live Tester properties
    public bool TesterLeftPressed { get => _testerLeftPressed; private set => SetProperty(ref _testerLeftPressed, value); }
    public bool TesterRightPressed { get => _testerRightPressed; private set => SetProperty(ref _testerRightPressed, value); }
    public bool TesterMiddlePressed { get => _testerMiddlePressed; private set => SetProperty(ref _testerMiddlePressed, value); }
    public bool TesterSide1Pressed { get => _testerSide1Pressed; private set => SetProperty(ref _testerSide1Pressed, value); }
    public bool TesterSide2Pressed { get => _testerSide2Pressed; private set => SetProperty(ref _testerSide2Pressed, value); }
    public bool TesterWheelUpActive { get => _testerWheelUpActive; private set => SetProperty(ref _testerWheelUpActive, value); }
    public bool TesterWheelDownActive { get => _testerWheelDownActive; private set => SetProperty(ref _testerWheelDownActive, value); }
    public int CursorX { get => _cursorX; private set => SetProperty(ref _cursorX, value); }
    public int CursorY { get => _cursorY; private set => SetProperty(ref _cursorY, value); }

    public void ToggleHook() => Settings.HookEnabled = !Settings.HookEnabled;

    public void SwitchProfileByName(string name)
    {
        var match = Profiles.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (match != null)
            CurrentProfile = match;
    }

    public void CycleNextProfile()
    {
        if (Profiles.Count <= 1 || CurrentProfile == null)
            return;
        int idx = Profiles.IndexOf(CurrentProfile);
        int next = (idx + 1) % Profiles.Count;
        CurrentProfile = Profiles[next];
    }

    public void CreateProfile()
    {
        string name = string.IsNullOrWhiteSpace(NewProfileName) ? "New Profile" : NewProfileName;
        _profileService.CreateProfile(name, _settingsService);
        NewProfileName = "";
        ProfilesOrHookChanged?.Invoke();
    }

    public void DuplicateCurrentProfile()
    {
        if (CurrentProfile == null)
            return;
        _profileService.DuplicateProfile(CurrentProfile);
        ProfilesOrHookChanged?.Invoke();
    }

    public void RenameCurrentProfile()
    {
        if (CurrentProfile == null || string.IsNullOrWhiteSpace(RenameProfileName))
            return;
        _profileService.RenameProfile(CurrentProfile, RenameProfileName);
        ProfilesOrHookChanged?.Invoke();
    }

    public void DeleteCurrentProfile()
    {
        if (CurrentProfile == null || Profiles.Count <= 1)
            return;
        _profileService.DeleteProfile(CurrentProfile);
        ProfilesOrHookChanged?.Invoke();
    }

    public void ExportCurrentProfile(string path)
    {
        if (CurrentProfile != null)
            _profileService.ExportProfile(CurrentProfile, path);
    }

    public bool ImportProfile(string path)
    {
        var p = _profileService.ImportProfile(path);
        if (p != null)
        {
            ProfilesOrHookChanged?.Invoke();
            return true;
        }
        return false;
    }

    public void ApplyCopyCutPastePreset()
    {
        if (CurrentProfile == null)
            return;

        ApplySideConfig(CurrentProfile.SideButton1, ProfileService.CreateDefaultSide1());
        ApplySideConfig(CurrentProfile.SideButton2, ProfileService.CreateDefaultSide2());
        CopyBinding(ProfileService.CreateDefaultThreeButtonCombo(), CurrentProfile.ThreeButtonCombo);
    }

    public void ResetCurrentButtonsToPassThrough()
    {
        if (CurrentProfile == null)
            return;

        ResetSideToPassThrough(CurrentProfile.SideButton1);
        ResetSideToPassThrough(CurrentProfile.SideButton2);
        CurrentProfile.ThreeButtonCombo.ActionType = ButtonActionType.None;
    }

    private static void ResetSideToPassThrough(SideButtonConfig target)
    {
        target.SingleClick.ActionType = ButtonActionType.PassThrough;
        target.DoubleClick.ActionType = ButtonActionType.None;
        target.LongPress.ActionType = ButtonActionType.None;
        target.ScrollChord = ScrollChordMode.None;
    }

    private static void ApplySideConfig(SideButtonConfig target, SideButtonConfig source)
    {
        CopyBinding(source.SingleClick, target.SingleClick);
        CopyBinding(source.DoubleClick, target.DoubleClick);
        CopyBinding(source.LongPress, target.LongPress);
        target.ScrollChord = source.ScrollChord;
        target.DoubleClickWindowMs = source.DoubleClickWindowMs;
        target.HoldThresholdMs = source.HoldThresholdMs;
    }

    private static void CopyBinding(ButtonBinding src, ButtonBinding dst)
    {
        dst.ActionType = src.ActionType;
        dst.KeyCombo = src.KeyCombo;
        dst.HoldWhilePressed = src.HoldWhilePressed;
        dst.MediaCommand = src.MediaCommand;
        dst.MouseCommand = src.MouseCommand;
        dst.SniperSpeed = src.SniperSpeed;
        dst.RapidFireIntervalMs = src.RapidFireIntervalMs;
        dst.RapidFireTarget = src.RapidFireTarget;
        dst.TextSnippet = src.TextSnippet;
        dst.AppPath = src.AppPath;
        dst.TargetProfileName = src.TargetProfileName;
        dst.MacroName = src.MacroName;
    }

    public void SyncFromWindows()
    {
        if (CurrentProfile == null)
            return;

        _suppressApply = true;
        try
        {
            CurrentProfile.Pointer.MouseSpeed = _settingsService.ReadMouseSpeed();
            CurrentProfile.Pointer.DoubleClickTime = _settingsService.ReadDoubleClickTime();
            CurrentProfile.Pointer.EnhancePointerPrecision = _settingsService.ReadEnhancePointerPrecision();
            CurrentProfile.Pointer.SwapPrimaryButtons = _settingsService.ReadSwapMouseButtons();

            var (lines, page) = _settingsService.ReadScrollLines();
            CurrentProfile.Scroll.VerticalLines = lines;
            CurrentProfile.Scroll.PageScroll = page;
            CurrentProfile.Scroll.HorizontalChars = _settingsService.ReadScrollChars();
        }
        finally
        {
            _suppressApply = false;
        }
        _profileService.SaveProfiles();
        RefreshSnapshot();
    }

    public void ResetScrollAndPointerDefaults()
    {
        if (CurrentProfile == null)
            return;

        CurrentProfile.Pointer.MouseSpeed = 10;
        CurrentProfile.Pointer.DoubleClickTime = 500;
        CurrentProfile.Pointer.EnhancePointerPrecision = true;
        CurrentProfile.Pointer.SwapPrimaryButtons = false;
        CurrentProfile.Scroll.VerticalLines = 3;
        CurrentProfile.Scroll.HorizontalChars = 3;
        CurrentProfile.Scroll.PageScroll = false;
        CurrentProfile.Scroll.NaturalScroll = false;
        CurrentProfile.Scroll.ReverseHorizontalScroll = false;
        CurrentProfile.Scroll.ShiftHorizontalScroll = true;
        CurrentProfile.Scroll.ScrollMultiplier = 1.0;
    }

    public void HandleDoubleClickTestPadClick()
    {
        var now = DateTime.UtcNow;
        uint limitMs = CurrentProfile?.Pointer.DoubleClickTime ?? 500;
        double elapsed = (now - _lastTestClickUtc).TotalMilliseconds;

        if (elapsed <= limitMs)
        {
            _testClickCount++;
            DoubleClickTestStatus = $"Double-click detected! ({elapsed:0} ms <= {limitMs} ms) [#{_testClickCount}]";
        }
        else
        {
            DoubleClickTestStatus = $"Single click — click again within {limitMs} ms";
        }

        _lastTestClickUtc = now;
    }

    public void CreateMacro()
    {
        var macro = _macroEngine.CreateMacro();
        SelectedMacro = macro;
    }

    public void DeleteSelectedMacro()
    {
        if (SelectedMacro == null)
            return;
        var toDelete = SelectedMacro;
        _macroEngine.DeleteMacro(toDelete);
        SelectedMacro = Macros.FirstOrDefault();
    }

    public void AddMacroStep(MacroActionKind kind)
    {
        if (SelectedMacro == null)
            return;

        var step = new MacroAction
        {
            Kind = kind,
            KeyCombo = kind switch
            {
                MacroActionKind.Keyboard => "Ctrl+C",
                MacroActionKind.Mouse => "Left Click",
                MacroActionKind.Text => "Hello!",
                _ => ""
            },
            DelayMs = kind == MacroActionKind.Delay ? 100 : 50
        };
        step.PropertyChanged += OnMacroStepChanged;
        SelectedMacro.Actions.Add(step);
        SelectedMacroAction = step;
        _macroEngine.SaveMacros();
    }

    public void RemoveMacroStep(MacroAction? step)
    {
        if (SelectedMacro == null || step == null)
            return;
        step.PropertyChanged -= OnMacroStepChanged;
        SelectedMacro.Actions.Remove(step);
        SelectedMacroAction = SelectedMacro.Actions.FirstOrDefault();
        _macroEngine.SaveMacros();
    }

    public void MoveMacroStep(MacroAction? step, int delta)
    {
        if (SelectedMacro == null || step == null)
            return;
        int idx = SelectedMacro.Actions.IndexOf(step);
        int target = idx + delta;
        if (idx < 0 || target < 0 || target >= SelectedMacro.Actions.Count)
            return;
        SelectedMacro.Actions.Move(idx, target);
        SelectedMacroAction = step;
        _macroEngine.SaveMacros();
    }

    public void SaveMacros() => _macroEngine.SaveMacros();

    public void TestRunSelectedMacro()
    {
        if (SelectedMacro == null)
            return;
        if (_macroEngine.IsMacroRunning(SelectedMacro.Name))
            _macroEngine.StopMacro(SelectedMacro.Name);
        else
            _macroEngine.RunMacroOnce(SelectedMacro);
    }

    public void ClearHookLogs() => HookLogs.Clear();

    public async System.Threading.Tasks.Task RefreshHardwareStatusAsync()
    {
        if (IsSleepBusy)
            return;

        IsSleepBusy = true;
        SleepActionMessage = "Reading Xinmeng M1 hardware status...";
        try
        {
            var status = await _hidService.ReadStatusAsync();
            ApplyHardwareStatusToUi(status);
            SleepActionMessage = status.Connected ? "" : status.Message;
        }
        catch (Exception ex)
        {
            HardwareStatusText = "Xinmeng M1 not detected or sleeping";
            SleepActionMessage = ex.Message;
        }
        finally
        {
            IsSleepBusy = false;
        }
    }

    public async System.Threading.Tasks.Task ApplySleepTimeoutSecondsAsync(int seconds)
    {
        if (IsSleepBusy)
            return;

        int clamped = Math.Clamp(seconds, 0, 65535);
        IsSleepBusy = true;
        SleepActionMessage = $"Writing {XinmengHidService.FormatDuration(clamped)} to mouse flash...";

        try
        {
            var status = await _hidService.SetSleepTimeoutAsync(clamped);
            Settings.PreferredSleepSeconds = clamped;
            ApplyHardwareStatusToUi(status);
            SyncCustomSleepInputs(clamped);
            SleepActionMessage = status.Message;
        }
        catch (Exception ex)
        {
            SleepActionMessage = ex.Message;
        }
        finally
        {
            IsSleepBusy = false;
        }
    }

    public async System.Threading.Tasks.Task ApplyCustomSleepAsync()
    {
        if (!int.TryParse(CustomSleepValue.Trim(), out int val) || val < 0)
        {
            SleepActionMessage = "Enter a valid non-negative whole number (0 = Never sleep).";
            return;
        }

        int seconds = CustomSleepUnit.Equals("Minutes", StringComparison.OrdinalIgnoreCase)
            ? val * 60
            : val;

        if (seconds > 65535)
        {
            SleepActionMessage = "Maximum supported hardware timer is 1092 minutes (65535 seconds).";
            return;
        }

        await ApplySleepTimeoutSecondsAsync(seconds);
    }

    private void ApplyHardwareStatusToUi(XinmengHardwareStatus status)
    {
        if (!status.Connected)
        {
            HardwareStatusText = "Not detected (wake mouse or connect via Bluetooth / 2.4G / USB)";
            HardwareSleepText = "2.4G: --  |  Bluetooth: --";
            return;
        }

        string bat = status.BatteryPercent.HasValue ? $" • Battery: {status.BatteryPercent}%" : "";
        string fw = !string.IsNullOrEmpty(status.FirmwareVersion) ? $" • FW {status.FirmwareVersion}" : "";
        HardwareStatusText = $"Connected via {status.TransportLabel}{bat}{fw}";
        HardwareSleepText = $"2.4G: {XinmengHidService.FormatDuration(status.Sleep24gSeconds)}  |  Bluetooth: {XinmengHidService.FormatDuration(status.SleepBtSeconds)}";
    }

    private void SyncCustomSleepInputs(int seconds)
    {
        if (seconds > 0 && seconds % 60 == 0)
        {
            CustomSleepValue = (seconds / 60).ToString();
            CustomSleepUnit = "Minutes";
        }
        else
        {
            CustomSleepValue = seconds.ToString();
            CustomSleepUnit = "Seconds";
        }
    }

    public bool RestartAsAdministrator()
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
            return false;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true,
                Verb = "runas"
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void OnProfileSwitched(ProfileData profile)
    {
        _side1State.Reset();
        _side2State.Reset();
        ResetComboState();
        _macroEngine.StopAll();
        _settingsService.ExitSniperMode();
        AttachProfile(profile);
        ProfilesOrHookChanged?.Invoke();
    }

    private void AttachProfile(ProfileData? profile)
    {
        DetachProfile(_currentProfile);

        _currentProfile = profile;
        if (_currentProfile != null)
        {
            RenameProfileName = _currentProfile.Name;
            _currentProfile.PropertyChanged += OnProfilePropertyChanged;
            HookSideEvents(_currentProfile.SideButton1, attach: true);
            HookSideEvents(_currentProfile.SideButton2, attach: true);
            _currentProfile.ThreeButtonCombo.PropertyChanged += OnSideBindingPropertyChanged;
            _currentProfile.Scroll.PropertyChanged += OnScrollPropertyChanged;
            _currentProfile.Pointer.PropertyChanged += OnPointerPropertyChanged;

            ApplyPointerAndScrollSettings(_currentProfile);
        }

        OnPropertyChanged(nameof(CurrentProfile));
        RefreshSnapshot();
    }

    private void DetachProfile(ProfileData? profile)
    {
        if (profile == null)
            return;
        profile.PropertyChanged -= OnProfilePropertyChanged;
        HookSideEvents(profile.SideButton1, attach: false);
        HookSideEvents(profile.SideButton2, attach: false);
        profile.ThreeButtonCombo.PropertyChanged -= OnSideBindingPropertyChanged;
        profile.Scroll.PropertyChanged -= OnScrollPropertyChanged;
        profile.Pointer.PropertyChanged -= OnPointerPropertyChanged;
    }

    private void HookSideEvents(SideButtonConfig side, bool attach)
    {
        if (attach)
        {
            side.PropertyChanged += OnSidePropertyChanged;
            side.SingleClick.PropertyChanged += OnSideBindingPropertyChanged;
            side.DoubleClick.PropertyChanged += OnSideBindingPropertyChanged;
            side.LongPress.PropertyChanged += OnSideBindingPropertyChanged;
        }
        else
        {
            side.PropertyChanged -= OnSidePropertyChanged;
            side.SingleClick.PropertyChanged -= OnSideBindingPropertyChanged;
            side.DoubleClick.PropertyChanged -= OnSideBindingPropertyChanged;
            side.LongPress.PropertyChanged -= OnSideBindingPropertyChanged;
        }
    }

    private void OnProfilePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProfileData.AssociatedProcess))
            UpdateAutoSwitchTimerState();
        _profileService.SaveProfiles();
        RefreshSnapshot();
    }

    private void OnSidePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        _profileService.SaveProfiles();
        RefreshSnapshot();
    }

    private void OnSideBindingPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        CurrentProfile?.SideButton1.NotifySummaryChanged();
        CurrentProfile?.SideButton2.NotifySummaryChanged();
        _profileService.SaveProfiles();
        RefreshSnapshot();
    }

    private void OnScrollPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_suppressApply && CurrentProfile != null)
        {
            _settingsService.SetScrollLines(CurrentProfile.Scroll.VerticalLines, CurrentProfile.Scroll.PageScroll);
            _settingsService.SetScrollChars(CurrentProfile.Scroll.HorizontalChars);
        }
        _profileService.SaveProfiles();
        RefreshSnapshot();
    }

    private void OnPointerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_suppressApply && CurrentProfile != null)
        {
            _settingsService.SetMouseSpeed(CurrentProfile.Pointer.MouseSpeed);
            _settingsService.SetDoubleClickTimeMs(CurrentProfile.Pointer.DoubleClickTime);
            _settingsService.SetEnhancePointerPrecision(CurrentProfile.Pointer.EnhancePointerPrecision);
            _settingsService.SetSwapMouseButtons(CurrentProfile.Pointer.SwapPrimaryButtons);
        }
        _profileService.SaveProfiles();
    }

    private void OnMacroChanged(object? sender, PropertyChangedEventArgs e) => _macroEngine.SaveMacros();
    private void OnMacroStepChanged(object? sender, PropertyChangedEventArgs e) => _macroEngine.SaveMacros();

    private void OnAppSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSettings.HookEnabled))
        {
            if (Settings.HookEnabled)
                _hookService.Start();
            else
            {
                _side1State.Reset();
                _side2State.Reset();
                ResetComboState();
                _macroEngine.StopAll();
                _settingsService.ExitSniperMode();
                _hookService.Stop();
            }
        }
        else if (e.PropertyName == nameof(AppSettings.StartWithWindows))
        {
            _profileService.SetStartWithWindows(Settings.StartWithWindows);
        }
        else if (e.PropertyName == nameof(AppSettings.AutoSwitchProfiles))
        {
            UpdateAutoSwitchTimerState();
        }

        _profileService.SaveSettings();
    }

    private void ApplyPointerAndScrollSettings(ProfileData profile)
    {
        _settingsService.SetMouseSpeed(profile.Pointer.MouseSpeed);
        _settingsService.SetDoubleClickTimeMs(profile.Pointer.DoubleClickTime);
        _settingsService.SetEnhancePointerPrecision(profile.Pointer.EnhancePointerPrecision);
        _settingsService.SetSwapMouseButtons(profile.Pointer.SwapPrimaryButtons);
        _settingsService.SetScrollLines(profile.Scroll.VerticalLines, profile.Scroll.PageScroll);
        _settingsService.SetScrollChars(profile.Scroll.HorizontalChars);
    }

    private void UpdateAutoSwitchTimerState()
    {
        bool shouldRun = Settings.AutoSwitchProfiles && Profiles.Any(p => !string.IsNullOrWhiteSpace(p.AssociatedProcess));
        if (shouldRun && !_autoSwitchTimer.IsEnabled)
            _autoSwitchTimer.Start();
        else if (!shouldRun && _autoSwitchTimer.IsEnabled)
            _autoSwitchTimer.Stop();
    }

    private void OnAutoSwitchTick(object? sender, EventArgs e)
    {
        if (!Settings.AutoSwitchProfiles)
            return;

        IntPtr hwnd = _profileService.GetForegroundWindowHandle();
        if (hwnd == IntPtr.Zero || hwnd == _lastForegroundHwnd)
            return;
        _lastForegroundHwnd = hwnd;

        string? fgProcess = _profileService.GetProcessNameFromWindow(hwnd);
        if (string.IsNullOrWhiteSpace(fgProcess))
            return;

        var matched = Profiles.FirstOrDefault(p =>
            !string.IsNullOrWhiteSpace(p.AssociatedProcess) &&
            NormalizeExeName(p.AssociatedProcess).Equals(fgProcess, StringComparison.OrdinalIgnoreCase));

        if (matched != null && !ReferenceEquals(matched, CurrentProfile))
            _profileService.SwitchProfile(matched);
    }

    private static string NormalizeExeName(string name)
    {
        string trimmed = name.Trim();
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? trimmed[..^4] : trimmed;
    }

    private void OnHookStateChanged(bool running)
    {
        _dispatcher.BeginInvoke(() =>
        {
            UpdateHookStatusDisplay(running);
            ProfilesOrHookChanged?.Invoke();
        });
    }

    private void UpdateHookStatusDisplay(bool running)
    {
        IsHookActive = running;
        HookStatusText = running
            ? "Hook Active"
            : (Settings.HookEnabled ? $"Hook Failed (Win32 Err {_hookService.LastWin32Error})" : "Hook Paused");
    }

    private void RefreshSnapshot()
    {
        _snapshot = BuildSnapshot(CurrentProfile);
    }

    private static ActiveConfigSnapshot BuildSnapshot(ProfileData? profile)
    {
        if (profile == null)
        {
            return new ActiveConfigSnapshot(
                new SideButtonConfig(),
                new SideButtonConfig(),
                new ButtonBinding { ActionType = ButtonActionType.None },
                NaturalScroll: false,
                ReverseHorizontalScroll: false,
                ShiftHorizontalScroll: true,
                ScrollMultiplier: 1.0);
        }

        return new ActiveConfigSnapshot(
            profile.SideButton1.Clone(),
            profile.SideButton2.Clone(),
            profile.ThreeButtonCombo.Clone(),
            profile.Scroll.NaturalScroll,
            profile.Scroll.ReverseHorizontalScroll,
            profile.Scroll.ShiftHorizontalScroll,
            profile.Scroll.ScrollMultiplier);
    }

    private void OnMouseEvent(int msg, int x, int y, uint mouseData, ref bool handled)
    {
        var snap = _snapshot;

        switch (msg)
        {
            case Win32HookService.WM_MOUSEMOVE:
                if (_isWindowOpen && SelectedTabIndex == 4)
                {
                    long now = Environment.TickCount64;
                    if (now - _lastMoveUiTick >= 35)
                    {
                        _lastMoveUiTick = now;
                        int cx = x, cy = y;
                        _dispatcher.BeginInvoke(() =>
                        {
                            CursorX = cx;
                            CursorY = cy;
                        });
                    }
                }
                return;

            case Win32HookService.WM_LBUTTONDOWN:
                _leftDown = true;
                if (TryTriggerThreeButtonCombo(snap, MouseButtonId.SideButton1, ref handled, out string lResult))
                {
                    _leftComboSuppressed = true;
                    UpdateTesterButton("Left", true, "3-Btn Combo (Left)", lResult, x, y);
                }
                else
                {
                    UpdateTesterButton("Left", true, "Left Down", "Pass-through", x, y);
                }
                return;
            case Win32HookService.WM_LBUTTONUP:
                _leftDown = false;
                if (_leftComboSuppressed)
                {
                    _leftComboSuppressed = false;
                    handled = true;
                    UpdateTesterButton("Left", false, "3-Btn Combo Release", "Suppressed", x, y);
                }
                else
                {
                    UpdateTesterButton("Left", false, "Left Up", "Pass-through", x, y);
                }
                CheckResetThreeButtonFired();
                return;

            case Win32HookService.WM_RBUTTONDOWN:
                _rightDown = true;
                if (TryTriggerThreeButtonCombo(snap, MouseButtonId.SideButton1, ref handled, out string rResult))
                {
                    _rightComboSuppressed = true;
                    UpdateTesterButton("Right", true, "3-Btn Combo (Right)", rResult, x, y);
                }
                else
                {
                    UpdateTesterButton("Right", true, "Right Down", "Pass-through", x, y);
                }
                return;
            case Win32HookService.WM_RBUTTONUP:
                _rightDown = false;
                if (_rightComboSuppressed)
                {
                    _rightComboSuppressed = false;
                    handled = true;
                    UpdateTesterButton("Right", false, "3-Btn Combo Release", "Suppressed", x, y);
                }
                else
                {
                    UpdateTesterButton("Right", false, "Right Up", "Pass-through", x, y);
                }
                CheckResetThreeButtonFired();
                return;

            case Win32HookService.WM_MBUTTONDOWN:
                UpdateTesterButton("Middle", true, "Middle Down", "Pass-through", x, y);
                return;
            case Win32HookService.WM_MBUTTONUP:
                UpdateTesterButton("Middle", false, "Middle Up", "Pass-through", x, y);
                return;

            case Win32HookService.WM_XBUTTONDOWN:
            {
                ushort xButton = unchecked((ushort)((mouseData >> 16) & 0xFFFF));
                if (xButton == Win32HookService.XBUTTON1)
                    HandleSideButton(_side1State, snap.Side1, snap.ThreeButtonCombo, isDown: true, "Side1", x, y, ref handled);
                else if (xButton == Win32HookService.XBUTTON2)
                    HandleSideButton(_side2State, snap.Side2, null, isDown: true, "Side2", x, y, ref handled);
                return;
            }

            case Win32HookService.WM_XBUTTONUP:
            {
                ushort xButton = unchecked((ushort)((mouseData >> 16) & 0xFFFF));
                if (xButton == Win32HookService.XBUTTON1)
                {
                    HandleSideButton(_side1State, snap.Side1, snap.ThreeButtonCombo, isDown: false, "Side1", x, y, ref handled);
                    CheckResetThreeButtonFired();
                }
                else if (xButton == Win32HookService.XBUTTON2)
                    HandleSideButton(_side2State, snap.Side2, null, isDown: false, "Side2", x, y, ref handled);
                return;
            }

            case Win32HookService.WM_MOUSEWHEEL:
                ProcessWheel(vertical: true, unchecked((short)((mouseData >> 16) & 0xFFFF)), snap, ref handled);
                return;

            case Win32HookService.WM_MOUSEHWHEEL:
                ProcessWheel(vertical: false, unchecked((short)((mouseData >> 16) & 0xFFFF)), snap, ref handled);
                return;
        }
    }

    private void HandleSideButton(
        SideButtonRuntimeState state,
        SideButtonConfig cfg,
        ButtonBinding? threeButtonCombo,
        bool isDown,
        string testerKey,
        int x,
        int y,
        ref bool handled)
    {
        string resultText = "Pass-through";
        bool hasDouble = cfg.DoubleClick.ActionType != ButtonActionType.None;
        bool hasLong = cfg.LongPress.ActionType != ButtonActionType.None;
        bool hasChord = cfg.ScrollChord != ScrollChordMode.None;
        bool threeComboReady = state.ButtonId == MouseButtonId.SideButton1
                               && threeButtonCombo != null
                               && threeButtonCombo.ActionType != ButtonActionType.None
                               && _leftDown && _rightDown;

        lock (state.Sync)
        {
            if (isDown)
            {
                if (threeComboReady && !_threeButtonFired)
                {
                    _threeButtonFired = true;
                    state.Suppressed = true;
                    state.IsDown = true;
                    state.ChordUsed = true;
                    state.WaitingSecondUp = false;
                    state.LongPressTriggered = false;
                    state.CancelSingleClickTimer();
                    state.CancelLongPressTimer();
                    state.SequenceId++;
                    handled = true;
                    resultText = $"3-Btn Combo: {threeButtonCombo!.Summary}";
                    DispatchBinding(MouseButtonId.SideButton1, threeButtonCombo, isDown: true, isTapOnly: true);
                }
                else if (cfg.SingleClick.ActionType == ButtonActionType.PassThrough && !hasDouble && !hasLong && !hasChord)
                {
                    state.Suppressed = false;
                    state.IsDown = false;
                    handled = false;
                }
                else
                {
                    state.Suppressed = true;
                    state.IsDown = true;
                    state.ChordUsed = false;
                    handled = true;

                    if (state.SingleClickTimer != null)
                    {
                        state.CancelSingleClickTimer();
                        state.SequenceId++;
                        state.WaitingSecondUp = true;

                        var dbl = cfg.DoubleClick.Clone();
                        state.ActiveHeldBinding = dbl;
                        resultText = $"2x: {dbl.Summary}";
                        DispatchBinding(state.ButtonId, dbl, isDown: true, isTapOnly: false);
                    }
                    else
                    {
                        state.WaitingSecondUp = false;
                        state.LongPressTriggered = false;
                        int seq = ++state.SequenceId;

                        if (!hasDouble && !hasLong && !hasChord)
                        {
                            var single = cfg.SingleClick.Clone();
                            state.ActiveHeldBinding = single;
                            resultText = $"1x: {single.Summary}";
                            DispatchBinding(state.ButtonId, single, isDown: true, isTapOnly: false);
                        }
                        else
                        {
                            resultText = "Pending (1x / 2x / Hold)";
                            if (hasLong)
                            {
                                var longBinding = cfg.LongPress.Clone();
                                state.LongPressTimer = new Timer(_ =>
                                {
                                    bool fire = false;
                                    lock (state.Sync)
                                    {
                                        if (state.SequenceId == seq && state.IsDown && !state.ChordUsed)
                                        {
                                            state.LongPressTriggered = true;
                                            state.ActiveHeldBinding = longBinding;
                                            state.LongPressTimer?.Dispose();
                                            state.LongPressTimer = null;
                                            fire = true;
                                        }
                                    }
                                    if (fire)
                                    {
                                        DispatchBinding(state.ButtonId, longBinding, isDown: true, isTapOnly: false);
                                        LogAsync($"{state.ButtonId} Hold", "Long Press", $"Hold: {longBinding.Summary}");
                                    }
                                }, null, cfg.HoldThresholdMs, Timeout.Infinite);
                            }
                        }
                    }
                }
            }
            else
            {
                state.IsDown = false;
                state.CancelLongPressTimer();

                if (!state.Suppressed)
                {
                    handled = false;
                }
                else
                {
                    handled = true;

                    if (state.WaitingSecondUp)
                    {
                        state.WaitingSecondUp = false;
                        state.Suppressed = false;
                        state.SequenceId++;
                        if (state.ActiveHeldBinding != null)
                        {
                            var held = state.ActiveHeldBinding;
                            state.ActiveHeldBinding = null;
                            resultText = $"2x Release ({held.Summary})";
                            DispatchBinding(state.ButtonId, held, isDown: false, isTapOnly: false);
                        }
                    }
                    else if (state.ChordUsed)
                    {
                        state.ChordUsed = false;
                        state.Suppressed = false;
                        state.SequenceId++;
                        state.ActiveHeldBinding = null;
                        resultText = "Scroll Chord Complete";
                    }
                    else if (state.LongPressTriggered)
                    {
                        state.LongPressTriggered = false;
                        state.Suppressed = false;
                        state.SequenceId++;
                        if (state.ActiveHeldBinding != null)
                        {
                            var held = state.ActiveHeldBinding;
                            state.ActiveHeldBinding = null;
                            resultText = $"Hold Release ({held.Summary})";
                            DispatchBinding(state.ButtonId, held, isDown: false, isTapOnly: false);
                        }
                    }
                    else if (state.ActiveHeldBinding != null)
                    {
                        var held = state.ActiveHeldBinding;
                        state.ActiveHeldBinding = null;
                        state.Suppressed = false;
                        resultText = $"Release ({held.Summary})";
                        DispatchBinding(state.ButtonId, held, isDown: false, isTapOnly: false);
                    }
                    else
                    {
                        var single = cfg.SingleClick.Clone();
                        if (hasDouble)
                        {
                            int seq = ++state.SequenceId;
                            resultText = $"Wait {cfg.DoubleClickWindowMs}ms for 2x";
                            state.SingleClickTimer = new Timer(_ =>
                            {
                                bool fire = false;
                                lock (state.Sync)
                                {
                                    if (state.SequenceId == seq)
                                    {
                                        state.SingleClickTimer?.Dispose();
                                        state.SingleClickTimer = null;
                                        state.Suppressed = false;
                                        fire = true;
                                    }
                                }
                                if (fire)
                                {
                                    DispatchBinding(state.ButtonId, single, isDown: true, isTapOnly: true);
                                    LogAsync($"{state.ButtonId} 1x", "Single Click", $"1x: {single.Summary}");
                                }
                            }, null, cfg.DoubleClickWindowMs, Timeout.Infinite);
                        }
                        else
                        {
                            state.Suppressed = false;
                            resultText = $"1x: {single.Summary}";
                            DispatchBinding(state.ButtonId, single, isDown: true, isTapOnly: true);
                        }
                    }
                }
            }
        }

        UpdateTesterButton(testerKey, isDown, $"{state.ButtonId} {(isDown ? "Down" : "Up")}", resultText, x, y);
    }

    private bool TryTriggerThreeButtonCombo(
        ActiveConfigSnapshot snap,
        MouseButtonId sideId,
        ref bool handled,
        out string result)
    {
        result = "";
        if (snap.ThreeButtonCombo.ActionType == ButtonActionType.None)
            return false;

        lock (_side1State.Sync)
        {
            if (!_side1State.IsDown || !_leftDown || !_rightDown || _threeButtonFired)
                return false;

            _threeButtonFired = true;
            _side1State.ChordUsed = true;
            _side1State.SequenceId++;
            _side1State.CancelSingleClickTimer();
            _side1State.CancelLongPressTimer();

            if (_side1State.ActiveHeldBinding != null)
            {
                var held = _side1State.ActiveHeldBinding;
                _side1State.ActiveHeldBinding = null;
                DispatchBinding(sideId, held, isDown: false, isTapOnly: false);
            }
        }

        handled = true;
        result = $"3-Btn Combo: {snap.ThreeButtonCombo.Summary}";
        DispatchBinding(sideId, snap.ThreeButtonCombo, isDown: true, isTapOnly: true);
        return true;
    }

    private void CheckResetThreeButtonFired()
    {
        if (!_leftDown && !_rightDown && !_side1State.IsDown)
            _threeButtonFired = false;
    }

    private void ResetComboState()
    {
        _leftDown = false;
        _rightDown = false;
        _leftComboSuppressed = false;
        _rightComboSuppressed = false;
        _threeButtonFired = false;
    }

    private void DispatchBinding(MouseButtonId buttonId, ButtonBinding binding, bool isDown, bool isTapOnly)
    {
        switch (binding.ActionType)
        {
            case ButtonActionType.None:
            case ButtonActionType.Disabled:
                break;

            case ButtonActionType.PassThrough:
                if (isTapOnly && isDown)
                {
                    string btn = buttonId == MouseButtonId.SideButton1 ? "Back (X1)" : "Forward (X2)";
                    _hookService.EnqueueAction(() =>
                    {
                        InputSimulator.SendMouseAction(btn, isDown: true);
                        InputSimulator.SendMouseAction(btn, isDown: false);
                    });
                }
                break;

            case ButtonActionType.KeyCombo:
                string combo = binding.KeyCombo;
                bool hold = binding.HoldWhilePressed && !isTapOnly;
                _hookService.EnqueueAction(() =>
                {
                    if (hold)
                        InputSimulator.SendKeyComboState(combo, isDown);
                    else if (isDown)
                        InputSimulator.SendKeyCombo(combo);
                });
                break;

            case ButtonActionType.MediaControl:
                if (isDown)
                {
                    string media = binding.MediaCommand;
                    _hookService.EnqueueAction(() => InputSimulator.SendMediaCommand(media));
                }
                break;

            case ButtonActionType.MouseAction:
                string mouseCmd = binding.MouseCommand;
                _hookService.EnqueueAction(() =>
                {
                    if (isTapOnly)
                        InputSimulator.SendMouseClick(mouseCmd);
                    else
                        InputSimulator.SendMouseAction(mouseCmd, isDown);
                });
                break;

            case ButtonActionType.SniperMode:
                int sniperSpeed = binding.SniperSpeed;
                _hookService.EnqueueAction(() =>
                {
                    if (isDown) _settingsService.EnterSniperMode(sniperSpeed);
                    else _settingsService.ExitSniperMode();
                });
                break;

            case ButtonActionType.RapidFire:
                string key = buttonId.ToString();
                string target = binding.RapidFireTarget;
                int interval = binding.RapidFireIntervalMs;
                _hookService.EnqueueAction(() =>
                {
                    if (isDown) _macroEngine.StartRapidFire(key, target, interval);
                    else _macroEngine.StopRapidFire(key);
                });
                break;

            case ButtonActionType.TextSnippet:
                if (isDown)
                {
                    string text = binding.TextSnippet;
                    _hookService.EnqueueAction(() => InputSimulator.SendUnicodeText(text));
                }
                break;

            case ButtonActionType.LaunchApp:
                if (isDown)
                {
                    string appPath = binding.AppPath;
                    _hookService.EnqueueAction(() => InputSimulator.LaunchApplication(appPath));
                }
                break;

            case ButtonActionType.SwitchProfile:
                if (isDown)
                {
                    string targetProfile = binding.TargetProfileName;
                    _dispatcher.BeginInvoke(() =>
                    {
                        if (string.IsNullOrWhiteSpace(targetProfile))
                            CycleNextProfile();
                        else
                            SwitchProfileByName(targetProfile);
                    });
                }
                break;

            case ButtonActionType.Macro:
                string macroName = binding.MacroName;
                _hookService.EnqueueAction(() => _macroEngine.TriggerMacro(macroName, isDown));
                break;
        }
    }

    private void ProcessWheel(bool vertical, short rawDelta, ActiveConfigSnapshot snap, ref bool handled)
    {
        if (rawDelta == 0)
            return;

        // 1. Check active side button scroll chords first
        if (vertical && (TryConsumeChord(_side1State, snap.Side1, rawDelta, ref handled, out string chordResult)
                         || TryConsumeChord(_side2State, snap.Side2, rawDelta, ref handled, out chordResult)))
        {
            LogAsync(rawDelta > 0 ? "Chord Wheel Up" : "Chord Wheel Down", $"Delta {rawDelta}", chordResult);
            return;
        }

        // 2. Shift + Vertical Wheel => Horizontal Scroll
        bool targetVertical = vertical;
        if (vertical && snap.ShiftHorizontalScroll && InputSimulator.IsShiftPressed())
            targetVertical = false;

        bool invert = targetVertical ? snap.NaturalScroll : snap.ReverseHorizontalScroll;
        double mult = snap.ScrollMultiplier;
        bool convertedFromShift = targetVertical != vertical;
        bool modify = convertedFromShift || invert || Math.Abs(mult - 1.0) > 0.01;

        if (modify)
        {
            int adjusted = (int)Math.Round(rawDelta * mult * (invert ? -1.0 : 1.0));
            if (adjusted == 0)
                adjusted = rawDelta > 0 ? (invert ? -1 : 1) : (invert ? 1 : -1);

            handled = true;
            _hookService.EnqueueAction(() => InputSimulator.SendWheel(targetVertical, adjusted));
            if (_isWindowOpen && SelectedTabIndex == 4)
            {
                string dir = targetVertical
                    ? (rawDelta > 0 ? "Wheel Up" : "Wheel Down")
                    : (rawDelta > 0 ? "H-Wheel Right" : "H-Wheel Left");
                string result = convertedFromShift
                    ? $"Shift->HScroll Delta {adjusted}"
                    : $"Adjusted Delta {rawDelta} -> {adjusted}";
                DispatchWheelTester(vertical, rawDelta, dir, result);
            }
        }
        else
        {
            handled = false;
            if (_isWindowOpen && SelectedTabIndex == 4)
            {
                string dir = targetVertical
                    ? (rawDelta > 0 ? "Wheel Up" : "Wheel Down")
                    : (rawDelta > 0 ? "H-Wheel Right" : "H-Wheel Left");
                DispatchWheelTester(vertical, rawDelta, dir, $"Pass-through ({rawDelta})");
            }
        }
    }

    private void DispatchWheelTester(bool vertical, short rawDelta, string dir, string result)
    {
        _dispatcher.BeginInvoke(() =>
        {
            if (vertical)
            {
                TesterWheelUpActive = rawDelta > 0;
                TesterWheelDownActive = rawDelta < 0;
            }
            AddLog(dir, $"Delta {rawDelta}", result);
        });
    }

    private bool TryConsumeChord(
        SideButtonRuntimeState state,
        SideButtonConfig cfg,
        short rawDelta,
        ref bool handled,
        out string chordResult)
    {
        chordResult = "";
        if (cfg.ScrollChord == ScrollChordMode.None)
            return false;

        lock (state.Sync)
        {
            if (!state.IsDown)
                return false;

            state.ChordUsed = true;
            state.SequenceId++;
            state.CancelLongPressTimer();
        }

        handled = true;
        bool up = rawDelta > 0;
        var mode = cfg.ScrollChord;
        chordResult = $"{state.ButtonId}+Wheel -> {mode} ({(up ? "Up" : "Down")})";

        _hookService.EnqueueAction(() =>
        {
            switch (mode)
            {
                case ScrollChordMode.VolumeControl:
                    InputSimulator.SendMediaCommand(up ? "Volume Up" : "Volume Down");
                    break;
                case ScrollChordMode.ZoomControl:
                    InputSimulator.SendKeyCombo(up ? "Ctrl+=" : "Ctrl+-");
                    break;
                case ScrollChordMode.SwitchTabs:
                    InputSimulator.SendKeyCombo(up ? "Ctrl+Shift+Tab" : "Ctrl+Tab");
                    break;
                case ScrollChordMode.HorizontalScroll:
                    InputSimulator.SendWheel(vertical: false, up ? -120 : 120);
                    break;
                case ScrollChordMode.UndoRedo:
                    InputSimulator.SendKeyCombo(up ? "Ctrl+Z" : "Ctrl+Y");
                    break;
            }
        });

        return true;
    }

    private void UpdateTesterButton(string buttonKey, bool isDown, string eventName, string result, int x, int y)
    {
        if (!_isWindowOpen || SelectedTabIndex != 4)
            return;

        _dispatcher.BeginInvoke(() =>
        {
            switch (buttonKey)
            {
                case "Left": TesterLeftPressed = isDown; break;
                case "Right": TesterRightPressed = isDown; break;
                case "Middle": TesterMiddlePressed = isDown; break;
                case "Side1": TesterSide1Pressed = isDown; break;
                case "Side2": TesterSide2Pressed = isDown; break;
            }
            AddLog(eventName, $"({x}, {y})", result);
        });
    }

    private void LogAsync(string eventName, string detail, string result)
    {
        if (!_isWindowOpen || SelectedTabIndex != 4)
            return;
        _dispatcher.BeginInvoke(() => AddLog(eventName, detail, result));
    }

    private void AddLog(string eventName, string detail, string result)
    {
        HookLogs.Insert(0, new HookLogEntry
        {
            Time = DateTime.Now.ToString("HH:mm:ss.fff"),
            EventName = eventName,
            Detail = detail,
            Result = result
        });

        while (HookLogs.Count > 150)
            HookLogs.RemoveAt(HookLogs.Count - 1);
    }

    private static bool IsRunningAsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        _autoSwitchTimer.Stop();
        _side1State.Reset();
        _side2State.Reset();
        ResetComboState();
        _hookService.Dispose();
        _hidService.Dispose();
        _macroEngine.Dispose();
        _settingsService.Dispose();
        _profileService.Dispose();
    }

    private sealed record ActiveConfigSnapshot(
        SideButtonConfig Side1,
        SideButtonConfig Side2,
        ButtonBinding ThreeButtonCombo,
        bool NaturalScroll,
        bool ReverseHorizontalScroll,
        bool ShiftHorizontalScroll,
        double ScrollMultiplier);

    private sealed class SideButtonRuntimeState
    {
        public MouseButtonId ButtonId { get; }
        public object Sync { get; } = new();
        public bool IsDown;
        public bool Suppressed;
        public bool WaitingSecondUp;
        public bool LongPressTriggered;
        public bool ChordUsed;
        public int SequenceId;
        public ButtonBinding? ActiveHeldBinding;
        public Timer? SingleClickTimer;
        public Timer? LongPressTimer;

        public SideButtonRuntimeState(MouseButtonId buttonId) => ButtonId = buttonId;

        public void CancelSingleClickTimer()
        {
            SingleClickTimer?.Dispose();
            SingleClickTimer = null;
        }

        public void CancelLongPressTimer()
        {
            LongPressTimer?.Dispose();
            LongPressTimer = null;
        }

        public void Reset()
        {
            lock (Sync)
            {
                SequenceId++;
                IsDown = false;
                Suppressed = false;
                WaitingSecondUp = false;
                LongPressTriggered = false;
                ChordUsed = false;
                ActiveHeldBinding = null;
                CancelSingleClickTimer();
                CancelLongPressTimer();
            }
        }
    }
}
