using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using MouseCore.Models;

namespace MouseCore.Services;

/// <summary>
/// Persists profiles and application settings to %AppData%\MouseCore\.
/// </summary>
public sealed class ProfileService : IDisposable
{
    private const string RunRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppRunName = "Xinmeng M1 Mouse Control";

    private readonly string _profilesPath;
    private readonly string _settingsPath;

    public ObservableCollection<ProfileData> Profiles { get; } = new();
    public AppSettings Settings { get; private set; } = new();
    public ProfileData? CurrentProfile { get; private set; }

    public event Action<ProfileData>? ProfileSwitched;

    public ProfileService(MouseSettingsService settingsService)
    {
        string appDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MouseCore");
        Directory.CreateDirectory(appDir);
        _profilesPath = Path.Combine(appDir, "profiles.json");
        _settingsPath = Path.Combine(appDir, "settings.json");

        LoadSettings();
        LoadProfiles(settingsService);
    }

    public ProfileData CreateProfile(string name, MouseSettingsService settingsService)
    {
        string uniqueName = string.IsNullOrWhiteSpace(name) ? "Profile" : name.Trim();
        int suffix = 1;
        while (Profiles.Any(p => p.Name.Equals(uniqueName, StringComparison.OrdinalIgnoreCase)))
        {
            uniqueName = $"{(string.IsNullOrWhiteSpace(name) ? "Profile" : name.Trim())} {++suffix}";
        }

        var (lines, pageScroll) = settingsService.ReadScrollLines();
        var profile = new ProfileData
        {
            SchemaVersion = 4,
            Name = uniqueName,
            SideButton1 = CreateDefaultSide1(),
            SideButton2 = CreateDefaultSide2(),
            ThreeButtonCombo = CreateDefaultThreeButtonCombo(),
            Scroll = new ScrollSettings
            {
                VerticalLines = lines,
                HorizontalChars = settingsService.ReadScrollChars(),
                PageScroll = pageScroll
            },
            Pointer = new PointerSettings
            {
                MouseSpeed = settingsService.ReadMouseSpeed(),
                DoubleClickTime = settingsService.ReadDoubleClickTime(),
                EnhancePointerPrecision = settingsService.ReadEnhancePointerPrecision(),
                SwapPrimaryButtons = settingsService.ReadSwapMouseButtons()
            }
        };

        Profiles.Add(profile);
        SaveProfiles();
        SwitchProfile(profile);
        return profile;
    }

    public void DeleteProfile(ProfileData profile)
    {
        if (Profiles.Count <= 1)
            return;

        Profiles.Remove(profile);
        SaveProfiles();
        if (CurrentProfile == profile)
            SwitchProfile(Profiles[0]);
    }

    public ProfileData DuplicateProfile(ProfileData source)
    {
        string baseName = $"{source.Name} (Copy)";
        string uniqueName = baseName;
        int idx = 1;
        while (Profiles.Any(p => p.Name.Equals(uniqueName, StringComparison.OrdinalIgnoreCase)))
            uniqueName = $"{source.Name} (Copy {++idx})";

        var dup = source.Clone(uniqueName);
        Profiles.Add(dup);
        SaveProfiles();
        SwitchProfile(dup);
        return dup;
    }

