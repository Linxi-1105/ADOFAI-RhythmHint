using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 设置窗口：详情页的框架。顶上一条：回首页、七类之间切换的分类胶囊、恢复本页默认值；下面能滚动：
/// 从「遇到问题」来时的一句建议、矮标题（图标、名字、说明、当前值），然后是这一类的卡片（各类见 SettingsWindow.Look.cs 等）。
/// 卡片两列并排、底边对齐；不常调的收进底部的「更多设置」，标题行写着当前值，不展开也看得到。
/// </summary>
internal sealed partial class SettingsWindow
{
    private const float TopBarHeight = 56;

    private readonly HashSet<Category> _moreOpen = new(); // 「更多设置」展开了的几类
    private bool _confirmReset;  // 「恢复本页默认值」点了一次、等确认
    private float _confirmUntil;

    private static string Ms(float v) => Mathf.RoundToInt(v).ToString(CultureInfo.InvariantCulture) + " ms";

    private static string Times(float v) => "×" + v.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Percent(float v) => Mathf.RoundToInt(v * 100).ToString(CultureInfo.InvariantCulture) + "%";

    private static string Signed(int ms) => (ms > 0 ? "+" : string.Empty) + ms.ToString(CultureInfo.InvariantCulture) + " ms";

    private void Detail(Settings s, Overlay overlay, Rect body)
    {
        _keyPicker.LevelKeys = overlay.LevelKeys;
        var hue = Info(_category).Color;
        _ui.Hue = hue;
        TopBar(s, overlay, new Rect(body.x, body.y, body.width, TopBarHeight));
        var area = new Rect(body.x, body.y + TopBarHeight, body.width, body.height - TopBarHeight);
        _detailViewHeight = area.height;
        Fill(new Rect(area.x, area.y - 1, area.width, 1), Border);

        // 换页：内容淡入、从下面浮上来 8 像素
        var appear = Motion.Ease("page:in", 1, 0.26f);
        var saved = Alpha;
        Alpha *= appear;
        _ui.Scope = _category + ":";
        var scrollId = "detail:" + _category;
        _ui.BeginScroll(scrollId, area, 28, 22 + ((1 - appear) * 8), _pageChanged);
        _pageChanged = false;
        if (_tip != null)
        {
            TipBar(_tip);
        }

        Hero(s, overlay);
        _ui.Feedback(overlay.Feedback, "reset:" + _category, 0);
        switch (_category)
        {
            case Category.Keys:
                KeysPage(s);
                break;
            case Category.Rules:
                RulesPage(s, overlay);
                break;
            case Category.Custom:
                CustomPage(s, overlay);
                break;
            case Category.Replay:
                ReplayPage(s, overlay);
                break;
            case Category.Calib:
                CalibPage(s);
                break;
            case Category.General:
                GeneralPage(s, overlay);
                break;
            default:
                LookPage(s);
                break;
        }

        _ui.Point = OverlayPart.None;
        _ui.EndScroll(28);
        if (_scrollPending && _ui.FlashContentY is { } y)
        {
            _ui.ScrollTo(scrollId, y - 150); // 要闪的那一行停在可见区上部，上面留一点看得到它属于哪张卡片
            _scrollPending = false;
        }

        _ui.Scope = string.Empty;
        Alpha = saved;
    }

    /// <summary>顶栏：「全部设置」回首页、各类的胶囊（当前这一类用它的颜色填上）、右边恢复本页默认值（专属手序没有可恢复的设置，不显示）。</summary>
    private void TopBar(Settings s, Overlay overlay, Rect bar)
    {
        Fill(bar, Surface);
        var back = Lang.T("全部设置");
        var bw = Measure(back, 14, Face.Body, true).x + 44;
        var backRect = new Rect(bar.x + 14, bar.y + 10, bw, 36);
        if (_ui.Click(backRect))
        {
            GoHome();
        }

        var hover = _ui.Hover("back", backRect);
        Fill(backRect, With(Surface3, hover), 9);
        Icon(new Vector2(backRect.x + 17, backRect.center.y), 16, "right", Mix(Text2, Text, hover), 180);
        Label(new Rect(backRect.x + 31, backRect.y, bw - 31, 36), back, 14, Mix(Text2, Text, hover), bold: true);

        var right = bar.xMax - 14;
        var reset = ResetAction(s);
        if (reset != null)
        {
            right = ResetButton(overlay, new Rect(bar.x, bar.y + 10, right - bar.x, 36), reset) - 14;
        }

        Fill(new Rect(backRect.xMax + 12, bar.y + 18, 1, 20), Border2);
        Pills(new Rect(backRect.xMax + 25, bar.y + 10, right - backRect.xMax - 25, 36));
    }

