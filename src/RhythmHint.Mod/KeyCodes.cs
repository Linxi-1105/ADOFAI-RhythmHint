using System;
using System.Collections.Generic;
using UnityEngine;

namespace RhythmHint;

/// <summary>把设置里写的按键文字（如 "D"、";"、"Space"）转成 Unity 的 KeyCode。</summary>
internal static class KeyCodes
{
    private static readonly Dictionary<string, KeyCode> Symbols = new()
    {
        [";"] = KeyCode.Semicolon,
        [","] = KeyCode.Comma,
        ["."] = KeyCode.Period,
        ["/"] = KeyCode.Slash,
        ["'"] = KeyCode.Quote,
        ["["] = KeyCode.LeftBracket,
        ["]"] = KeyCode.RightBracket,
        ["\\"] = KeyCode.Backslash,
        ["-"] = KeyCode.Minus,
        ["="] = KeyCode.Equals,
        ["`"] = KeyCode.BackQuote,
    };

    private static readonly Dictionary<KeyCode, string> Names = Reverse();

    /// <summary>
    /// 录键时每帧查的键：键盘上的键和鼠标中键、侧键（左右键用来点界面，Esc 用来取消，手柄不算）。
    /// </summary>
    public static readonly KeyCode[] Recordable = Array.FindAll((KeyCode[])Enum.GetValues(typeof(KeyCode)),
        k => k > KeyCode.None && k < KeyCode.JoystickButton0 && k != KeyCode.Mouse0 && k != KeyCode.Mouse1 && k != KeyCode.Escape);

    /// <summary>KeyCode 转成设置里的写法（<see cref="Parse"/> 的反过来）：符号键写符号，数字键写数字，其余写 KeyCode 的名字。</summary>
    public static string Label(KeyCode key) =>
        Names.TryGetValue(key, out var symbol) ? symbol
        : key >= KeyCode.Alpha0 && key <= KeyCode.Alpha9 ? ((char)('0' + (key - KeyCode.Alpha0))).ToString()
        : key.ToString();

    private static Dictionary<KeyCode, string> Reverse()
    {
        var names = new Dictionary<KeyCode, string>();
        foreach (var pair in Symbols)
        {
            names[pair.Value] = pair.Key;
        }

        return names;
    }

    public static KeyCode Parse(string label)
    {
        if (Symbols.TryGetValue(label, out var symbol))
        {
            return symbol;
        }

        if (label.Length == 1 && char.IsDigit(label[0]))
        {
            return KeyCode.Alpha0 + (label[0] - '0');
        }

        return Enum.TryParse<KeyCode>(label, true, out var key) ? key : KeyCode.None;
    }
}
