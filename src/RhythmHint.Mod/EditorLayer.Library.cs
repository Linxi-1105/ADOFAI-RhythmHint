using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 曲库（示意页 v2 第 1 页，用户：「尤其是这个页面」）：一屏只有一个主角——选中的这一关。左边滚轮式列表（选中的一行放大、亮起，越远越淡），
/// 右边大封面（关卡的试听图；没有时用这一关的颜色画出轨道）、大标题、几个数字、本关手序卡片和唯一的主按钮「开始编辑」。
/// 两个分页：最近编辑（现在所在的关卡排第一）、自制关卡（文档里的 Worlds 和创意工坊订阅的）。
/// </summary>
internal sealed partial class EditorLayer
{
    private const string SearchField = "rh-ed-search";
    private const float RowStep = 84;

    private IReadOnlyList<RecentLevel> _recent = Array.Empty<RecentLevel>();
    private readonly List<LibEntry> _entries = new();
    private int _libTab;
    private int _libSelected;
    private string _libQuery = string.Empty;
    private string _entriesKey = "\0";
    private string? _libCard;        // 选中的手序卡片：文件名；空串是新建；null 是游戏会用的那份
    private float _filesAt = float.NegativeInfinity; // 上次按歌分组手序文件的时间（列目录要读盘，两秒最多一次）
    private Dictionary<string, List<FingeringCandidate>> _filesBySong = new();
    private string _heroFor = string.Empty;
    private bool _focusSearch;
    private float _lastRowClick;
    private int _lastRowIndex = -1;

    /// <summary>列表里的一关：关卡文件（官方关卡是编号）、显示的名字、曲库里读到的信息（最近编辑里不在曲库的为 null）。</summary>
    private sealed class LibEntry
    {
        public LibEntry(string path, string song, string artist, LibraryLevel? level, bool current)
        {
            Path = path;
            Song = song.Length > 0 ? song : System.IO.Path.GetFileNameWithoutExtension(path);
            Artist = artist;
            Level = level;
            Current = current;
            SongKey = CustomFingering.SongKey(song, artist);
        }

        public string Path { get; }

        public string Song { get; }

        public string Artist { get; }

        public LibraryLevel? Level { get; }

        public bool Current { get; }

        public string SongKey { get; }

        public string Charter => Level?.Header.Charter ?? string.Empty;
    }

    private void ShowLibrary()
    {
        _page = Page.Library;
        _player.Stop();
        _library.Refresh();
        try
        {
            _recent = new EditRecent(EditSession.RecentFile).Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _recent = Array.Empty<RecentLevel>();
        }

        _entriesKey = "\0";
        if (_recent.Count == 0 && _session == null)
        {
            _libTab = 1;
        }
    }

    private void LibraryChanged() => _entriesKey = "\0";

