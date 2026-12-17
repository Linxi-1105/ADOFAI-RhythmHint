using System;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

internal sealed partial class SettingsWindow
{
    // 按物理位置给出整套预设，不受上一套左右手互换或惯用手的影响。
    private static readonly int[] FourKeyPresets =
    {
        0,
        FourKeyFingering.Bit(FourKeyUse.Roll, 1),
        FourKeyFingering.Bit(FourKeyUse.Roll, 0) | FourKeyFingering.Bit(FourKeyUse.Roll, 1),
        FourKeyFingering.Bit(FourKeyUse.Alternate, 0) | FourKeyFingering.Bit(FourKeyUse.Alternate, 1),
        FourKeyFingering.Bit(FourKeyUse.Single, 0) | FourKeyFingering.Bit(FourKeyUse.Single, 1),
    };

    private void FourKeyCard(Settings s)
    {
        _ui.BeginCard("fourKeys", "hand", Lang.T("4K 用指"));
        var top = _ui.Y;
        _ui.Hint(Lang.T("只调整 4K 自动排键。预设同时设置下方六项，分手、双押和长按保持原样。"), 10);
        var mask = s.FourKeyMask;
        ButtonKind Style(int i) => FourKeyPresets[i] == mask ? ButtonKind.Primary : ButtonKind.Normal;
        var preset = _ui.Buttons("fingerPreset", false,
            (Lang.T("原排"), null, Style(0)), (Lang.T("右轮反向"), null, Style(1)),
            (Lang.T("双轮反向"), null, Style(2)), (Lang.T("交替换指"), null, Style(3)),
            (Lang.T("单点换指"), null, Style(4)));
        if (preset >= 0) mask = FourKeyPresets[preset];

        var keys = Array.ConvertAll(KeyBindings.Split(s.KeyLabelsFor(4), 4), KeyBindings.Display);
        string Key(int hand, int finger)
        {
            var key = keys[KeyLayout.Four.Lane(hand, finger)];
            return key.Length == 0 ? "—" : key;
        }

        var head = _ui.Take(30);
        var inner = head.width - 2 * Ui.Pad;
        var titleWidth = Mathf.Min(132, inner * .24f);
        var column = (inner - titleWidth) / 2;
        float Center(int hand) => head.x + Ui.Pad + titleWidth + (hand + .5f) * column;
        for (var hand = 0; hand < 2; hand++)
        {
            var cell = new Rect(Center(hand) - column / 2, head.y, column, head.height);
            Label(cell, hand == 0 ? Lang.T("左手区") : Lang.T("右手区"), 14, Text2, bold: true, anchor: TextAnchor.MiddleCenter);
        }

        Row(FourKeyUse.Single, Lang.T("单点"));
        Row(FourKeyUse.Alternate, Lang.T("交替"));
        Row(FourKeyUse.Roll, Lang.T("轮指"));
        if (mask != s.FourKeyMask) s.FourKeyMask = mask;
        _ui.Mark("fingers4", new Rect(head.x, top, head.width, _ui.Y - top));

        s.AlternateMin4 = 2 + _ui.Choice("altMin4", "swap", Lang.T("交替最短长度"),
            Lang.T("同一句里连续换手达到这个长度，整串用交替指。更短的串用单点指。"),
            s.AlternateMin4 - 2, Lang.T("{0} 音", 2), Lang.T("{0} 音", 3), Lang.T("{0} 音", 4));
        s.AlternateReturns4 = _ui.Choice("return4", "roll", Lang.T("轮指后的回拍"),
            Lang.T("只调整回拍组合中轮指以外的单音。普通轮指后仍按连段判断。"),
            s.AlternateReturns4, Lang.T("单点"), Lang.T("交替"));
        if (s.UseRoll)
        {
            var main = s.LeftHanded ? 0 : 1;
            var use = s.AlternateReturns4 ? FourKeyUse.Alternate : FourKeyUse.Single;
            int Index(FourKeyUse gesture, int hand) => (mask & FourKeyFingering.Bit(gesture, hand)) == 0 ? 0 : 1;
            var last = Index(FourKeyUse.Roll, main);
            _ui.Hint(Lang.T("回拍示例   [{0} {1}]  {2}  {3}", Key(main, 1 - last), Key(main, last),
                Key(1 - main, Index(use, 1 - main)), Key(main, Index(use, main))));
        }
        else
        {
            _ui.Hint(Lang.T("启用「极快时同手轮指」后，轮指顺序和回拍用指生效。"));
        }
        _ui.EndCard();

        void Row(FourKeyUse use, string title)
        {
            string[] Choices(int hand)
            {
                var a = Key(hand, 0);
                var b = Key(hand, 1);
                return use == FourKeyUse.Roll ? new[] { b + " → " + a, a + " → " + b } : new[] { a, b };
            }

            var left = Choices(0);
            var right = Choices(1);
            var available = column - 12;
            var stacked = Mathf.Max(Ui.SegmentedWidth(left), Ui.SegmentedWidth(right)) > available;
            var row = _ui.Take(stacked ? 82 : 44);
            FitLabel(new Rect(row.x + Ui.Pad, row.y, titleWidth - 6, row.height), title, 15, Text);
            for (var hand = 0; hand < 2; hand++)
            {
                var bit = FourKeyFingering.Bit(use, hand);
                var id = "finger4:" + bit;
                var selected = (mask & bit) == 0 ? 0 : 1;
                var labels = hand == 0 ? left : right;
                if (!stacked)
                {
                    var w = Ui.SegmentedWidth(labels);
                    var rect = new Rect(Center(hand) - w / 2, row.y + 4, w, 36);
                    if (_ui.Segmented(id, rect, labels, selected) != selected) mask ^= bit;
                    continue;
                }

                // 长键名或窄窗口下改为上下两项，避免轮指顺序被挤到相邻手区。
                for (var i = 0; i < 2; i++)
                {
                    var rect = new Rect(Center(hand) - available / 2, row.y + 4 + 38 * i, available, 34);
                    var kind = selected == i ? ButtonKind.Primary : ButtonKind.Normal;
                    var label = Ellipsize(labels[i], 14, available - 12, bold: true);
                    if (_ui.Button(id + ":" + i, rect, label, kind: kind) && i != selected) mask ^= bit;
                }
            }
        }
    }
}