    /// <summary>分类胶囊：放得下时带图标，放不下时只写名字。</summary>
    private void Pills(Rect room)
    {
        var withIcon = 0f;
        var plain = 0f;
        foreach (var c in Categories)
        {
            var w = Measure(Info(c).Title, 13, Face.Body, true).x;
            withIcon += w + 44 + 6;
            plain += w + 24 + 6;
        }

        var icons = withIcon - 6 <= room.width;
        var x = room.x;
        foreach (var c in Categories)
        {
            var (icon, title, _, color) = Info(c);
            var tw = Measure(title, 13, Face.Body, true).x;
            var r = new Rect(x, room.y, tw + (icons ? 44 : 24), room.height);
            x = r.xMax + 6;
            if (r.xMax > room.xMax + 0.5f)
            {
                break;
            }

            if (_ui.Click(r) && c != _category)
            {
                Open(c, null);
            }

            var on = Motion.Ease("pill:" + c, c == _category ? 1 : 0, 0.18f);
            var hover = _ui.Hover("pill" + c, r);
            Fill(r, Mix(With(Surface3, hover * 0.8f), With(color, 0.17f), on), 18);
            if (on > 0.01f)
            {
                Stroke(r, With(color, 0.55f * on), 1, 18);
            }

            var tx = r.x + 12;
            if (icons)
            {
                Icon(new Vector2(r.x + 20, r.center.y), 15, icon, Mix(Mix(Text3, Text2, hover), color, on));
                tx += 20;
            }

            Label(new Rect(tx, r.y, tw + 4, r.height), title, 13, Mix(Mix(Text2, Text, hover), Color.Lerp(color, Color.white, 0.3f), on), bold: true);
        }
    }

    /// <summary>这一类的「恢复本页默认值」做什么；没有可恢复的为 null。</summary>
    private Action? ResetAction(Settings s) => _category switch
    {
        Category.Look => s.ResetDisplay,
        Category.Keys => () => ResetKeysPage(s),
        Category.Rules => () => { _keyPicker.Close(); s.ResetFingering(); }
        ,
        Category.Replay => s.ResetReplay,
        Category.Calib => s.ResetPreview,
        Category.General => s.ResetGeneral,
        _ => null,
    };

    /// <summary>按键这一类恢复默认值：键位和快捷键回到默认，正在录的键一起停下。</summary>
    private void ResetKeysPage(Settings s)
    {
        s.ResetKeys();
        _keyPicker.Close();
        _hotkeyPicker.Close();
    }

    /// <summary>
    /// 恢复本页默认值：点一次变成红色的确认按钮（底下一道 3 秒倒计时条），3 秒内再点才恢复，免得误点把调好的设置清掉。返回按钮左边界。
    /// </summary>
    private float ResetButton(Overlay overlay, Rect room, Action reset)
    {
        var confirming = _confirmReset && Time.unscaledTime < _confirmUntil;
        var label = confirming ? Lang.T("再次点击确认恢复") : Lang.T("恢复本页默认值");
        var icon = confirming ? "alert" : "reset";
        var bw = Ui.ButtonWidth(label, icon);
        var button = new Rect(room.xMax - bw, room.y, bw, room.height);
        if (_ui.Button("reset", button, label, icon, confirming ? ButtonKind.Danger : ButtonKind.Ghost))
        {
            if (confirming)
            {
                reset();
                _confirmReset = false;
                overlay.Feedback.Show("reset:" + _category, Lang.M("已恢复本页默认值。"), false, Time.unscaledTime);
            }
            else
            {
                _confirmReset = true;
                _confirmUntil = Time.unscaledTime + 3f;
            }
        }

        if (confirming)
        {
            var left = Mathf.Clamp01((_confirmUntil - Time.unscaledTime) / 3f);
            Fill(new Rect(button.x + 8, button.yMax - 4, (button.width - 16) * left, 2), new Color(1f, 0.48f, 0.48f), 1);
        }

        return button.x;
    }

