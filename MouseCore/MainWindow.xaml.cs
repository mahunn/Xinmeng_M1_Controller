using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using MouseCore.Models;
using MouseCore.ViewModels;

namespace MouseCore;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly Action _exitApplication;
    private readonly Button[] _navButtons;

    private ButtonBinding? _recordingBinding;
    private MacroAction? _recordingMacroStep;
    private Button? _recordingButton;
    private string _recordingOriginalText = "Record Key...";

    public MainWindow(MainViewModel viewModel, Action exitApplication)
    {
        InitializeComponent();

        _viewModel = viewModel;
        _exitApplication = exitApplication;
        DataContext = _viewModel;
        _viewModel.IsWindowOpen = true;

        _navButtons = new[] { NavBtn0, NavBtn1, NavBtn2, NavBtn3, NavBtn4, NavBtn5 };
        for (int i = 0; i < _navButtons.Length; i++)
            _navButtons[i].Tag = i == _viewModel.SelectedTabIndex ? "Selected" : null;
    }

    public void BeginRecordBindingKey(ButtonBinding binding, Button triggerButton)
    {
        CancelKeyRecording();
        _recordingBinding = binding;
        _recordingButton = triggerButton;
        _recordingOriginalText = triggerButton.Content?.ToString() ?? "Record Key...";
        triggerButton.Content = "Press any key...";
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        CancelKeyRecording();
        _viewModel.IsWindowOpen = false;
        DataContext = null;
        base.OnClosing(e);
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.CommandParameter?.ToString(), out int tabIndex))
        {
            _viewModel.SelectedTabIndex = tabIndex;
            for (int i = 0; i < _navButtons.Length; i++)
                _navButtons[i].Tag = i == tabIndex ? "Selected" : null;
        }
    }

    private void ToggleHook_Click(object sender, RoutedEventArgs e) => _viewModel.ToggleHook();
    private void CopyCutPreset_Click(object sender, RoutedEventArgs e) => _viewModel.ApplyCopyCutPastePreset();
    private void ResetButtons_Click(object sender, RoutedEventArgs e) => _viewModel.ResetCurrentButtonsToPassThrough();
    private void SyncFromWindows_Click(object sender, RoutedEventArgs e) => _viewModel.SyncFromWindows();
    private void ResetScrollPointer_Click(object sender, RoutedEventArgs e) => _viewModel.ResetScrollAndPointerDefaults();

    private async void RefreshHardware_Click(object sender, RoutedEventArgs e)
        => await _viewModel.RefreshHardwareStatusAsync();

    private async void SleepPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.Tag?.ToString(), out int seconds))
            await _viewModel.ApplySleepTimeoutSecondsAsync(seconds);
    }

    private async void ApplyCustomSleep_Click(object sender, RoutedEventArgs e)
        => await _viewModel.ApplyCustomSleepAsync();

    private void DoubleClickTestPad_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => _viewModel.HandleDoubleClickTestPadClick();

    private void NewMacro_Click(object sender, RoutedEventArgs e) => _viewModel.CreateMacro();
    private void DeleteMacro_Click(object sender, RoutedEventArgs e) => _viewModel.DeleteSelectedMacro();
    private void TestMacro_Click(object sender, RoutedEventArgs e) => _viewModel.TestRunSelectedMacro();
    private void AddMacroKeyStep_Click(object sender, RoutedEventArgs e) => _viewModel.AddMacroStep(MacroActionKind.Keyboard);
    private void AddMacroMouseStep_Click(object sender, RoutedEventArgs e) => _viewModel.AddMacroStep(MacroActionKind.Mouse);
    private void AddMacroTextStep_Click(object sender, RoutedEventArgs e) => _viewModel.AddMacroStep(MacroActionKind.Text);
    private void AddMacroDelayStep_Click(object sender, RoutedEventArgs e) => _viewModel.AddMacroStep(MacroActionKind.Delay);
    private void RemoveMacroStep_Click(object sender, RoutedEventArgs e) => _viewModel.RemoveMacroStep(_viewModel.SelectedMacroAction);
    private void MoveMacroStepUp_Click(object sender, RoutedEventArgs e) => _viewModel.MoveMacroStep(_viewModel.SelectedMacroAction, -1);
    private void MoveMacroStepDown_Click(object sender, RoutedEventArgs e) => _viewModel.MoveMacroStep(_viewModel.SelectedMacroAction, 1);

    private void CreateProfile_Click(object sender, RoutedEventArgs e) => _viewModel.CreateProfile();
    private void DuplicateProfile_Click(object sender, RoutedEventArgs e) => _viewModel.DuplicateCurrentProfile();
    private void RenameProfile_Click(object sender, RoutedEventArgs e) => _viewModel.RenameCurrentProfile();
    private void DeleteProfile_Click(object sender, RoutedEventArgs e) => _viewModel.DeleteCurrentProfile();
    private void ClearLog_Click(object sender, RoutedEventArgs e) => _viewModel.ClearHookLogs();

    private void ExportProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.CurrentProfile == null)
            return;
        var dlg = new SaveFileDialog
        {
            Title = "Export Profile",
            Filter = "JSON Profile (*.json)|*.json",
            FileName = $"{_viewModel.CurrentProfile.Name}.json"
        };
        if (dlg.ShowDialog() == true)
            _viewModel.ExportCurrentProfile(dlg.FileName);
    }

    private void ImportProfile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Import Profile",
            Filter = "JSON Profile (*.json)|*.json"
        };
        if (dlg.ShowDialog() == true)
            _viewModel.ImportProfile(dlg.FileName);
    }

    private void RestartAdmin_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.RestartAsAdministrator())
            _exitApplication();
    }

    private void RecordMacroStepKey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is MacroAction action)
        {
            CancelKeyRecording();
            _recordingMacroStep = action;
            _recordingButton = btn;
            _recordingOriginalText = btn.Content?.ToString() ?? "Record Key...";
            btn.Content = "Press any key...";
        }
    }

    private void CancelKeyRecording()
    {
        if (_recordingButton != null)
            _recordingButton.Content = _recordingOriginalText;
        _recordingBinding = null;
        _recordingMacroStep = null;
        _recordingButton = null;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_recordingBinding == null && _recordingMacroStep == null)
            return;

        e.Handled = true;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
        {
            return;
        }

        if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            CancelKeyRecording();
            return;
        }

        var parts = new List<string>();
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");

        parts.Add(FormatKeyName(key));
        string formatted = string.Join("+", parts);

        if (_recordingBinding != null)
            _recordingBinding.KeyCombo = formatted;
        else if (_recordingMacroStep != null)
        {
            _recordingMacroStep.KeyCombo = formatted;
            _viewModel.SaveMacros();
        }

        CancelKeyRecording();
    }

    private static string FormatKeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => $"Num{key - Key.NumPad0}",
        Key.Return => "Enter",
        Key.Back => "Backspace",
        Key.OemPlus => "=",
        Key.OemMinus => "-",
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        Key.OemQuestion => "/",
        Key.Oem1 => ";",
        Key.Oem3 => "`",
        Key.Oem4 => "[",
        Key.Oem5 => "\\",
        Key.Oem6 => "]",
        Key.Oem7 => "'",
        _ => key.ToString()
    };
}
