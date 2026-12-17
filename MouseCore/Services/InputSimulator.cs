using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MouseCore.Services;

/// <summary>
/// Sends keyboard, media, Unicode text, and mouse events via Win32 SendInput.
/// </summary>
public static class InputSimulator
{
    public static readonly UIntPtr MouseCoreTag = new(0x4D434F52); // "MCOR"

    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;

    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;
    private const uint MAPVK_VK_TO_VSC = 0;

    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    private const uint MOUSEEVENTF_XDOWN = 0x0080;
    private const uint MOUSEEVENTF_XUP = 0x0100;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint MOUSEEVENTF_HWHEEL = 0x1000;

    private const uint XBUTTON1 = 0x0001;
    private const uint XBUTTON2 = 0x0002;

    private static readonly Dictionary<string, ushort> KeyMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = 0x11, ["control"] = 0x11, ["lctrl"] = 0xA2, ["rctrl"] = 0xA3,
        ["shift"] = 0x10, ["lshift"] = 0xA0, ["rshift"] = 0xA1,
        ["alt"] = 0x12, ["menu"] = 0x12, ["lalt"] = 0xA4, ["ralt"] = 0xA5,
        ["win"] = 0x5B, ["lwin"] = 0x5B, ["rwin"] = 0x5C, ["windows"] = 0x5B,

        ["backspace"] = 0x08, ["back"] = 0x08,
        ["tab"] = 0x09,
        ["enter"] = 0x0D, ["return"] = 0x0D,
        ["pause"] = 0x13, ["capslock"] = 0x14,
        ["esc"] = 0x1B, ["escape"] = 0x1B,
        ["space"] = 0x20, ["spacebar"] = 0x20,
        ["pageup"] = 0x21, ["pgup"] = 0x21,
        ["pagedown"] = 0x22, ["pgdn"] = 0x22,
        ["end"] = 0x23,
        ["home"] = 0x24,
        ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27, ["down"] = 0x28,
        ["printscreen"] = 0x2C, ["prtsc"] = 0x2C, ["snapshot"] = 0x2C,
        ["insert"] = 0x2D, ["ins"] = 0x2D,
        ["delete"] = 0x2E, ["del"] = 0x2E,

        ["0"] = 0x30, ["1"] = 0x31, ["2"] = 0x32, ["3"] = 0x33, ["4"] = 0x34,
        ["5"] = 0x35, ["6"] = 0x36, ["7"] = 0x37, ["8"] = 0x38, ["9"] = 0x39,
        ["d0"] = 0x30, ["d1"] = 0x31, ["d2"] = 0x32, ["d3"] = 0x33, ["d4"] = 0x34,
        ["d5"] = 0x35, ["d6"] = 0x36, ["d7"] = 0x37, ["d8"] = 0x38, ["d9"] = 0x39,

        ["a"] = 0x41, ["b"] = 0x42, ["c"] = 0x43, ["d"] = 0x44, ["e"] = 0x45,
        ["f"] = 0x46, ["g"] = 0x47, ["h"] = 0x48, ["i"] = 0x49, ["j"] = 0x4A,
        ["k"] = 0x4B, ["l"] = 0x4C, ["m"] = 0x4D, ["n"] = 0x4E, ["o"] = 0x4F,
        ["p"] = 0x50, ["q"] = 0x51, ["r"] = 0x52, ["s"] = 0x53, ["t"] = 0x54,
        ["u"] = 0x55, ["v"] = 0x56, ["w"] = 0x57, ["x"] = 0x58, ["y"] = 0x59,
        ["z"] = 0x5A,

        ["num0"] = 0x60, ["num1"] = 0x61, ["num2"] = 0x62, ["num3"] = 0x63, ["num4"] = 0x64,
        ["num5"] = 0x65, ["num6"] = 0x66, ["num7"] = 0x67, ["num8"] = 0x68, ["num9"] = 0x69,
        ["multiply"] = 0x6A, ["add"] = 0x6B, ["subtract"] = 0x6D, ["decimal"] = 0x6E, ["divide"] = 0x6F,

        ["f1"] = 0x70, ["f2"] = 0x71, ["f3"] = 0x72, ["f4"] = 0x73,
        ["f5"] = 0x74, ["f6"] = 0x75, ["f7"] = 0x76, ["f8"] = 0x77,
        ["f9"] = 0x78, ["f10"] = 0x79, ["f11"] = 0x7A, ["f12"] = 0x7B,

        ["browserback"] = 0xA6, ["browserforward"] = 0xA7, ["browserrefresh"] = 0xA8,
        ["volumemute"] = 0xAD, ["mute"] = 0xAD,
        ["volumedown"] = 0xAE, ["volumeup"] = 0xAF,
        ["nexttrack"] = 0xB0, ["prevtrack"] = 0xB1, ["stop"] = 0xB2, ["playpause"] = 0xB3,