    /// <summary>从「遇到问题」跳过来时顶上的一句建议：浅色底、左边一道主色竖条、灯泡图标。</summary>
    private void TipBar(string tip)
    {
        var w = _ui.Width - 60;
        var h = Mathf.Max(44, WrappedHeight(tip, 14, w) + 22);
        var r = _ui.Take(h);
        Fill(r, With(_ui.Hue, 0.12f), 10);
        Fill(new Rect(r.x, r.y, 3, r.height), _ui.Hue, new Vector4(10, 0, 0, 10));
        Icon(new Vector2(r.x + 24, r.y + 22), 17, "bulb", _ui.HueLight);
        Label(new Rect(r.x + 44, r.y + 11, w, h - 22), tip, 14, Text, wrap: true, anchor: TextAnchor.UpperLeft);
        _ui.Gap(14);
    }

    /// <summary>矮标题：彩色图标块、名字（试验性的带标签）、一句说明、「修改即时生效」，右边几颗当前值。</summary>
    private void Hero(Settings s, Overlay overlay)
    {
        var (icon, title, sub, hue) = Info(_category);
        var chips = HeroChips(s, overlay);
        // 回放页右上角放打开回放文件夹（见 SettingsWindow.Replay.cs），排键页放重新排键（2026-12-13 示意页定）
        var rebuild = Lang.T("重新排键");
        var rebuildW = Ui.ButtonWidth(rebuild, "refresh");
        var chipsW = _category switch { Category.Replay => ReplayHeroWidth(), Category.Rules => rebuildW + 12, _ => 0f };
        foreach (var chip in chips)
        {
            chipsW += Ui.ChipWidth(chip) + 8;
        }

        var r = _ui.Take(72);
        var tile = new Rect(r.x, r.y + 8, 54, 54);
        Fill(tile, With(hue, 0.16f), 14);
        Stroke(tile, With(hue, 0.3f), 1, 14);
        Icon(tile.center, 26, icon, Color.Lerp(hue, Color.white, 0.15f));
        var textX = tile.xMax + 16;
        var textW = r.width - (textX - r.x) - chipsW - 12;
        Label(new Rect(textX, r.y + 2, textW, 32), title, 25, Text, Face.Display, true);
        if (_category == Category.Replay)
        {
            Ui.Tag(new Vector2(textX + Measure(title, 25, Face.Display, true).x + 12, r.y + 9), Lang.T("试验性"), Warn);
        }

        var live = _category is Category.Look or Category.Keys or Category.Rules or Category.Calib;
        var line = live ? Lang.T("修改即时生效，可在后方的提示画面中查看效果。") : sub;
        Icon(new Vector2(textX + 7, r.y + 50), 13, live ? "check" : "info", live ? Ok : Text3);
        Label(new Rect(textX + 20, r.y + 38, textW - 20, 24), Ellipsize(line, 13, textW - 20), 13, live ? Mix(Ok, Text2, 0.35f) : Text3);

        var x = r.xMax - chipsW + 8;
        foreach (var chip in chips)
        {
            x += Ui.Chip(new Vector2(x, r.y + 24), chip) + 8;
        }

        if (_category == Category.Replay)
        {
            ReplayHeroTools(new Rect(r.xMax - chipsW, r.y, chipsW, r.height));
        }
        else if (_category == Category.Rules)
        {
            var button = new Rect(r.xMax - rebuildW, r.y + 19, rebuildW, 34);
            _ui.Mark("rebuild", button); // 搜索「重新排键」跳过来时闪这里
            if (_ui.Button("rebuild", button, rebuild, "refresh"))
            {
                overlay.RequestRebuild();
            }
        }

        _ui.Gap(18);
    }

    /// <summary>矮标题右边的当前值。</summary>
    private string[] HeroChips(Settings s, Overlay overlay) => _category switch
    {
        Category.Look => new[] { NoteStyleName(s), LanesSideName(s), Times(s.LaneSpeed) },
        Category.Keys => new[] { s.AutoKeyCount ? Lang.T("自动") : s.KeyCount + "K", KeyBindings.Display(s.SettingsHotkey) },
        Category.Rules => new[] { s.LeftHanded ? Lang.T("左手") : Lang.T("右手"), Ms(s.ResetWindowMs), AccentTag(s) }.Where(c => c.Length > 0).ToArray(),
        Category.Calib => new[] { Signed(s.VisualOffsetMs) },
        Category.General => new[] { LanguageName(s), Main.Mod.Info.Version },
        _ => Array.Empty<string>(),
    };