    public void RenameProfile(ProfileData profile, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName))
            return;

        string trimmed = newName.Trim();
        if (Profiles.Any(p => !ReferenceEquals(p, profile) && p.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase)))
            return;

        profile.Name = trimmed;
        if (ReferenceEquals(profile, CurrentProfile))
        {
            Settings.ActiveProfileName = trimmed;
            SaveSettings();
        }
        SaveProfiles();
    }

    public void SwitchProfile(ProfileData profile)
    {
        if (ReferenceEquals(CurrentProfile, profile))
            return;

        CurrentProfile = profile;
        Settings.ActiveProfileName = profile.Name;
        SaveSettings();
        ProfileSwitched?.Invoke(profile);
    }

    public void ExportProfile(ProfileData profile, string filePath)
    {
        var json = JsonSerializer.Serialize(profile, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(filePath, json);
    }

    public ProfileData? ImportProfile(string filePath)
    {
        var json = File.ReadAllText(filePath);
        var imported = JsonSerializer.Deserialize<ProfileData>(json);
        if (imported == null)
            return null;

        EnsureProfileIntegrity(imported);
        string baseName = string.IsNullOrWhiteSpace(imported.Name) ? "Imported Profile" : imported.Name.Trim();
        string uniqueName = baseName;
        int idx = 1;
        while (Profiles.Any(p => p.Name.Equals(uniqueName, StringComparison.OrdinalIgnoreCase)))
            uniqueName = $"{baseName} ({++idx})";

        imported.Name = uniqueName;
        Profiles.Add(imported);
        SaveProfiles();
        SwitchProfile(imported);
        return imported;
    }

    public void SaveProfiles()
    {
        try
        {
            var json = JsonSerializer.Serialize(Profiles, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_profilesPath, json);
        }
        catch
        {
        }
    }

    public void SaveSettings()
    {
        try
        {
            var json = JsonSerializer.Serialize(Settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_settingsPath, json);
        }
        catch
        {
        }
    }

    public bool IsStartWithWindowsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, false);
            return key?.GetValue(AppRunName) != null;
        }
        catch
        {
            return false;
        }
    }

    public void SetStartWithWindows(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, true);
            if (key == null)
                return;

            if (enabled)
            {
                string? exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                    key.SetValue(AppRunName, $"\"{exePath}\" --tray");
                key.DeleteValue("MouseCore", throwOnMissingValue: false);
            }
            else
            {
                key.DeleteValue(AppRunName, throwOnMissingValue: false);
            }
        }
        catch
        {
        }
    }

    public IntPtr GetForegroundWindowHandle() => GetForegroundWindow();

    public string? GetProcessNameFromWindow(IntPtr hwnd)
    {
        try
        {
            if (hwnd == IntPtr.Zero)
                return null;

            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0)
                return null;

            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName;
        }
        catch
        {
            return null;
        }
    }

    private void LoadSettings()
    {
        if (File.Exists(_settingsPath))
        {
            try
            {
                var json = File.ReadAllText(_settingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded != null)
                    Settings = loaded;
            }
            catch
            {
                Settings = new AppSettings();
            }
        }

        Settings.StartWithWindows = IsStartWithWindowsEnabled();
    }

    private void LoadProfiles(MouseSettingsService settingsService)
    {
        bool needsSave = false;

        if (File.Exists(_profilesPath))
        {
            try
            {
                var json = File.ReadAllText(_profilesPath);
                var loaded = JsonSerializer.Deserialize<List<ProfileData>>(json);
                if (loaded != null && loaded.Count > 0)
                {
                    Profiles.Clear();
                    foreach (var p in loaded)
                    {
                        if (p.SchemaVersion < 2)
                        {
                            // Upgrade v1 profiles cleanly so the 2 side buttons get Single=Copy, Double=Cut defaults if uncustomized.
                            p.SchemaVersion = 2;
                            p.SideButton1 = CreateDefaultSide1();
                            p.SideButton2 = CreateDefaultSide2();
                            needsSave = true;
                        }
                        if (p.SchemaVersion < 4)
                        {
                            p.SchemaVersion = 4;
                            p.ThreeButtonCombo = CreateDefaultThreeButtonCombo();
                            needsSave = true;
                        }

                        EnsureProfileIntegrity(p);
                        Profiles.Add(p);
                    }
                }
            }
            catch
            {
                Profiles.Clear();
            }
        }

        if (Profiles.Count == 0)
        {
            CreateDefaultProfiles(settingsService);
            needsSave = true;
        }

        if (needsSave)
            SaveProfiles();

        CurrentProfile = Profiles.FirstOrDefault(p => p.Name.Equals(Settings.ActiveProfileName, StringComparison.OrdinalIgnoreCase))
                         ?? Profiles[0];
        Settings.ActiveProfileName = CurrentProfile.Name;
    }

    private static void EnsureProfileIntegrity(ProfileData p)
    {
        p.SideButton1 ??= new SideButtonConfig();
        p.SideButton1.SingleClick ??= new ButtonBinding { ActionType = ButtonActionType.PassThrough };
        p.SideButton1.DoubleClick ??= new ButtonBinding { ActionType = ButtonActionType.None };
        p.SideButton1.LongPress ??= new ButtonBinding { ActionType = ButtonActionType.None };

        p.SideButton2 ??= new SideButtonConfig();
        p.SideButton2.SingleClick ??= new ButtonBinding { ActionType = ButtonActionType.PassThrough };
        p.SideButton2.DoubleClick ??= new ButtonBinding { ActionType = ButtonActionType.None };
        p.SideButton2.LongPress ??= new ButtonBinding { ActionType = ButtonActionType.None };

        p.ThreeButtonCombo ??= CreateDefaultThreeButtonCombo();

        p.Scroll ??= new ScrollSettings();
        p.Pointer ??= new PointerSettings();
    }

    private void CreateDefaultProfiles(MouseSettingsService settingsService)
    {
        var (lines, pageScroll) = settingsService.ReadScrollLines();
        var defaultProfile = new ProfileData
        {
            SchemaVersion = 4,
            Name = "Default",
            SideButton1 = CreateDefaultSide1(),
            SideButton2 = CreateDefaultSide2(),
            ThreeButtonCombo = CreateDefaultThreeButtonCombo(),
            Scroll = new ScrollSettings
            {
                VerticalLines = lines,
                HorizontalChars = settingsService.ReadScrollChars(),
                PageScroll = pageScroll,
                NaturalScroll = false,
                ShiftHorizontalScroll = true,
                ScrollMultiplier = 1.0
            },
            Pointer = new PointerSettings
            {
                MouseSpeed = settingsService.ReadMouseSpeed(),
                DoubleClickTime = settingsService.ReadDoubleClickTime(),
                EnhancePointerPrecision = settingsService.ReadEnhancePointerPrecision(),
                SwapPrimaryButtons = settingsService.ReadSwapMouseButtons()
            }
        };

        Profiles.Add(defaultProfile);
    }

    public static SideButtonConfig CreateDefaultSide1() => new()
    {
        SingleClick = new ButtonBinding { ActionType = ButtonActionType.KeyCombo, KeyCombo = "Ctrl+C" },
        DoubleClick = new ButtonBinding { ActionType = ButtonActionType.KeyCombo, KeyCombo = "Ctrl+X" },
        LongPress = new ButtonBinding { ActionType = ButtonActionType.None },
        ScrollChord = ScrollChordMode.None,
        DoubleClickWindowMs = 280,
        HoldThresholdMs = 450
    };

    public static SideButtonConfig CreateDefaultSide2() => new()
    {
        SingleClick = new ButtonBinding { ActionType = ButtonActionType.KeyCombo, KeyCombo = "Ctrl+V" },
        DoubleClick = new ButtonBinding { ActionType = ButtonActionType.KeyCombo, KeyCombo = "Ctrl+Z" },
        LongPress = new ButtonBinding { ActionType = ButtonActionType.None },
        ScrollChord = ScrollChordMode.None,
        DoubleClickWindowMs = 280,
        HoldThresholdMs = 450
    };

    public static ButtonBinding CreateDefaultThreeButtonCombo() => new()
    {
        ActionType = ButtonActionType.KeyCombo,
        KeyCombo = "Win+Shift+S"
    };

    public void Dispose()
    {
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
}