    /// <summary>按分页和搜索词列出这一页的关卡（变了才重排）。</summary>
    private void BuildEntries()
    {
        var current = CurrentLevelEntry();
        var key = _libTab + "|" + _libQuery + "|" + _library.Levels.Count + "|" + _recent.Count + "|" + (current?.Path ?? string.Empty);
        if (key == _entriesKey)
        {
            return;
        }

        var selectedPath = _libSelected >= 0 && _libSelected < _entries.Count ? _entries[_libSelected].Path : current?.Path;
        _entriesKey = key;
        _entries.Clear();
        if (_libTab == 0)
        {
            if (current != null)
            {
                _entries.Add(current);
            }

            foreach (var r in _recent)
            {
                if (current == null || !SamePath(r.LevelPath, current.Path))
                {
                    _entries.Add(new LibEntry(r.LevelPath, r.Song, r.Artist, _library.Find(r.LevelPath), false));
                }
            }
        }
        else
        {
            foreach (var level in _library.Levels)
            {
                _entries.Add(new LibEntry(level.Path, level.Header.Song, level.Header.Artist, level, current != null && SamePath(level.Path, current.Path)));
            }
        }

        if (_libQuery.Trim().Length > 0)
        {
            var q = _libQuery.Trim();
            _entries.RemoveAll(e => !(Has(e.Song, q) || Has(e.Artist, q) || Has(e.Charter, q)));
        }

        var found = selectedPath != null ? _entries.FindIndex(e => SamePath(e.Path, selectedPath)) : -1;
        _libSelected = found >= 0 ? found : 0;
        Motion.Set("ed:wheel", _libSelected);

        static bool Has(string text, string q) => text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>现在所在的关卡（打开编辑器时在关卡里）：排在最近编辑第一个。</summary>
    private LibEntry? CurrentLevelEntry()
    {
        var snapshot = Main.Overlay?.Current.Snapshot;
        if (snapshot == null || !GameReader.TryGetLevel(out _, out _) || OutsideLevel())
        {
            return null;
        }

        var path = LevelPathNow();
        return path.Length == 0 ? null : new LibEntry(path, snapshot.Info.Song, snapshot.Info.Artist, _library.Find(path), true);
    }

    private void LibraryKeys()
    {
        if (Pressed(KeyCode.UpArrow))
        {
            MoveSelection(-1);
        }
        else if (Pressed(KeyCode.DownArrow))
        {
            MoveSelection(1);
        }
        else if (Pressed(KeyCode.Return) || Pressed(KeyCode.KeypadEnter))
        {
            if (_libSelected >= 0 && _libSelected < _entries.Count)
            {
                StartEdit(_entries[_libSelected]);
            }
        }
        else if (Pressed(KeyCode.Tab))
        {
            _libTab = 1 - _libTab;
        }
        else if (Ctrl && Pressed(KeyCode.F))
        {
            _focusSearch = true;
        }
    }

    private void MoveSelection(int delta)
    {
        if (_entries.Count == 0)
        {
            return;
        }

        _libSelected = Mathf.Clamp(_libSelected + delta, 0, _entries.Count - 1);
        _libCard = null;
    }

    private void LibraryPage(Rect whole)
    {
        BuildEntries();
        var entry = _libSelected >= 0 && _libSelected < _entries.Count ? _entries[_libSelected] : null;
        if (entry?.Level != null)
        {
            LevelLibrary.LoadCover(entry.Level);
        }

        var hue = entry?.Level?.Hue ?? (entry != null ? LevelLibrary.NameHue(entry.Song + entry.Artist) : Accent);
        Wash(whole, EaseColor("ed:lhue", hue), EaseColor("ed:lhue2", Purple), 0);
        if (entry?.Level?.Cover is { } backdrop)
        {
            // 封面铺满右边当背景（很淡、再压一层暗色），代替实时模糊
            var a = Alpha;
            Alpha = a * 0.16f;
            var size = Mathf.Max(whole.width * 0.7f, whole.height * 1.2f);
            Picture(new Rect(whole.xMax - size * 0.85f, whole.center.y - (size / 2), size, size), backdrop);
            Alpha = a;
            FadeUp(new Rect(whole.x, whole.y, whole.width, whole.height), With(Base, 0.55f));
        }

        LibraryHeader(new Rect(60, 34, whole.width - 120, 52));
        var listW = Mathf.Min(560, whole.width * 0.32f);
        WheelList(new Rect(60, 120, listW, whole.height - 200));
        var heroX = 60 + listW + 70;
        if (entry != null)
        {
            Hero(entry, new Rect(heroX, 150, whole.width - heroX - 60, whole.height - 220));
        }
        else
        {
            EmptyLibrary(new Rect(heroX, 150, whole.width - heroX - 60, whole.height - 220));
        }

        Legend(new Rect(60, whole.height - 52, listW, 24));
    }

    private void LibraryHeader(Rect r)
    {
        Logo(new Rect(r.x, r.y + 12, 30, 26), 0.4f);
        Label(new Rect(r.x + 44, r.y + 6, 200, 40), Lang.T("手序编辑器"), 18, Text, Face.Display);
        var x = r.x + 44 + Measure(Lang.T("手序编辑器"), 18, Face.Display).x + 56;
        var tabs = new[] { (Lang.T("最近编辑"), _recent.Count + (CurrentLevelEntry() != null ? 1 : 0)), (Lang.T("自制关卡"), _library.Levels.Count) };
        for (var i = 0; i < tabs.Length; i++)
        {
            var (label, count) = tabs[i];
            var lw = Measure(label, 15, Face.Body, true).x;
            var cw = Measure(count.ToString(), 12, Face.Mono).x;
            var tr = new Rect(x, r.y + 8, lw + cw + 10, 36);
            var on = _libTab == i;
            var hover = _ui.Hover("ltab" + i, tr);
            Label(new Rect(tr.x, tr.y, lw + 4, tr.height), label, 15, on ? Text : Mix(Text3, Text2, hover), bold: on);
            Label(new Rect(tr.x + lw + 6, tr.y + 2, cw + 4, tr.height), count.ToString(), 12, Text3, Face.Mono);
            if (_ui.Click(tr))
            {
                _libTab = i;
                _libCard = null;
            }

            x = tr.xMax + 34;
        }

        // 选中的分页下面一道带光的线，弹簧滑过去
        var target = _libTab == 0 ? r.x + 44 + Measure(Lang.T("手序编辑器"), 18, Face.Display).x + 56 : x - 34 - (Measure(tabs[1].Item1, 15, Face.Body, true).x + Measure(tabs[1].Item2.ToString(), 12, Face.Mono).x + 10);
        var uw = Measure(tabs[_libTab].Item1, 15, Face.Body, true).x;
        var ux = Motion.Reduced ? target : Motion.Spring("ed:ltabx", target, 4, 0.75f); // 精简动效时下划线直接到位
        Glow(new Rect(ux - 10, r.y + 40, uw + 20, 14), With(Ok, 0.45f));
        Fill(new Rect(ux, r.y + 45, uw, 3), Ok, 2);

        // 右边：搜索、返回游戏
        var back = Lang.T("返回游戏");
        var bw = Ui.ButtonWidth(back, null) + 44;
        var br = new Rect(r.xMax - bw, r.y + 8, bw, 38);
        if (_ui.Button("lback", br, back, null, ButtonKind.Ghost))
        {
            Close();
        }

        KeyHint(new Rect(br.x + 6, br.y + 9, 36, 20), "Esc", Text3);
        var search = new Rect(br.x - 400, r.y + 6, 380, 42);
        var focused = GUI.GetNameOfFocusedControl() == SearchField;
        Fill(search, With(Color.white, focused ? 0.07f : 0.045f), 14);
        Stroke(search, focused ? With(Ok, 0.7f) : With(Color.white, 0.07f), 1, 14);
        Icon(new Vector2(search.x + 22, search.center.y), 16, "search", Text3);
        if (_libQuery.Length == 0 && !focused)
        {
            Label(new Rect(search.x + 42, search.y, 260, search.height), Lang.T("搜索曲名、曲师或谱师"), 14, Text3);
        }

        if (_focusSearch && Event.current.type == EventType.Repaint)
        {
            _focusSearch = false;
            GUI.FocusControl(SearchField);
        }

        var q = _ui.TextField(SearchField, new Rect(search.x + 42, search.y, search.width - 110, search.height), _libQuery, 14, out _);
        if (q != _libQuery)
        {
            _libQuery = q;
        }

        KeyHint(new Rect(search.xMax - 62, search.y + 11, 50, 20), "Ctrl F", Text3);
    }

    private void WheelList(Rect r)
    {
        if (_entries.Count == 0)
        {
            return;
        }

        var e = Event.current;
        if (e.type == EventType.ScrollWheel && _ui.Interactive && r.Contains(e.mousePosition))
        {
            MoveSelection(e.delta.y > 0 ? 1 : -1);
            e.Use();
        }

        var wheel = Motion.Reduced ? _libSelected : Motion.Spring("ed:wheel", _libSelected, 3.2f, 0.85f); // 精简动效时列表直接跳到选中的一行
        var centerY = r.y + (r.height * 0.46f);
        var first = Mathf.Max(0, Mathf.FloorToInt(wheel - (r.height / RowStep / 2) - 1));
        var last = Mathf.Min(_entries.Count - 1, Mathf.CeilToInt(wheel + (r.height / RowStep / 2) + 1));
        for (var i = first; i <= last; i++)
        {
            var d = i - wheel;
            var y = centerY + (d * RowStep) + (d > 0 ? 22 : d < 0 ? -22 : 0) * Mathf.Clamp01(Mathf.Abs(d));
            var fade = Mathf.Clamp01(1 - (Mathf.Abs(d) * 0.2f));
            if (y < r.y - 40 || y > r.yMax + 40 || fade <= 0.05f)
            {
                continue;
            }

            var indent = Mathf.Abs(d) * Mathf.Abs(d) * 6;
            var selected = i == _libSelected;
            var focus = Mathf.Clamp01(1 - Mathf.Abs(d));
            var h = Mathf.Lerp(76, 124, focus);
            var row = new Rect(r.x + indent, y - (h / 2), r.width - indent, h);
            var saved = Alpha;
            Alpha = saved * fade;
            Row(_entries[i], row, focus, selected);
            Alpha = saved;
            if (_ui.Click(row))
            {
                if (_lastRowIndex == i && Time.unscaledTime - _lastRowClick < 0.35f)
                {
                    StartEdit(_entries[i]);
                }
                else if (i != _libSelected)
                {
                    _libSelected = i;
                    _libCard = null;
                }

                _lastRowClick = Time.unscaledTime;
                _lastRowIndex = i;
            }
        }
    }

    private void Row(LibEntry entry, Rect row, float focus, bool selected)
    {
        var hue = entry.Level?.Hue ?? LevelLibrary.NameHue(entry.Song + entry.Artist);
        if (focus > 0.02f)
        {
            var a = Alpha;
            Alpha = a * focus;
            Shadow(row, 18, 0.4f, 6);
            Gradient(row, Color.Lerp(hue, Base, 0.55f), Color.Lerp(hue, Base, 0.88f), 18);
            Stroke(row, With(Color.white, 0.12f), 1, 18);
            Fill(new Rect(row.x - 1, row.y + 18, 4, row.height - 36), Color.white, 2);
            Alpha = a;
        }

        var badge = Mathf.Lerp(40, 60, focus);
        var center = new Vector2(row.x + 24 + (badge / 2), row.center.y);
        DifficultyCircle(center, badge / 2, entry.Level?.Header.Difficulty ?? 0, hue);
        var tx = center.x + (badge / 2) + 18;
        var size = focus > 0.5f ? 25 : 15;
        var face = focus > 0.5f ? Face.Display : Face.Body;
        var tw = row.xMax - tx - 150;
        Label(new Rect(tx, row.center.y - (focus > 0.5f ? 26 : 20), tw, 34), Ellipsize(entry.Song, size, tw, face, true), size, Text, face, true);
        var sub = entry.Current ? Lang.T("{0}　当前关卡", entry.Artist) : entry.Artist;
        Label(new Rect(tx, row.center.y + (focus > 0.5f ? 8 : 4), tw, 20), Ellipsize(sub, 13, tw), 13, Text3);

        var status = Status(entry);
        if (status.Text.Length > 0)
        {
            var sw = Measure(status.Text, 12).x;
            Circle(new Vector2(row.xMax - 30 - (focus > 0.5f ? sw + 12 : 0), row.center.y), 4, status.Color);
            if (focus > 0.5f)
            {
                Label(new Rect(row.xMax - 24 - sw, row.y, sw + 4, row.height), status.Text, 12, Text3);
            }
        }
    }

    /// <summary>行尾的小圆点：有专属手序（绿）、有没保存的进度（橙，只认得出这次运行打开过的关卡）。</summary>
    private (string Text, Color Color) Status(LibEntry entry)
    {
        if (_session != null && entry.Current && _session.Dirty)
        {
            return (Lang.T("有未保存的修改"), Accent);
        }

        return CardsFor(entry).Count > 0 ? (Lang.T("有专属手序"), Ok) : (string.Empty, Ok);
    }

    /// <summary>难度圆章：关卡设置里的难度（1–10），颜色越难越红。</summary>
    private static void DifficultyCircle(Vector2 c, float radius, int difficulty, Color hue)
    {
        var color = difficulty <= 0 ? hue : Color.HSVToRGB(Mathf.Lerp(0.38f, 0f, Mathf.Clamp01((difficulty - 1) / 9f)), 0.62f, 0.92f);
        Circle(c, radius, Color.Lerp(color, Base, 0.35f));
        Circle(c, radius - 2, Color.Lerp(color, Base, 0.65f));
        var text = difficulty > 0 ? difficulty.ToString() : "?";
        Label(new Rect(c.x - radius, c.y - radius, radius * 2, radius * 2), text, radius > 24 ? 18 : 15, Text, Face.Mono, true, TextAnchor.MiddleCenter);
    }

    /// <summary>手序文件夹里认得出是这首歌的手序（按曲师和曲名比）。文件每帧每行都要问，文件夹两秒最多读一次。</summary>
    private List<FingeringCandidate> CardsFor(LibEntry entry)
    {
        if (Time.unscaledTime - _filesAt > 2 && Main.Overlay != null)
        {
            _filesAt = Time.unscaledTime;
            var files = Main.Overlay.Fingerings.EditorFiles();
            _filesBySong = files.GroupBy(f => CustomFingering.SongKey(f.File.Song, f.File.Artist)).ToDictionary(g => g.Key, g => g.ToList());
        }

        return _filesBySong.TryGetValue(entry.SongKey, out var list) && entry.SongKey != "|" ? list : new List<FingeringCandidate>();
    }

    private void Hero(LibEntry entry, Rect r)
    {
        if (_heroFor != entry.Path)
        {
            _heroFor = entry.Path;
            Motion.Set("ed:hero", 0); // 换了一关：右边从下面浮上来、淡入
        }

        var enter = Motion.Ease("ed:hero", 1, 0.4f);
        var rise = Motion.Move((1 - enter) * 16);
        var saved = Alpha;
        Alpha = saved * Mathf.Clamp01(enter * 1.4f);
        var coverSize = Mathf.Min(340, r.width * 0.34f);
        var cover = new Rect(r.x, r.y + rise, coverSize, coverSize);
        Cover(entry, cover);

        var x = cover.xMax + 48;
        var w = r.xMax - x;
        var y = cover.y + 6;
        var header = entry.Level?.Header;
        if (header != null && header.Difficulty > 0)
        {
            Ui.Tag(new Vector2(x, y), Lang.T("关卡难度 {0}", header.Difficulty), Gold);
        }

        if (entry.Current)
        {
            Ui.Tag(new Vector2(x + (header != null && header.Difficulty > 0 ? Measure(Lang.T("关卡难度 {0}", header.Difficulty), 11, Face.Body, true).x + 24 : 0), y),
                Lang.T("当前关卡"), Ok);
        }

        y += 36;
        Label(new Rect(x - 2, y, w, 66), Ellipsize(entry.Song, 52, w, Face.Display), 52, Text, Face.Display);
        y += 72;
        var by = entry.Charter.Length > 0 ? Lang.T("{0}　　谱师 {1}", entry.Artist, entry.Charter) : entry.Artist;
        Label(new Rect(x, y, w, 26), Ellipsize(by, 18, w, Face.Display), 18, Text2, Face.Display);
        y += 52;
        var cards = CardsFor(entry);
        var stats = new List<(string Value, string Label)>();
        if (header != null)
        {
            if (header.Bpm > 0)
            {
                stats.Add((Math.Round(header.Bpm, 1).ToString(System.Globalization.CultureInfo.InvariantCulture), "BPM"));
            }

            stats.Add((header.Tiles.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), Lang.T("块砖")));
        }

        stats.Add((cards.Count.ToString(), Lang.T("份手序")));
        var sx = x;
        foreach (var (value, label) in stats)
        {
            var vw = Mathf.Max(Measure(value, 25, Face.Display).x, Measure(label, 12).x);
            Label(new Rect(sx, y, vw + 4, 34), value, 25, Text, Face.Display);
            Label(new Rect(sx, y + 34, vw + 4, 18), label, 12, Text3);
            sx += vw + 44;
        }

        // 本关手序：每份一张卡片，最后一张是新建
        var cy = Mathf.Max(cover.yMax + 44, y + 90);
        Label(new Rect(r.x, cy, 200, 18), Lang.T("本关手序"), 13, Text3);
        Fill(new Rect(r.x + 80, cy + 9, r.width - 80, 1), With(Color.white, 0.07f));
        cy += 30;
        var cardW = Mathf.Min(250, (r.width - (3 * 16)) / 4);
        var cx = r.x;
        var shown = Mathf.Min(cards.Count, Mathf.Max(0, (int)((r.width + 16) / (cardW + 16)) - 1));
        for (var i = 0; i < shown; i++)
        {
            var card = new Rect(cx, cy, cardW, 128);
            FingeringCard(cards[i], card, _libCard == cards[i].Name);
            cx += cardW + 16;
        }

        NewCard(new Rect(cx, cy, cardW, 128), _libCard == string.Empty);
        cy += 128 + 36;

        // 主按钮
        var label2 = Lang.T("开始编辑");
        var bw = Ui.ButtonWidth(label2, null, true) + 88;
        var button = new Rect(r.x, cy, bw, 58);
        _ui.Hue = Ok;
        if (_ui.Button("start", button, label2, null, ButtonKind.Primary, true))
        {
            StartEdit(entry);
        }

        _ui.Hue = Accent;
        KeyHint(new Rect(button.xMax - 70, button.y + 19, 56, 20), "Enter", Ink);
        var note = entry.Current ? Lang.T("编辑当前关卡，无需重新载入。") : Lang.T("将在游戏中载入此关卡，载入完成后进入编辑。");
        Label(new Rect(button.xMax + 24, button.y, Mathf.Min(320, r.xMax - button.xMax - 24), button.height), note, 13, Text3, wrap: true);
        if (entry.Level != null)
        {
            var open = Lang.T("在文件夹中显示");
            var ow = Ui.ButtonWidth(open, "folder");
            if (_ui.Button("reveal", new Rect(r.xMax - ow, button.y + 9, ow, 40), open, "folder", ButtonKind.Ghost))
            {
                Reveal(entry.Level.Folder);
            }
        }

        Alpha = saved;
    }

