using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace MouseCore.Models;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

public enum MouseButtonId
{
    SideButton1, // XButton1 (Back)
    SideButton2  // XButton2 (Forward)
}

public enum ButtonActionType
{
    None,
    PassThrough,
    Disabled,
    KeyCombo,
    MediaControl,
    MouseAction,
    SniperMode,
    RapidFire,
    TextSnippet,
    LaunchApp,
    SwitchProfile,
    Macro
}

public enum ScrollChordMode
{
    None,
    VolumeControl,
    ZoomControl,
    SwitchTabs,
    HorizontalScroll,
    UndoRedo
}

public enum MacroExecutionMode
{
    PlayOnce,
    RepeatWhileHeld,
    Toggle
}

public enum MacroActionKind
{
    Keyboard,
    Mouse,
    Text,
    Delay
}

public class ButtonBinding : ObservableObject
{
    private ButtonActionType _actionType = ButtonActionType.None;
    private string _keyCombo = "Ctrl+C";
    private bool _holdWhilePressed;
    private string _mediaCommand = "Play/Pause";
    private string _mouseCommand = "Left Click";
    private int _sniperSpeed = 4;
    private int _rapidFireIntervalMs = 50;
    private string _rapidFireTarget = "Left Click";
    private string _textSnippet = "";
    private string _appPath = "";
    private string _targetProfileName = "";
    private string _macroName = "";

    public ButtonActionType ActionType
    {
        get => _actionType;
        set
        {
            if (SetProperty(ref _actionType, value))
                OnPropertyChanged(nameof(Summary));
        }
    }

    public string KeyCombo
    {
        get => _keyCombo;
        set
        {
            if (SetProperty(ref _keyCombo, value ?? ""))
                OnPropertyChanged(nameof(Summary));
        }
    }

    public bool HoldWhilePressed
    {
        get => _holdWhilePressed;
        set
        {
            if (SetProperty(ref _holdWhilePressed, value))
                OnPropertyChanged(nameof(Summary));
        }
    }

    public string MediaCommand
    {
        get => _mediaCommand;
        set
        {
            if (SetProperty(ref _mediaCommand, value ?? ""))
                OnPropertyChanged(nameof(Summary));
        }
    }

    public string MouseCommand
    {
        get => _mouseCommand;
        set
        {
            if (SetProperty(ref _mouseCommand, value ?? ""))
                OnPropertyChanged(nameof(Summary));
        }
    }

    public int SniperSpeed
    {
        get => _sniperSpeed;
        set
        {
            if (SetProperty(ref _sniperSpeed, Math.Clamp(value, 1, 20)))
                OnPropertyChanged(nameof(Summary));
        }
    }

    public int RapidFireIntervalMs
    {
        get => _rapidFireIntervalMs;
        set
        {
            if (SetProperty(ref _rapidFireIntervalMs, Math.Clamp(value, 15, 1000)))
                OnPropertyChanged(nameof(Summary));
        }
    }

    public string RapidFireTarget
    {
        get => _rapidFireTarget;
        set
        {
            if (SetProperty(ref _rapidFireTarget, value ?? "Left Click"))
                OnPropertyChanged(nameof(Summary));
        }
    }

    public string TextSnippet
    {
        get => _textSnippet;
        set
        {
            if (SetProperty(ref _textSnippet, value ?? ""))
                OnPropertyChanged(nameof(Summary));
        }
    }

    public string AppPath
    {
        get => _appPath;
        set
        {
            if (SetProperty(ref _appPath, value ?? ""))
                OnPropertyChanged(nameof(Summary));
        }
    }

    public string TargetProfileName
    {
        get => _targetProfileName;
        set
        {
            if (SetProperty(ref _targetProfileName, value ?? ""))
                OnPropertyChanged(nameof(Summary));
        }
    }

    public string MacroName
    {
        get => _macroName;
        set
        {
            if (SetProperty(ref _macroName, value ?? ""))
                OnPropertyChanged(nameof(Summary));
        }
    }