        [";"] = 0xBA, ["semicolon"] = 0xBA,
        ["="] = 0xBB, ["plus"] = 0xBB,
        [","] = 0xBC, ["comma"] = 0xBC,
        ["-"] = 0xBD, ["minus"] = 0xBD,
        ["."] = 0xBE, ["period"] = 0xBE,
        ["/"] = 0xBF, ["slash"] = 0xBF,
        ["`"] = 0xC0, ["tilde"] = 0xC0, ["grave"] = 0xC0,
        ["["] = 0xDB, ["lbracket"] = 0xDB,
        ["\\"] = 0xDC, ["backslash"] = 0xDC,
        ["]"] = 0xDD, ["rbracket"] = 0xDD,
        ["'"] = 0xDE, ["quote"] = 0xDE
    };

    private static readonly HashSet<ushort> ExtendedKeys = new()
    {
        0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28,
        0x2C, 0x2D, 0x2E,
        0x5B, 0x5C,
        0xA3, 0xA5,
        0xA6, 0xA7, 0xA8,
        0xAD, 0xAE, 0xAF, 0xB0, 0xB1, 0xB2, 0xB3
    };

    public static bool IsShiftPressed() => (GetAsyncKeyState(0x10) & 0x8000) != 0;

    public static List<ushort> ParseKeyCombo(string combo)
    {
        var keys = new List<ushort>();
        if (string.IsNullOrWhiteSpace(combo))
            return keys;

        var parts = combo.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var raw in parts)
        {
            if (KeyMap.TryGetValue(raw, out var vk))
            {
                keys.Add(vk);
            }
            else if (raw.Length == 1)
            {
                short vkScan = VkKeyScan(raw[0]);
                if (vkScan != -1)
                    keys.Add((ushort)(vkScan & 0xFF));
            }
        }
        return keys;
    }

    public static void SendKeyCombo(string combo)
    {
        var keys = ParseKeyCombo(combo);
        if (keys.Count == 0)
            return;

        var inputs = new List<INPUT>(keys.Count * 2);
        foreach (var vk in keys)
            inputs.Add(CreateKeyInput(vk, isKeyUp: false));

        for (int i = keys.Count - 1; i >= 0; i--)
            inputs.Add(CreateKeyInput(keys[i], isKeyUp: true));

        SendInputs(inputs);
    }

    public static void SendKeyComboState(string combo, bool isDown)
    {
        var keys = ParseKeyCombo(combo);
        if (keys.Count == 0)
            return;

        var inputs = new List<INPUT>(keys.Count);
        if (isDown)
        {
            foreach (var vk in keys)
                inputs.Add(CreateKeyInput(vk, isKeyUp: false));
        }
        else
        {
            for (int i = keys.Count - 1; i >= 0; i--)
                inputs.Add(CreateKeyInput(keys[i], isKeyUp: true));
        }

        SendInputs(inputs);
    }

    public static void SendUnicodeText(string text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        var inputs = new List<INPUT>(text.Length * 2);
        foreach (char ch in text)
        {
            if (ch == '\r')
                continue;
            if (ch == '\n')
            {
                inputs.Add(CreateKeyInput(0x0D, isKeyUp: false));
                inputs.Add(CreateKeyInput(0x0D, isKeyUp: true));
                continue;
            }

            inputs.Add(CreateUnicodeInput(ch, isKeyUp: false));
            inputs.Add(CreateUnicodeInput(ch, isKeyUp: true));
        }

        SendInputs(inputs);
    }

    public static void SendMediaCommand(string mediaCommand)
    {
        ushort vk = mediaCommand switch
        {
            "Play/Pause" => 0xB3,
            "Next Track" => 0xB0,
            "Previous Track" => 0xB1,
            "Stop" => 0xB2,
            "Volume Up" => 0xAF,
            "Volume Down" => 0xAE,
            "Mute" => 0xAD,
            _ => 0
        };

        if (vk == 0)
            return;

        SendInputs(new List<INPUT>(2)
        {
            CreateKeyInput(vk, isKeyUp: false),
            CreateKeyInput(vk, isKeyUp: true)
        });
    }

    public static void SendMouseAction(string mouseCommand, bool isDown)
    {
        switch (mouseCommand)
        {
            case "Left Click":
                SendMouseFlags(isDown ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP, 0);
                break;
            case "Right Click":
                SendMouseFlags(isDown ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP, 0);
                break;
            case "Middle Click":
                SendMouseFlags(isDown ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_MIDDLEUP, 0);
                break;
            case "Double Click":
                if (isDown) SendMultiClick(2);
                break;
            case "Triple Click":
                if (isDown) SendMultiClick(3);
                break;
            case "Back (X1)":
                SendMouseFlags(isDown ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP, XBUTTON1);
                break;
            case "Forward (X2)":
                SendMouseFlags(isDown ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP, XBUTTON2);
                break;
            case "Scroll Up":
                if (isDown) SendWheel(vertical: true, delta: 120);
                break;
            case "Scroll Down":
                if (isDown) SendWheel(vertical: true, delta: -120);
                break;
            case "Scroll Left":
                if (isDown) SendWheel(vertical: false, delta: -120);
                break;
            case "Scroll Right":
                if (isDown) SendWheel(vertical: false, delta: 120);
                break;
        }
    }

    public static void SendMouseClick(string mouseCommand)
    {
        switch (mouseCommand)
        {
            case "Left Click":
                SendMultiClick(1);
                break;
            case "Right Click":
                SendInputs(new List<INPUT>
                {
                    CreateMouseInput(MOUSEEVENTF_RIGHTDOWN, 0),
                    CreateMouseInput(MOUSEEVENTF_RIGHTUP, 0)
                });
                break;
            case "Middle Click":
                SendInputs(new List<INPUT>
                {
                    CreateMouseInput(MOUSEEVENTF_MIDDLEDOWN, 0),
                    CreateMouseInput(MOUSEEVENTF_MIDDLEUP, 0)
                });
                break;
            case "Double Click":
                SendMultiClick(2);
                break;
            case "Triple Click":
                SendMultiClick(3);
                break;
            case "Scroll Up":
                SendWheel(vertical: true, delta: 120);
                break;
            case "Scroll Down":
                SendWheel(vertical: true, delta: -120);
                break;
            case "Scroll Left":
                SendWheel(vertical: false, delta: -120);
                break;
            case "Scroll Right":
                SendWheel(vertical: false, delta: 120);
                break;
        }
    }

    public static void LaunchApplication(string target)
    {
        if (string.IsNullOrWhiteSpace(target))
            return;

        try
        {
            Process.Start(new ProcessStartInfo(target.Trim()) { UseShellExecute = true });
        }
        catch
        {
            // Ignore invalid paths
        }
    }

    public static void SendWheel(bool vertical, int delta)
    {
        if (delta == 0)
            return;
        uint flags = vertical ? MOUSEEVENTF_WHEEL : MOUSEEVENTF_HWHEEL;
        SendMouseFlags(flags, unchecked((uint)delta));
    }

    private static void SendMultiClick(int count)
    {
        var list = new List<INPUT>(count * 2);
        for (int i = 0; i < count; i++)
        {
            list.Add(CreateMouseInput(MOUSEEVENTF_LEFTDOWN, 0));
            list.Add(CreateMouseInput(MOUSEEVENTF_LEFTUP, 0));
        }
        SendInputs(list);
    }

    private static void SendMouseFlags(uint flags, uint mouseData)
    {
        SendInputs(new List<INPUT> { CreateMouseInput(flags, mouseData) });
    }

    private static INPUT CreateMouseInput(uint flags, uint mouseData) => new()
    {
        type = INPUT_MOUSE,
        u = new INPUTUNION
        {
            mi = new MOUSEINPUT
            {
                dx = 0,
                dy = 0,
                mouseData = mouseData,
                dwFlags = flags,
                time = 0,
                dwExtraInfo = MouseCoreTag
            }
        }
    };

    private static INPUT CreateKeyInput(ushort vk, bool isKeyUp)
    {
        uint flags = isKeyUp ? KEYEVENTF_KEYUP : 0;
        if (ExtendedKeys.Contains(vk))
            flags |= KEYEVENTF_EXTENDEDKEY;

        ushort scan = (ushort)MapVirtualKey(vk, MAPVK_VK_TO_VSC);

        return new INPUT
        {
            type = INPUT_KEYBOARD,
            u = new INPUTUNION
            {
                ki = new KEYBDINPUT
                {
                    wVk = vk,
                    wScan = scan,
                    dwFlags = flags,
                    time = 0,
                    dwExtraInfo = MouseCoreTag
                }
            }
        };
    }

    private static INPUT CreateUnicodeInput(char ch, bool isKeyUp)
    {
        return new INPUT
        {
            type = INPUT_KEYBOARD,
            u = new INPUTUNION
            {
                ki = new KEYBDINPUT
                {
                    wVk = 0,
                    wScan = ch,
                    dwFlags = KEYEVENTF_UNICODE | (isKeyUp ? KEYEVENTF_KEYUP : 0),
                    time = 0,
                    dwExtraInfo = MouseCoreTag
                }
            }
        };
    }

    private static void SendInputs(List<INPUT> inputs)
    {
        if (inputs.Count == 0)
            return;
        var array = inputs.ToArray();
        SendInput((uint)array.Length, array, Marshal.SizeOf<INPUT>());
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, [In] INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    [DllImport("user32.dll")]
    private static extern short VkKeyScan(char ch);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public INPUTUNION u;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }
}
