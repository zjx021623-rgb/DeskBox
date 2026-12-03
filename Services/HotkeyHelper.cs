using System;
using System.Collections.Generic;
using System.Windows.Input;

namespace DeskBox.Services;

public static class HotkeyHelper
{
    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_WIN = 0x0008;
    public const uint MOD_NOREPEAT = 0x4000;

    public const uint DefaultModifiers = MOD_ALT;
    public const uint DefaultKey = 0x20; // VK_SPACE

    private static readonly HashSet<Key> ModifierOnlyKeys = new()
    {
        Key.LeftCtrl, Key.RightCtrl,
        Key.LeftAlt, Key.RightAlt,
        Key.LeftShift, Key.RightShift,
        Key.LWin, Key.RWin,
        Key.System
    };

    private static readonly HashSet<Key> ForbiddenMainKeys = new()
    {
        Key.Escape, Key.Enter, Key.Return, Key.Tab,
        Key.CapsLock, Key.NumLock, Key.Scroll,
        Key.None, Key.DeadCharProcessed
    };

    public static bool TryCaptureHotkey(
        Key rawKey,
        Key systemKey,
        ModifierKeys wpfModifiers,
        out uint win32Modifiers,
        out uint win32Vk,
        out string? error)
    {
        win32Modifiers = 0;
        win32Vk = 0;
        error = null;

        Key key = rawKey == Key.System ? systemKey : rawKey;
        if (ModifierOnlyKeys.Contains(key))
            return false;

        if (ForbiddenMainKeys.Contains(key))
        {
            error = $"不支持将 {key} 作为全局热键主键，请选择其他按键。";
            return false;
        }

        if ((wpfModifiers & ModifierKeys.Control) != 0) win32Modifiers |= MOD_CONTROL;
        if ((wpfModifiers & ModifierKeys.Alt) != 0) win32Modifiers |= MOD_ALT;
        if ((wpfModifiers & ModifierKeys.Shift) != 0) win32Modifiers |= MOD_SHIFT;
        if ((wpfModifiers & ModifierKeys.Windows) != 0) win32Modifiers |= MOD_WIN;

        if (win32Modifiers == 0)
        {
            error = "请至少搭配一个修饰键（Ctrl / Alt / Shift / Win），禁止录制单键。";
            return false;
        }

        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk <= 0)
        {
            error = "无法识别该按键，请尝试其他组合键。";
            return false;
        }

        win32Vk = (uint)vk;
        return true;
    }

    public static string FormatHotkey(uint modifiers, uint vk)
    {
        if (modifiers == 0 || vk == 0)
            return "未设置";

        var parts = new List<string>();
        if ((modifiers & MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((modifiers & MOD_ALT) != 0) parts.Add("Alt");
        if ((modifiers & MOD_SHIFT) != 0) parts.Add("Shift");
        if ((modifiers & MOD_WIN) != 0) parts.Add("Win");

        var key = KeyInterop.KeyFromVirtualKey((int)vk);
        parts.Add(FormatKeyName(key, vk));
        return string.Join(" + ", parts);
    }

    private static string FormatKeyName(Key key, uint vk)
    {
        if (key >= Key.D0 && key <= Key.D9)
            return ((char)('0' + (key - Key.D0))).ToString();

        return key switch
        {
            Key.Space => "Space",
            Key.OemTilde => "~",
            Key.OemMinus => "-",
            Key.OemPlus => "=",
            Key.OemOpenBrackets => "[",
            Key.OemCloseBrackets => "]",
            Key.OemPipe => "\\",
            Key.OemSemicolon => ";",
            Key.OemQuotes => "'",
            Key.OemComma => ",",
            Key.OemPeriod => ".",
            Key.OemQuestion => "/",
            Key.None => $"VK_{vk:X2}",
            _ => key.ToString()
        };
    }
}