    public string Summary => ActionType switch
    {
        ButtonActionType.None => "Not Assigned",
        ButtonActionType.PassThrough => "Pass-through (Default)",
        ButtonActionType.Disabled => "Disabled",
        ButtonActionType.KeyCombo => HoldWhilePressed ? $"Hold Key: {KeyCombo}" : $"Key: {KeyCombo}",
        ButtonActionType.MediaControl => $"Media: {MediaCommand}",
        ButtonActionType.MouseAction => $"Mouse: {MouseCommand}",
        ButtonActionType.SniperMode => $"Sniper Mode (Speed {SniperSpeed})",
        ButtonActionType.RapidFire => $"Rapid Fire: {RapidFireTarget} ({RapidFireIntervalMs}ms)",
        ButtonActionType.TextSnippet => string.IsNullOrWhiteSpace(TextSnippet) ? "Type Text: (empty)" : $"Type Text ({TextSnippet.Length} chars)",
        ButtonActionType.LaunchApp => string.IsNullOrWhiteSpace(AppPath) ? "Launch: (none)" : $"Launch: {System.IO.Path.GetFileName(AppPath)}",
        ButtonActionType.SwitchProfile => string.IsNullOrWhiteSpace(TargetProfileName) ? "Cycle Next Profile" : $"Profile: {TargetProfileName}",
        ButtonActionType.Macro => string.IsNullOrWhiteSpace(MacroName) ? "Macro: (none selected)" : $"Macro: {MacroName}",
        _ => "Not Assigned"
    };

    public ButtonBinding Clone() => new()
    {
        ActionType = ActionType,
        KeyCombo = KeyCombo,
        HoldWhilePressed = HoldWhilePressed,
        MediaCommand = MediaCommand,
        MouseCommand = MouseCommand,
        SniperSpeed = SniperSpeed,
        RapidFireIntervalMs = RapidFireIntervalMs,
        RapidFireTarget = RapidFireTarget,
        TextSnippet = TextSnippet,
        AppPath = AppPath,
        TargetProfileName = TargetProfileName,
        MacroName = MacroName
    };
}

public class SideButtonConfig : ObservableObject
{
    private ButtonBinding _singleClick = new() { ActionType = ButtonActionType.PassThrough };
    private ButtonBinding _doubleClick = new() { ActionType = ButtonActionType.None };
    private ButtonBinding _longPress = new() { ActionType = ButtonActionType.None };
    private ScrollChordMode _scrollChord = ScrollChordMode.None;
    private int _doubleClickWindowMs = 280;
    private int _holdThresholdMs = 450;

    public ButtonBinding SingleClick
    {
        get => _singleClick;
        set
        {
            if (SetProperty(ref _singleClick, value))
                OnPropertyChanged(nameof(Summary));
        }
    }

    public ButtonBinding DoubleClick
    {
        get => _doubleClick;
        set
        {
            if (SetProperty(ref _doubleClick, value))
                OnPropertyChanged(nameof(Summary));
        }
    }

    public ButtonBinding LongPress
    {
        get => _longPress;
        set
        {
            if (SetProperty(ref _longPress, value))
                OnPropertyChanged(nameof(Summary));
        }
    }

    public ScrollChordMode ScrollChord
    {
        get => _scrollChord;
        set
        {
            if (SetProperty(ref _scrollChord, value))
                OnPropertyChanged(nameof(Summary));
        }
    }

    public int DoubleClickWindowMs
    {
        get => _doubleClickWindowMs;
        set => SetProperty(ref _doubleClickWindowMs, Math.Clamp(value, 150, 600));
    }

    public int HoldThresholdMs
    {
        get => _holdThresholdMs;
        set => SetProperty(ref _holdThresholdMs, Math.Clamp(value, 250, 1000));
    }

    public string Summary
    {
        get
        {
            string s = $"1x: {SingleClick.Summary}";
            if (DoubleClick.ActionType != ButtonActionType.None)
                s += $" | 2x: {DoubleClick.Summary}";
            if (LongPress.ActionType != ButtonActionType.None)
                s += $" | Hold: {LongPress.Summary}";
            if (ScrollChord != ScrollChordMode.None)
                s += $" | +Wheel: {ScrollChord}";
            return s;
        }
    }