    /// <summary>
    /// 「更多设置 · N 项」：不常调的收在每一类底部，标题行写着当前值；从搜索、遇到问题跳到里面的某一项时自动展开。
    /// </summary>
    private void More(string summary, string[] ids, Action items)
    {
        var open = _moreOpen.Contains(_category);
        if (!open && _ui.Flashing(ids))
        {
            open = true;
            _moreOpen.Add(_category);
        }

        _ui.BeginCard("more");
        var now = FoldHeader("more", "sliders", Lang.T("更多设置 · {0} 项", ids.Length), summary, open);
        if (now != open)
        {
            if (now)
            {
                _moreOpen.Add(_category);
            }
            else
            {
                _moreOpen.Remove(_category);
            }
        }

        if (_ui.BeginFold("more", now))
        {
            Fill(new Rect(_ui.X + 1, _ui.Y, _ui.Width - 2, 1), With(Color.white, 0.045f));
            items();
            _ui.Gap(6);
        }

        _ui.EndFold();
        _ui.EndCard();
    }

    /// <summary>
    /// 折叠段的标题行：图标、名字、灰色的一句摘要（写当前值）、右边转动的箭头。点一下展开或收起，返回新的状态。
    /// </summary>
    private bool FoldHeader(string id, string icon, string title, string summary, bool open)
    {
        var head = _ui.Take(56);
        if (_ui.Click(head))
        {
            open = !open;
        }

        var hover = _ui.Hover(id, head);
        Fill(new Rect(head.x + 1, head.y + 1, head.width - 2, head.height - 2), With(Color.white, 0.02f * hover), 11);
        Icon(new Vector2(head.x + Ui.Pad + 8, head.center.y), 17, icon, Text3);
        var tw = Measure(title, 14, Face.Body, true).x;
        Label(new Rect(head.x + Ui.Pad + 26, head.y, tw + 4, head.height), title, 14, Text2, bold: true);
        var room = head.width - (Ui.Pad * 2) - 26 - tw - 16 - 30;
        Label(new Rect(head.x + Ui.Pad + 26 + tw + 14, head.y, room, head.height), Ellipsize(summary, 13, room), 13, Text3);
        var turn = Motion.Ease("fold:" + _category + ":" + id + ":chev", open ? 180 : 0, 0.25f);
        Icon(new Vector2(head.xMax - Ui.Pad - 9, head.center.y), 18, "chev", Mix(Text3, Text, hover), turn);
        return open;
    }

    /// <summary>
    /// 一排等宽等高的选项卡片（音符样式、排法、向导的各种选择），卡片里可带一张小图。返回被点的下标，没点为 -1。
    /// id 同时是这一排在搜索、遇到问题里的名字（闪烁、悬停时描出后方部件）。
    /// </summary>
    private int Options(string id, (string Title, string? Tag, string Desc, Action<Rect>? Art, bool Selected)[] items, float artHeight,
        float inset = Ui.Pad, int perRow = 0)
    {
        const float gap = 12;
        var n = perRow > 0 ? perRow : items.Length;
        var w = (_ui.Width - (inset * 2) - (gap * (n - 1))) / n;
        var h = 0f;
        foreach (var item in items)
        {
            h = Mathf.Max(h, Ui.OptionHeight(w, item.Desc, artHeight));
        }

        var clicked = -1;
        var top = _ui.Y;
        for (var i = 0; i < items.Length; i += n)
        {
            var row = _ui.Take(h + 8);
            for (var k = 0; k < n && i + k < items.Length; k++)
            {
                var o = items[i + k];
                var r = new Rect(row.x + inset + (k * (w + gap)), row.y + 4, w, h);
                var tagColor = o.Tag == Lang.T("试验性") ? Warn : _ui.HueLight;
                if (_ui.Option(id + (i + k), r, o.Selected, o.Title, o.Tag, tagColor, o.Desc, artHeight, o.Art))
                {
                    clicked = i + k;
                }
            }
        }

        _ui.Mark(id, new Rect(_ui.X, top, _ui.Width, _ui.Y - top));
        return clicked;
    }

    private static string NoteStyleName(Settings s) => s.ArrowNotes ? Lang.T("箭头") : s.BallNotes ? Lang.T("圆形") : Lang.T("横条");

    private static string LanesSideName(Settings s) => s.LanesInCenter ? Lang.T("中间") : s.LanesOnRight ? Lang.T("右边") : Lang.T("左边");

    private static string LanguageName(Settings s)
    {
        foreach (var language in Languages.All)
        {
            if (language.Code == s.Language)
            {
                return language.Name;
            }
        }

        return Lang.T("跟随游戏");
    }
}