    /// <summary>封面：关卡的试听图；没有时用这一关的颜色铺渐变，再画出前几百块砖的轨道和两颗星球。</summary>
    private static void Cover(LibEntry entry, Rect r)
    {
        var hue = entry.Level?.Hue ?? LevelLibrary.NameHue(entry.Song + entry.Artist);
        Shadow(r, 28, 0.6f, 12);
        if (entry.Level?.Cover is { } texture)
        {
            Fill(r, Base, 24);
            GUI.DrawTexture(r, texture, ScaleMode.ScaleAndCrop, true, 0, Fade(Color.white), 0, 24);
            Stroke(r, With(Color.white, 0.1f), 1, 24);
            return;
        }

        Gradient(r, Color.Lerp(hue, Color.white, 0.08f), Color.Lerp(hue, Base, 0.72f), 24);
        Glow(new Rect(r.x - (r.width * 0.2f), r.y - (r.height * 0.2f), r.width * 0.9f, r.height * 0.9f), With(Color.Lerp(hue, Color.white, 0.4f), 0.35f));
        Stroke(r, With(Color.white, 0.1f), 1, 24);
        var angles = entry.Level?.Header.Angles;
        if (angles == null || angles.Count == 0 || !Repaint)
        {
            return;
        }

        var points = LevelHeader.PathPoints(angles.Take(160).ToList());
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var (px, py) in points)
        {
            minX = Mathf.Min(minX, px);
            maxX = Mathf.Max(maxX, px);
            minY = Mathf.Min(minY, py);
            maxY = Mathf.Max(maxY, py);
        }