    public void NotifySummaryChanged() => OnPropertyChanged(nameof(Summary));

    public SideButtonConfig Clone() => new()
    {
        SingleClick = SingleClick.Clone(),
        DoubleClick = DoubleClick.Clone(),
        LongPress = LongPress.Clone(),
        ScrollChord = ScrollChord,
        DoubleClickWindowMs = DoubleClickWindowMs,
        HoldThresholdMs = HoldThresholdMs
    };
}

public class ScrollSettings : ObservableObject
{
    private int _verticalLines = 3;
    private int _horizontalChars = 3;
    private bool _pageScroll;
    private bool _naturalScroll;
    private bool _reverseHorizontalScroll;
    private bool _shiftHorizontalScroll = true;
    private double _scrollMultiplier = 1.0;

    public int VerticalLines
    {
        get => _verticalLines;
        set => SetProperty(ref _verticalLines, Math.Clamp(value, 1, 20));
    }

    public int HorizontalChars
    {
        get => _horizontalChars;
        set => SetProperty(ref _horizontalChars, Math.Clamp(value, 1, 20));
    }

    public bool PageScroll
    {
        get => _pageScroll;
        set => SetProperty(ref _pageScroll, value);
    }

    public bool NaturalScroll
    {
        get => _naturalScroll;
        set => SetProperty(ref _naturalScroll, value);
    }

    public bool ReverseHorizontalScroll
    {
        get => _reverseHorizontalScroll;
        set => SetProperty(ref _reverseHorizontalScroll, value);
    }

    public bool ShiftHorizontalScroll
    {
        get => _shiftHorizontalScroll;
        set => SetProperty(ref _shiftHorizontalScroll, value);
    }

    public double ScrollMultiplier
    {
        get => _scrollMultiplier;
        set => SetProperty(ref _scrollMultiplier, Math.Round(Math.Clamp(value, 0.25, 5.0), 2));
    }

    public ScrollSettings() { }

    public ScrollSettings(ScrollSettings other)
    {
        VerticalLines = other.VerticalLines;
        HorizontalChars = other.HorizontalChars;
        PageScroll = other.PageScroll;
        NaturalScroll = other.NaturalScroll;
        ReverseHorizontalScroll = other.ReverseHorizontalScroll;
        ShiftHorizontalScroll = other.ShiftHorizontalScroll;
        ScrollMultiplier = other.ScrollMultiplier;
    }
}

public class PointerSettings : ObservableObject
{
    private int _mouseSpeed = 10;
    private uint _doubleClickTime = 500;
    private bool _enhancePointerPrecision = true;
    private bool _swapPrimaryButtons;

    public int MouseSpeed
    {
        get => _mouseSpeed;
        set => SetProperty(ref _mouseSpeed, Math.Clamp(value, 1, 20));
    }

    public uint DoubleClickTime
    {
        get => _doubleClickTime;
        set => SetProperty(ref _doubleClickTime, Math.Clamp(value, 100u, 900u));
    }

    public bool EnhancePointerPrecision
    {
        get => _enhancePointerPrecision;
        set => SetProperty(ref _enhancePointerPrecision, value);
    }

    public bool SwapPrimaryButtons
    {
        get => _swapPrimaryButtons;
        set => SetProperty(ref _swapPrimaryButtons, value);
    }

    public PointerSettings() { }

    public PointerSettings(PointerSettings other)
    {
        MouseSpeed = other.MouseSpeed;
        DoubleClickTime = other.DoubleClickTime;
        EnhancePointerPrecision = other.EnhancePointerPrecision;
        SwapPrimaryButtons = other.SwapPrimaryButtons;
    }
}

public class ProfileData : ObservableObject
{
    private int _schemaVersion;
    private string _name = "Default";
    private string _associatedProcess = "";
    private SideButtonConfig _sideButton1 = new();
    private SideButtonConfig _sideButton2 = new();
    private ButtonBinding _threeButtonCombo = new();
    private ScrollSettings _scroll = new();
    private PointerSettings _pointer = new();

