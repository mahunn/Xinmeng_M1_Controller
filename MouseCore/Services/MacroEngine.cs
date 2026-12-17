using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MouseCore.Models;

namespace MouseCore.Services;

/// <summary>
/// Creates, persists, and asynchronously executes multi-step macros and rapid-fire loops.
/// </summary>
public sealed class MacroEngine : IDisposable
{
    private readonly string _macrosPath;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _activeRuns = new(StringComparer.OrdinalIgnoreCase);

    public ObservableCollection<MacroData> Macros { get; } = new();

    public event Action<string>? MacroStatusChanged;

    public MacroEngine()
    {
        string appDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MouseCore");
        Directory.CreateDirectory(appDir);
        _macrosPath = Path.Combine(appDir, "macros.json");

        LoadMacros();
    }

    public MacroData CreateMacro(string baseName = "New Macro")
    {
        string name = baseName;
        int idx = 1;
        while (Macros.Any(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            name = $"{baseName} {++idx}";

        var macro = new MacroData
        {
            Name = name,
            ExecutionMode = MacroExecutionMode.PlayOnce,
            Actions = new ObservableCollection<MacroAction>
            {
                new() { Kind = MacroActionKind.Keyboard, KeyCombo = "Ctrl+C", DelayMs = 50 }
            }
        };

        Macros.Add(macro);
        SaveMacros();
        return macro;
    }

    public void DeleteMacro(MacroData macro)
    {
        StopMacro(macro.Name);
        Macros.Remove(macro);
        SaveMacros();
    }

    public bool IsMacroRunning(string name) => !string.IsNullOrWhiteSpace(name) && _activeRuns.ContainsKey(name);

    public void TriggerMacro(string macroName, bool isDown)
    {
        if (string.IsNullOrWhiteSpace(macroName))
            return;

        var macro = Macros.FirstOrDefault(m => m.Name.Equals(macroName, StringComparison.OrdinalIgnoreCase));
        if (macro == null || macro.Actions.Count == 0)
            return;

        switch (macro.ExecutionMode)
        {
            case MacroExecutionMode.PlayOnce:
                if (isDown)
                    StartMacroExecution(macro, loop: false);
                break;

            case MacroExecutionMode.RepeatWhileHeld:
                if (isDown)
                    StartMacroExecution(macro, loop: true);
                else
                    StopMacro(macro.Name);
                break;

            case MacroExecutionMode.Toggle:
                if (isDown)
                {
                    if (_activeRuns.ContainsKey(macro.Name))
                        StopMacro(macro.Name);
                    else
                        StartMacroExecution(macro, loop: true);
                }
                break;
        }
    }

    public void StartRapidFire(string key, string target, int intervalMs)
    {
        string runKey = $"__rapid_{key}";
        StopMacro(runKey);

        var cts = new CancellationTokenSource();
        if (!_activeRuns.TryAdd(runKey, cts))
        {
            cts.Dispose();
            return;
        }

        int clampedInterval = Math.Clamp(intervalMs, 15, 1000);
        bool isMouse = target is "Left Click" or "Right Click" or "Middle Click";
        var token = cts.Token;

        Task.Run(async () =>
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    if (isMouse)
                        InputSimulator.SendMouseClick(target);
                    else
                        InputSimulator.SendKeyCombo(target);

                    await Task.Delay(clampedInterval, token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                if (_activeRuns.TryGetValue(runKey, out var existing) && ReferenceEquals(existing, cts))
                {
                    _activeRuns.TryRemove(runKey, out _);
                    cts.Dispose();
                }
            }
        }, token);
    }

    public void StopRapidFire(string key) => StopMacro($"__rapid_{key}");

    public void RunMacroOnce(MacroData macro)
    {
        if (macro.Actions.Count == 0)
            return;
        StartMacroExecution(macro, loop: false);
    }

    public void StopMacro(string macroName)
    {
        if (_activeRuns.TryRemove(macroName, out var cts))
        {
            cts.Cancel();
            cts.Dispose();
            MacroStatusChanged?.Invoke(macroName);
        }
    }

    public void StopAll()
    {
        foreach (var key in _activeRuns.Keys.ToList())
            StopMacro(key);
    }

    private void StartMacroExecution(MacroData macro, bool loop)
    {
        StopMacro(macro.Name);

        var snapshot = macro.Actions.Select(a => new MacroAction
        {
            Kind = a.Kind,
            KeyCombo = a.KeyCombo,
            DelayMs = a.DelayMs
        }).ToList();

        var cts = new CancellationTokenSource();
        if (!_activeRuns.TryAdd(macro.Name, cts))
        {
            cts.Dispose();
            return;
        }

        MacroStatusChanged?.Invoke(macro.Name);
        var token = cts.Token;

        Task.Run(async () =>
        {
            try
            {
                do
                {
                    foreach (var step in snapshot)
                    {
                        if (token.IsCancellationRequested)
                            return;

                        ExecuteStep(step);

                        if (step.DelayMs > 0)
                            await Task.Delay(step.DelayMs, token).ConfigureAwait(false);
                    }

                    if (loop && snapshot.All(s => s.DelayMs <= 0))
                        await Task.Delay(25, token).ConfigureAwait(false);
                }
                while (loop && !token.IsCancellationRequested);
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                if (_activeRuns.TryGetValue(macro.Name, out var existing) && ReferenceEquals(existing, cts))
                {
                    _activeRuns.TryRemove(macro.Name, out _);
                    cts.Dispose();
                    MacroStatusChanged?.Invoke(macro.Name);
                }
            }
        }, token);
    }

    private static void ExecuteStep(MacroAction step)
    {
        switch (step.Kind)
        {
            case MacroActionKind.Keyboard:
                if (!string.IsNullOrWhiteSpace(step.KeyCombo))
                    InputSimulator.SendKeyCombo(step.KeyCombo);
                break;
            case MacroActionKind.Mouse:
                if (!string.IsNullOrWhiteSpace(step.KeyCombo))
                    InputSimulator.SendMouseClick(step.KeyCombo);
                break;
            case MacroActionKind.Text:
                if (!string.IsNullOrEmpty(step.KeyCombo))
                    InputSimulator.SendUnicodeText(step.KeyCombo);
                break;
            case MacroActionKind.Delay:
                break;
        }
    }

    public void SaveMacros()
    {
        try
        {
            var json = JsonSerializer.Serialize(Macros, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_macrosPath, json);
        }
        catch
        {
        }
    }

    private void LoadMacros()
    {
        if (!File.Exists(_macrosPath))
        {
            SeedDefaultMacros();
            SaveMacros();
            return;
        }

        try
        {
            var json = File.ReadAllText(_macrosPath);
            var loaded = JsonSerializer.Deserialize<List<MacroData>>(json);
            Macros.Clear();
            if (loaded != null && loaded.Count > 0)
            {
                foreach (var m in loaded)
                {
                    m.Actions ??= new ObservableCollection<MacroAction>();
                    Macros.Add(m);
                }
            }
            else
            {
                SeedDefaultMacros();
                SaveMacros();
            }
        }
        catch
        {
            Macros.Clear();
            SeedDefaultMacros();
            SaveMacros();
        }
    }

    private void SeedDefaultMacros()
    {
        Macros.Add(new MacroData
        {
            Name = "Copy & New Tab",
            ExecutionMode = MacroExecutionMode.PlayOnce,
            Actions = new ObservableCollection<MacroAction>
            {
                new() { Kind = MacroActionKind.Keyboard, KeyCombo = "Ctrl+C", DelayMs = 60 },
                new() { Kind = MacroActionKind.Keyboard, KeyCombo = "Ctrl+T", DelayMs = 80 },
                new() { Kind = MacroActionKind.Keyboard, KeyCombo = "Ctrl+V", DelayMs = 30 }
            }
        });

        Macros.Add(new MacroData
        {
            Name = "Select All & Copy",
            ExecutionMode = MacroExecutionMode.PlayOnce,
            Actions = new ObservableCollection<MacroAction>
            {
                new() { Kind = MacroActionKind.Keyboard, KeyCombo = "Ctrl+A", DelayMs = 50 },
                new() { Kind = MacroActionKind.Keyboard, KeyCombo = "Ctrl+C", DelayMs = 30 }
            }
        });
    }

    public void Dispose()
    {
        StopAll();
    }
}
