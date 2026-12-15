using System;
using RhythmHint.Core;
using UnityEngine;

namespace RhythmHint;

/// <summary>
/// 设置窗口：按键这一类。左边键数、右边打开设置窗口的快捷键，两列等高；下面整排是键位（点按键框直接按键录入，2026-12-09 起允许录键）；
/// 6K / 8K 从哪一档起用、演示按几键播收在「更多设置」。
/// </summary>
internal sealed partial class SettingsWindow
{
    private void KeysPage(Settings s)
    {
        _ui.BeginColumns("keys");
        _ui.BeginCard("count", "keyboard", Lang.T("键数"), note: Lang.T("自动、6K、8K 为实验性功能"), stretch: true);
        _ui.Point = OverlayPart.Lanes;
        KeyCountRow(s, "keyn");
        _ui.Hint(Lang.T("6K、8K 慢速段以一号键为主，快速连打可用更多手指。各手区的一号、二号可在「排键」页设置。"));
        _ui.EndCard();

        _ui.NextColumn();
        _ui.BeginCard("hotkey", "keyboard", Lang.T("快捷键"), stretch: true);
        _ui.Point = OverlayPart.None;
        _hotkeyPicker.Draw(_ui, s, "hotkey");
        _ui.Hint(Lang.T("也可在 Unity Mod Manager 中打开本窗口。"));
        _ui.EndCard();
        _ui.EndColumns();

        _ui.BeginCard("caps", "keyboard", Lang.T("键位"));
        _ui.Point = OverlayPart.Keys;
        _keyPicker.Draw(_ui, s, "keycaps");
        _ui.EndCard();

        More(Lang.T("6K：{0}，8K：{1}", TierName(s.SixKeysFromTier), TierName(s.EightKeysFromTier)), new[] { "six", "eight", "demokeys" }, () =>
        {
            _ui.Point = OverlayPart.Lanes;
            s.SixKeysFromTier = _ui.SliderInt("six", "gauge", Lang.T("6K 起始档位"), null, s.SixKeysFromTier, 1, 61, 1, TierName);
            s.EightKeysFromTier = _ui.SliderInt("eight", "gauge", Lang.T("8K 起始档位"), null, s.EightKeysFromTier, s.SixKeysFromTier, 61, 1, TierName);
            _ui.Hint(Lang.T("估算难度低于 6K 起始档位或无法估算时使用 4K；使用专属手序时，按该手序的键数显示。"), 6);
            // 自动选键数时演示按几键播另外选（演示谱估出来是 P 档，按难度只会是 4K）；手动选了几键，演示就按几键播
            var preview = Array.IndexOf(KeyLayout.Modes, DemoPlayer.PreviewKeys);
            DemoPlayer.PreviewKeys = KeyLayout.Modes[_ui.Choice("demokeys", "play", Lang.T("演示键数"), Lang.T("选择自动键数时，关卡外的演示按此键数播放。"),
                Mathf.Max(0, preview), "4K", "6K", "8K")];
        });
    }

    /// <summary>
    /// 键数（2026-11-22 用户：按谱面难度动态选择，玩家可以关掉、改难度区间或者直接选几键）：4K，或实验性的自动、6K、8K。
    /// </summary>
    private void KeyCountRow(Settings s, string id)
    {
        var selected = s.AutoKeyCount ? 0 : Array.IndexOf(KeyLayout.Modes, s.KeyCount) + 1;
        var picked = _ui.Choice(id, "keyboard", Lang.T("使用键数"), s.AutoKeyCount ? Lang.T("根据估算难度自动选择") : null, selected,
            Lang.T("自动"), "4K", "6K", "8K");
        if (picked != selected)
        {
            SetKeyCount(s, picked);
        }
    }

    private static string KeyModeName(Settings s) =>
        s.AutoKeyCount ? Lang.Experimental(Lang.T("自动")) : KeyCountText(s.KeyCount);

    /// <summary>0 = 自动，1–3 = 4K、6K、8K。</summary>
    private static void SetKeyCount(Settings s, int choice)
    {
        s.AutoKeyCount = choice == 0;
        if (choice > 0)
        {
            s.KeyCount = KeyLayout.Modes[choice - 1];
        }
    }

    /// <summary>档位名（P1…U20），61 是不用这种键数。</summary>
    private static string TierName(int tier) => tier >= KeyCountChooser.Never ? Lang.T("不使用") : DifficultyTiers.Name(tier);
}