    public int SchemaVersion
    {
        get => _schemaVersion;
        set => SetProperty(ref _schemaVersion, value);
    }

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public string AssociatedProcess
    {
        get => _associatedProcess;
        set => SetProperty(ref _associatedProcess, value ?? "");
    }

    public SideButtonConfig SideButton1
    {
        get => _sideButton1;
        set => SetProperty(ref _sideButton1, value);
    }

    public SideButtonConfig SideButton2
    {
        get => _sideButton2;
        set => SetProperty(ref _sideButton2, value);
    }

    public ButtonBinding ThreeButtonCombo
    {
        get => _threeButtonCombo;
        set => SetProperty(ref _threeButtonCombo, value);
    }

    public ScrollSettings Scroll
    {
        get => _scroll;
        set => SetProperty(ref _scroll, value);
    }

    public PointerSettings Pointer
    {
        get => _pointer;
        set => SetProperty(ref _pointer, value);
    }

    public ProfileData Clone(string newName) => new()
    {
        SchemaVersion = SchemaVersion,
        Name = newName,
        AssociatedProcess = AssociatedProcess,
        SideButton1 = SideButton1.Clone(),
        SideButton2 = SideButton2.Clone(),
        ThreeButtonCombo = ThreeButtonCombo.Clone(),
        Scroll = new ScrollSettings(Scroll),
        Pointer = new PointerSettings(Pointer)
    };
}

public class MacroAction : ObservableObject
{
    private MacroActionKind _kind = MacroActionKind.Keyboard;
    private string _keyCombo = "Ctrl+C";
    private int _delayMs = 50;

    public MacroActionKind Kind
    {
        get => _kind;
        set => SetProperty(ref _kind, value);
    }

    public string KeyCombo
    {
        get => _keyCombo;
        set => SetProperty(ref _keyCombo, value ?? "");
    }

    public int DelayMs
    {
        get => _delayMs;
        set => SetProperty(ref _delayMs, Math.Clamp(value, 0, 60000));
    }
}

public class MacroData : ObservableObject
{
    private string _name = "New Macro";
    private MacroExecutionMode _executionMode = MacroExecutionMode.PlayOnce;
    private ObservableCollection<MacroAction> _actions = new();

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public MacroExecutionMode ExecutionMode
    {
        get => _executionMode;
        set => SetProperty(ref _executionMode, value);
    }

    public ObservableCollection<MacroAction> Actions
    {
        get => _actions;
        set => SetProperty(ref _actions, value);
    }
}

public class AppSettings : ObservableObject
{
    private bool _hookEnabled = true;
    private bool _minimizeToTray = true;
    private bool _startMinimized;
    private bool _startWithWindows;
    private bool _autoSwitchProfiles = true;
    private string _activeProfileName = "Default";
    private int _preferredSleepSeconds = 1800;

    public bool HookEnabled
    {
        get => _hookEnabled;
        set => SetProperty(ref _hookEnabled, value);
    }

    public bool MinimizeToTray
    {
        get => _minimizeToTray;
        set => SetProperty(ref _minimizeToTray, value);
    }

    public bool StartMinimized
    {
        get => _startMinimized;
        set => SetProperty(ref _startMinimized, value);
    }

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set => SetProperty(ref _startWithWindows, value);
    }

    public bool AutoSwitchProfiles
    {
        get => _autoSwitchProfiles;
        set => SetProperty(ref _autoSwitchProfiles, value);
    }

    public string ActiveProfileName
    {
        get => _activeProfileName;
        set => SetProperty(ref _activeProfileName, value);
    }

    public int PreferredSleepSeconds
    {
        get => _preferredSleepSeconds;
        set => SetProperty(ref _preferredSleepSeconds, Math.Clamp(value, 0, 65535));
    }
}

public class HookLogEntry
{
    public string Time { get; init; } = "";
    public string EventName { get; init; } = "";
    public string Detail { get; init; } = "";
    public string Result { get; init; } = "";
}