        var pad = r.width * 0.16f;
        var scale = Mathf.Min((r.width - (pad * 2)) / Mathf.Max(1, maxX - minX), (r.height - (pad * 2)) / Mathf.Max(1, maxY - minY));
        scale = Mathf.Min(scale, r.width / 8);
        var ox = r.center.x - (((minX + maxX) / 2) * scale);
        var oy = r.center.y + (((minY + maxY) / 2) * scale);
        var dot = Mathf.Clamp(scale * 0.42f, 3, 14);
        for (var i = points.Count - 1; i >= 0; i--)
        {
            var p = new Vector2(ox + (points[i].X * scale), oy - (points[i].Y * scale));
            var a = Mathf.Lerp(0.95f, 0.25f, i / (float)points.Count);
            Circle(p, dot, With(Color.white, a * 0.9f));
        }

        var start = new Vector2(ox + (points[0].X * scale), oy - (points[0].Y * scale));
        var second = points.Count > 1 ? new Vector2(ox + (points[1].X * scale), oy - (points[1].Y * scale)) : start + new Vector2(dot * 2, 0);
        Glow(new Rect(start.x - (dot * 3), start.y - (dot * 3), dot * 6, dot * 6), With(Danger, 0.5f));
        Circle(start, dot * 1.15f, Danger);
        Circle(second, dot * 1.15f, Blue);
    }

    private void FingeringCard(FingeringCandidate file, Rect r, bool selected)
    {
        var hover = _ui.Hover("card" + file.Name, r);
        Fill(r, With(Color.white, 0.04f + (0.03f * hover) + (selected ? 0.03f : 0)), 16);
        Stroke(r, selected ? With(Ok, 0.9f) : With(Color.white, 0.07f), selected ? 1.5f : 1, 16);
        if (selected)
        {
            Circle(new Vector2(r.xMax - 22, r.y + 22), 10, Ok);
            Icon(new Vector2(r.xMax - 22, r.y + 22), 13, "check", Ink);
        }

        var author = file.File.Author.Length > 0 ? CustomFingering.PlainText(file.File.Author) : Lang.T("未署名");
        var initial = author.Substring(0, 1).ToUpperInvariant();
        var c = new Vector2(r.x + 34, r.y + 34);
        Circle(c, 16, LevelLibrary.NameHue(author));
        Label(new Rect(c.x - 16, c.y - 16, 32, 32), initial, 14, Ink, Face.Body, true, TextAnchor.MiddleCenter);
        Label(new Rect(c.x + 26, r.y + 20, r.width - 110, 28), Ellipsize(author, 15, r.width - 110, Face.Body, true), 15, Text, bold: true);
        Ui.Tag(new Vector2(r.xMax - (selected ? 76 : 50), r.y + 24), file.File.Keys + "K", Text3);
        Label(new Rect(r.x + 18, r.y + 62, r.width - 36, 20), Ellipsize(file.Name, 12, r.width - 36), 12, Text3);
        var updated = file.File.UpdatedAt;
        var when = updated != default ? updated.LocalDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
        Label(new Rect(r.x + 18, r.yMax - 36, r.width - 36, 20), when, 12, Text3, Face.Mono);
        if (_ui.Click(r))
        {
            _libCard = file.Name;
        }
    }

    private void NewCard(Rect r, bool selected)
    {
        var hover = _ui.Hover("cardnew", r);
        Fill(r, With(Color.white, 0.02f + (0.03f * hover)), 16);
        Dashed(new Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 2), selected ? With(Ok, 0.9f) : With(Color.white, 0.14f));
        var c = new Vector2(r.center.x, r.y + 40);
        Circle(c, 17, With(Color.white, 0.08f));
        Icon(c, 16, "plus", Text2);
        Label(new Rect(r.x, r.y + 64, r.width, 22), Lang.T("新建手序"), 14, Text, bold: true, anchor: TextAnchor.MiddleCenter);
        Label(new Rect(r.x, r.y + 88, r.width, 20), Lang.T("从自动排键开始"), 12, Text3, anchor: TextAnchor.MiddleCenter);
        if (_ui.Click(r))
        {
            _libCard = string.Empty;
        }
    }

    private void EmptyLibrary(Rect r)
    {
        string title;
        string body;
        if (_library.Scanning)
        {
            title = Lang.T("正在读取自制关卡");
            body = Lang.T("关卡较多时需要数秒。");
        }
        else if (_libQuery.Trim().Length > 0)
        {
            title = Lang.T("未找到匹配的关卡");
            body = Lang.T("请更换搜索词，或清空搜索框。");
        }
        else if (_libTab == 0)
        {
            title = Lang.T("尚无编辑过的关卡");
            body = Lang.T("可在「自制关卡」中选择关卡开始编辑，或在关卡中按 {0} 编辑当前关卡。", KeyBindings.Display(Main.Settings.EditorHotkey.Trim()));
        }
        else
        {
            title = Lang.T("未找到自制关卡");
            body = Lang.T("请订阅创意工坊关卡，或将关卡放入「文档\\A Dance of Fire and Ice\\Worlds」后重新打开曲库。");
        }

        Logo(new Rect(r.x, r.y + 40, 52, 44), _library.Scanning ? 1 : 0);
        Label(new Rect(r.x, r.y + 110, r.width, 40), title, 25, Text, Face.Display);
        Label(new Rect(r.x, r.y + 160, Mathf.Min(r.width, 640), 60), body, 14, Text3, wrap: true, anchor: TextAnchor.UpperLeft);
        if (_library.Error.Length > 0)
        {
            Label(new Rect(r.x, r.y + 230, r.width, 24), Lang.T("读取关卡时出错：{0}", _library.Error), 13, Danger);
        }
    }

    private static void Legend(Rect r)
    {
        var x = r.x;
        foreach (var (label, color) in new[] { (Lang.T("有专属手序"), Ok), (Lang.T("有未保存的修改"), Accent) })
        {
            Circle(new Vector2(x + 4, r.center.y), 4, color);
            Label(new Rect(x + 14, r.y, 200, r.height), label, 12, Text3);
            x += Measure(label, 12).x + 40;
        }
    }

    /// <summary>开始编辑：现在所在的关卡直接进编辑；别的关卡让游戏载入，载入好了再进（见 TickLoading）。</summary>
    private void StartEdit(LibEntry entry)
    {
        var prefer = _libCard; // 没点卡片：用游戏这一关会用的那份

        if (entry.Current && Main.Overlay?.Current.Snapshot is { } snapshot && GameReader.TryGetLevel(out var level, out _))
        {
            OpenLevel(snapshot, level, prefer, entry.Path);
            return;
        }

        if (ReplayPlayer.Active)
        {
            Toast(Lang.T("请先退出回放。"), false);
            return;
        }

        var internalLevel = ReplayApi.IsInternalLevel(entry.Path);
        if (!internalLevel && !File.Exists(entry.Path))
        {
            Toast(Lang.T("未找到关卡文件：{0}", entry.Path), false);
            return;
        }

        _player.Stop();
        _session?.WriteDrafts(force: true);
        _loadingPath = entry.Path;
        _loadingPrefer = prefer;
        _loadingSince = Time.unscaledTime;
        try
        {
            if (internalLevel)
            {
                ReplayApi.LoadInternalLevel(entry.Path);
            }
            else
            {
                ReplayApi.LoadCustomLevel(entry.Path);
            }

            Main.Mod.Logger.Log($"手序编辑器：载入关卡 {entry.Path}");
        }
        catch (Exception ex) when (ex is NullReferenceException or InvalidOperationException or ArgumentException)
        {
            // 游戏这时不能换关卡（场景正在切换）：回曲库说明
            _loadingPath = null;
            Main.Mod.Logger.Warning($"手序编辑器：载入关卡失败：{ex.Message}");
            Toast(Lang.T("无法载入关卡：{0}", ex.Message), false);
        }
    }

    /// <summary>在资源管理器里打开关卡所在的文件夹。</summary>
    private void Reveal(string folder)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = false });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            Toast(Lang.T("无法打开文件夹：{0}", ex.Message), false);
        }
    }
}
