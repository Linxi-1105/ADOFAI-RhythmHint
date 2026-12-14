using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using RhythmHint.Core;
using UnityEngine;
using static RhythmHint.WindowSkin;

namespace RhythmHint;

/// <summary>
/// 曲库（示意页 v2 第 1 页，用户：「尤其是这个页面」）：一屏只有一个主角——选中的这一关。左边滚轮式列表（选中的一行放大、亮起，越远越淡），
/// 右边大封面（关卡试听图裁成的正方形；没有时用这一关的颜色画出轨道）、大标题、几个数字、本关手序卡片和唯一的主按钮「开始编辑」。
/// 右半边铺着这一关的模糊试听图（朦胧的背景，2026-12-14 用户：要像示意页那样），换关卡时上一张淡出、这一张淡入。
/// 两个分页：最近编辑（现在所在的关卡排第一）、自制关卡（文档里的 Worlds 和创意工坊订阅的）。
/// 动效（EditorLayer.Motion.cs）：打开、回到曲库时顶栏、列表、主角区分批搭起来；换一关时上一关往左淡出，新的一关从右边进来，
/// 封面由大到正常，标题从左往右擦出来，数字往上数，卡片一张张滑进来。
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
    private (int Tab, string Query, int Levels, int Recent, string Current) _entriesKey = (-1, string.Empty, 0, 0, string.Empty);
    private string? _libCard;        // 选中的手序卡片：文件名；空串是新建；null 是游戏会用的那份
    private float _filesAt = float.NegativeInfinity; // 上次按歌分组手序文件的时间（列目录要读盘，两秒最多一次）
    private Dictionary<string, List<FingeringCandidate>> _filesBySong = new();
    private static readonly List<FingeringCandidate> NoCards = new();
    private bool _focusSearch;
    private float _lastRowClick;
    private int _lastRowIndex = -1;
    private float _listAt = -10;     // 列表这一批开始搭的时间（打开、换分页、搜索）

    // 主角区：现在是哪一关、从什么时候开始搭；上一关（淡出中）
    private LibEntry? _hero;
    private float _heroAt = -10;
    private LibEntry? _heroPrev;
    private Rect _heroCover;          // 大封面这一帧画在哪（换到编辑页时封面从这里飞走）

    // 换到编辑页时封面从哪飞、等载入的是哪一关
    private Rect? _flySource;
    private LibEntry? _loadingEntry;

    // 现在所在的关卡（每帧只读一次）
    private int _currentFrame = -1;
    private LibEntry? _currentEntry;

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
            NameHue = LevelLibrary.NameHue(Song + Artist);
        }

        public string Path { get; }

        public string Song { get; }

        public string Artist { get; }

        public LibraryLevel? Level { get; }

        public bool Current { get; }

        public string SongKey { get; }

        private Color NameHue { get; }

        public string Charter => Level?.Header.Charter ?? string.Empty;

        /// <summary>这一关的颜色：试听图的平均色，没有试听图时按名字定的。</summary>
        public Color Hue => Level != null && Level.Blur != null ? Level.Hue : NameHue;
    }

    /// <summary>回到曲库。fromEdit：从编辑页返回，封面从顶栏飞回大封面的位置。</summary>
    private void ShowLibrary(bool fromEdit = false)
    {
        if (fromEdit && _session != null && !Motion.Reduced)
        {
            var level = _library.Find(_session.LevelPath);
            _flightTexture = level?.Cover;
            _flightHue = level?.Hue ?? LevelLibrary.NameHue(_session.Doc.Song + _session.Doc.Artist);
            _flightToEdit = false;
            _flightAt = Now;
        }

        _page = Page.Library;
        _pageAt = Mathf.Max(_pageAt, Now);
        _listAt = _pageAt;
        _hero = null;
        _heroPrev = null;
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

        _entriesKey.Tab = -1;
        if (_recent.Count == 0 && _session == null)
        {
            _libTab = 1;
        }
    }

    private void LibraryChanged() => _entriesKey.Tab = -1;

    /// <summary>按分页和搜索词列出这一页的关卡（变了才重排，列表重新一行行进来）。</summary>
    private void BuildEntries()
    {
        var current = CurrentLevelEntry();
        // 每帧都要比（不拼字符串，免得每帧产生垃圾）
        var key = (_libTab, _libQuery, _library.Levels.Count, _recent.Count, current?.Path ?? string.Empty);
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
        _listAt = Mathf.Max(_listAt, Now - 0.05f);

        static bool Has(string text, string q) => text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>现在所在的关卡（打开编辑器时在关卡里）：排在最近编辑第一个。每帧只读一次。</summary>
    private LibEntry? CurrentLevelEntry()
    {
        if (_currentFrame == Time.frameCount)
        {
            return _currentEntry;
        }

        _currentFrame = Time.frameCount;
        var snapshot = Main.Overlay?.Current.Snapshot;
        if (snapshot == null || !GameReader.TryGetLevel(out _, out _) || OutsideLevel())
        {
            _currentEntry = null;
            return null;
        }

        var path = LevelPathNow();
        // 同一关沿用上一帧的（曲库扫描完之前读不到封面，扫到了再换）
        if (_currentEntry != null && SamePath(_currentEntry.Path, path) && (_currentEntry.Level != null || _library.Scanning))
        {
            return _currentEntry;
        }

        _currentEntry = path.Length == 0 ? null : new LibEntry(path, snapshot.Info.Song, snapshot.Info.Artist, _library.Find(path), true);
        return _currentEntry;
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
            SwitchTab(1 - _libTab);
        }
        else if (Ctrl && Pressed(KeyCode.F))
        {
            _focusSearch = true;
        }
    }

    private void SwitchTab(int tab)
    {
        if (tab == _libTab)
        {
            return;
        }

        _libTab = tab;
        _libCard = null;
        _listAt = Now;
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

        // 换了一关：上一关留着淡出，这一关从现在开始搭
        if (entry?.Path != _hero?.Path)
        {
            _heroPrev = _hero;
            _hero = entry;
            _heroAt = Now;
        }

        var swap = OutQuart(Phase(_heroAt, 0, 0.5f));
        Fill(whole, Base);
        if (_heroPrev != null && swap < 1)
        {
            Backdrop(whole, _heroPrev.Level, _heroPrev.Hue, 1 - swap);
        }

        var hue = entry?.Hue ?? Accent;
        Backdrop(whole, entry?.Level, hue, _heroPrev == null ? Build(_pageAt, 0.05f, 0.8f) : swap);
        BackdropShade(whole);
        Glow(new Rect(whole.width * 0.55f, -whole.height * 0.35f, whole.width * 0.6f, whole.height * 0.8f), With(EaseColor("ed:lhue", hue), 0.16f));

        var listW = Mathf.Min(560, whole.width * 0.32f);
        LibraryHeader(new Rect(60, 34, whole.width - 120, 52));
        WheelList(new Rect(60, 120, listW, whole.height - 200));
        var heroRect = new Rect(60 + listW + 70, 150, whole.width - (60 + listW + 70) - 60, whole.height - 220);
        if (entry == null)
        {
            EmptyLibrary(heroRect);
        }
        else
        {
            // 上一关往左淡出（不能点），这一关从右边进来
            if (_heroPrev != null && swap < 1)
            {
                var interactive = _ui.Interactive;
                _ui.Interactive = false;
                var prev = _heroPrev;
                Shifted(-36 * swap, 0, 1 - Mathf.Clamp01(swap * 2.2f), () => Hero(prev, heroRect, -10, live: false));
                _ui.Interactive = interactive;
            }

            Hero(entry, heroRect, Mathf.Max(_heroAt, _pageAt), live: true);
        }

        var legend = Build(_pageAt, 0.5f, 0.5f);
        Shifted(0, 0, legend, () => Legend(new Rect(60, whole.height - 52, listW, 24)));
    }

    private void LibraryHeader(Rect r)
    {
        var left = Build(_pageAt, 0, 0.55f);
        var right = Build(_pageAt, 0.08f, 0.55f);
        Shifted(-24 * (1 - left), 0, left, () => HeaderLeft(r));
        Shifted(24 * (1 - right), 0, right, () => HeaderRight(r));
    }

    private void HeaderLeft(Rect r)
    {
        Logo(new Rect(r.x, r.y + 12, 30, 26), 0.4f);
        var title = Lang.T("手序编辑器");
        Label(new Rect(r.x + 44, r.y + 6, 200, 40), title, 18, Text, Face.Display);
        var x = r.x + 44 + Measure(title, 18, Face.Display).x + 56;
        var current = CurrentLevelEntry() != null ? 1 : 0;
        var tabs = new[] { (Lang.T("最近编辑"), _recent.Count + current), (Lang.T("自制关卡"), _library.Levels.Count) };
        var xs = new float[tabs.Length];
        for (var i = 0; i < tabs.Length; i++)
        {
            var (label, count) = tabs[i];
            var lw = Measure(label, 15, Face.Body, true).x;
            var cw = Measure(count.ToString(CultureInfo.InvariantCulture), 12, Face.Mono).x;
            var tr = new Rect(x, r.y + 8, lw + cw + 10, 36);
            xs[i] = x;
            var on = _libTab == i;
            var hover = _ui.Hover("ltab" + i, tr);
            Label(new Rect(tr.x, tr.y, lw + 4, tr.height), label, 15, on ? Text : Mix(Text3, Text2, hover), bold: on);
            Label(new Rect(tr.x + lw + 6, tr.y + 2, cw + 4, tr.height), count.ToString(CultureInfo.InvariantCulture), 12, Text3, Face.Mono);
            if (_ui.Click(tr))
            {
                SwitchTab(i);
            }

            x = tr.xMax + 34;
        }

        // 选中的分页下面一道带光的线，滑过去时宽度跟着变
        var uw = Measure(tabs[_libTab].Item1, 15, Face.Body, true).x;
        var ux = Motion.Reduced ? xs[_libTab] : Motion.Spring("ed:ltabx", xs[_libTab], 4, 0.9f);
        var uwide = Motion.Reduced ? uw : Motion.Spring("ed:ltabw", uw, 4, 0.9f);
        Glow(new Rect(ux - 10, r.y + 40, uwide + 20, 14), With(Ok, 0.45f));
        Fill(new Rect(ux, r.y + 45, uwide, 3), Ok, 2);
    }

    private void HeaderRight(Rect r)
    {
        var back = Lang.T("返回游戏");
        var keyW = Measure("Esc", 12, Face.Mono, true).x + 10;
        var bw = Ui.ButtonWidth(back, null) + keyW + 10;
        var br = new Rect(r.xMax - bw, r.y + 8, bw, 38);
        var hover = _ui.Hover("lback", br);
        Fill(br, With(Color.white, 0.04f + (0.05f * hover)), 10);
        KeyHint(new Rect(br.x + 12, br.y + 9, keyW, 20), "Esc", Text3);
        Label(new Rect(br.x + 12 + keyW + 10, br.y, bw, br.height), back, 14, Mix(Text2, Text, hover));
        if (_ui.Click(br))
        {
            Close();
        }

        var search = new Rect(br.x - 400, r.y + 6, 380, 42);
        var focused = GUI.GetNameOfFocusedControl() == SearchField;
        var lit = Motion.Ease("ed:searchlit", focused ? 1 : 0, 0.2f);
        Fill(search, With(Color.white, 0.045f + (0.025f * lit)), 14);
        Stroke(search, Color.Lerp(With(Color.white, 0.07f), With(Ok, 0.7f), lit), 1, 14);
        Icon(new Vector2(search.x + 22, search.center.y), 16, "search", Mix(Text3, Text, lit));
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

        var wheel = Motion.Reduced ? _libSelected : Motion.Spring("ed:wheel", _libSelected, 3.2f, 0.92f);
        var centerY = r.y + (r.height * 0.46f);
        var first = Mathf.Max(0, Mathf.FloorToInt(wheel - (r.height / RowStep / 2) - 1));
        var last = Mathf.Min(_entries.Count - 1, Mathf.CeilToInt(wheel + (r.height / RowStep / 2) + 1));
        var since = Mathf.Max(_pageAt, _listAt);
        for (var i = first; i <= last; i++)
        {
            var d = i - wheel;
            var y = centerY + (d * RowStep) + ((d > 0 ? 22 : d < 0 ? -22 : 0) * Mathf.Clamp01(Mathf.Abs(d)));
            var fade = Mathf.Clamp01(1 - (Mathf.Abs(d) * 0.2f));
            if (y < r.y - 40 || y > r.yMax + 40 || fade <= 0.05f)
            {
                continue;
            }

            // 一行行从左边滑进来：离选中的越远越晚
            var build = Build(since, 0.04f + (Mathf.Abs(i - _libSelected) * 0.045f), 0.5f);
            var indent = Mathf.Abs(d) * Mathf.Abs(d) * 6;
            var selected = i == _libSelected;
            var focus = Mathf.Clamp01(1 - Mathf.Abs(d));
            var h = Mathf.Lerp(76, 124, focus);
            var row = new Rect(r.x + indent, y - (h / 2), r.width - indent, h);
            var item = _entries[i];
            Shifted(-48 * (1 - build), 0, fade * build, () => Row(item, row, focus, selected));
            if (build > 0.5f && _ui.Click(row))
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
        var hue = entry.Hue;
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

    /// <summary>行尾的小圆点：有专属手序（绿）、有没保存的修改（橙，只认得出这次运行打开过的关卡）。</summary>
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
        var text = difficulty > 0 ? difficulty.ToString(CultureInfo.InvariantCulture) : "?";
        Label(new Rect(c.x - radius, c.y - radius, radius * 2, radius * 2), text, radius > 24 ? 18 : 15, Text, Face.Mono, true, TextAnchor.MiddleCenter);
    }

    /// <summary>手序文件夹里认得出是这首歌的手序（按曲师和曲名比）。每帧每行都要问，文件夹两秒最多读一次。</summary>
    private List<FingeringCandidate> CardsFor(LibEntry entry)
    {
        if (Time.unscaledTime - _filesAt > 2 && Main.Overlay != null)
        {
            _filesAt = Time.unscaledTime;
            var files = Main.Overlay.Fingerings.EditorFiles();
            _filesBySong = files.GroupBy(f => CustomFingering.SongKey(f.File.Song, f.File.Artist)).ToDictionary(g => g.Key, g => g.ToList());
        }

        return _filesBySong.TryGetValue(entry.SongKey, out var list) && entry.SongKey != "|" ? list : NoCards;
    }

    /// <summary>
    /// 主角区：封面、难度、大标题、曲师和谱师、几个数字、本关手序卡片、开始编辑。since 是这一关开始搭的时间（各块按先后错开），
    /// live 为假时是淡出中的上一关（不记封面位置、不响应）。
    /// </summary>
    private void Hero(LibEntry entry, Rect r, float since, bool live)
    {
        float B(float delay, float duration = 0.55f) => live ? Build(since, delay, duration) : 1;

        var coverSize = Mathf.Min(340, r.width * 0.34f);
        var cover = new Rect(r.x, r.y, coverSize, coverSize);
        if (live)
        {
            _heroCover = cover;
        }

        // 封面：由大到正常、由淡到实；正在从编辑页飞回来时先不画（飞到了再出现）
        var pc = B(0, 0.6f);
        var flying = Flight >= 0 && !_flightToEdit && live;
        if (!flying)
        {
            var saved = GUI.matrix;
            if (pc < 1 && !Motion.Reduced)
            {
                GUIUtility.ScaleAroundPivot(Vector2.one * Mathf.Lerp(1.08f, 1, pc), cover.center);
            }

            var a = Alpha;
            Alpha = a * pc;
            Shadow(cover, 28, 0.6f, 12);
            CoverArt(cover, entry.Level?.Cover, entry.Hue, entry.Level?.Points, 24);
            Alpha = a;
            GUI.matrix = saved;
        }

        var x = cover.xMax + 48;
        var w = r.xMax - x;
        var y = cover.y + 6;
        var header = entry.Level?.Header;
        var pt = B(0.08f, 0.45f);
        Shifted(18 * (1 - pt), 0, pt, () =>
        {
            var tx = x;
            if (header != null && header.Difficulty > 0)
            {
                tx += Ui.Tag(new Vector2(tx, y), Lang.T("关卡难度 {0}", header.Difficulty), Gold) + 8;
            }

            if (entry.Current)
            {
                Ui.Tag(new Vector2(tx, y), Lang.T("当前关卡"), Ok);
            }
        });

        y += 36;
        Wipe(new Rect(x - 2, y, w, 66), Ellipsize(entry.Song, 52, w, Face.Display), 52, Text, Face.Display, live ? OutQuart(Phase(since, 0.12f, 0.55f)) : 1);
        y += 72;
        var by = entry.Charter.Length > 0 ? Lang.T("{0}　　谱师 {1}", entry.Artist, entry.Charter) : entry.Artist;
        var pb = B(0.2f, 0.5f);
        var byY = y;
        Shifted(18 * (1 - pb), 0, pb, () => Label(new Rect(x, byY, w, 26), Ellipsize(by, 18, w, Face.Display), 18, Text2, Face.Display));
        y += 52;

        // 数字：往上数（BPM、砖数、手序份数）
        var cards = CardsFor(entry);
        var count = live ? OutExpo(Phase(since, 0.24f, 0.9f)) : 1;
        var stats = new List<(string Value, string Label)>();
        if (header != null)
        {
            if (header.Bpm > 0)
            {
                stats.Add((Math.Round(header.Bpm * count, header.Bpm % 1 == 0 ? 0 : 1).ToString(CultureInfo.InvariantCulture), "BPM"));
            }

            stats.Add((Mathf.RoundToInt(header.Tiles * count).ToString("N0", CultureInfo.InvariantCulture), Lang.T("块砖")));
        }

        stats.Add((Mathf.RoundToInt(cards.Count * count).ToString(CultureInfo.InvariantCulture), Lang.T("份手序")));
        var ps = B(0.22f, 0.5f);
        var sy = y;
        Shifted(0, 0, ps, () =>
        {
            var sx = x;
            foreach (var (value, label) in stats)
            {
                var vw = Mathf.Max(Measure(value, 25, Face.Display).x, Measure(label, 12).x, 44);
                Label(new Rect(sx, sy, vw + 4, 34), value, 25, Text, Face.Display);
                Label(new Rect(sx, sy + 34, vw + 4, 18), label, 12, Text3);
                sx += vw + 44;
            }
        });

        // 本关手序：每份一张卡片，最后一张是新建；一张张从右边滑进来
        var cy = Mathf.Max(cover.yMax + 44, y + 90);
        var pl = B(0.28f, 0.5f);
        var lineY = cy;
        Shifted(0, 0, pl, () =>
        {
            Label(new Rect(r.x, lineY, 200, 18), Lang.T("本关手序"), 13, Text3);
            Fill(new Rect(r.x + 80, lineY + 9, (r.width - 80) * pl, 1), With(Color.white, 0.07f));
        });
        cy += 30;
        var cardW = Mathf.Min(250, (r.width - (3 * 16)) / 4);
        var cx = r.x;
        var shown = Mathf.Min(cards.Count, Mathf.Max(0, (int)((r.width + 16) / (cardW + 16)) - 1));
        for (var i = 0; i <= shown; i++)
        {
            var pi = B(0.32f + (i * 0.06f), 0.5f);
            var card = new Rect(cx, cy, cardW, 128);
            if (i < shown)
            {
                var file = cards[i];
                Shifted(30 * (1 - pi), 0, pi, () => FingeringCard(file, card, _libCard == file.Name));
            }
            else
            {
                Shifted(30 * (1 - pi), 0, pi, () => NewCard(card, _libCard == string.Empty));
            }

            cx += cardW + 16;
        }

        cy += 128 + 36;

        // 主按钮：最后出现，光从按钮下面亮起来
        var pa = B(0.44f, 0.5f);
        var label2 = Lang.T("开始编辑");
        var bw = Ui.ButtonWidth(label2, null, true) + 88;
        var button = new Rect(r.x, cy, bw, 58);
        Shifted(0, 0, pa, () =>
        {
            _ui.Hue = Ok;
            if (_ui.Button("start", button, label2, null, ButtonKind.Primary, true) && live)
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
                if (_ui.Button("reveal", new Rect(r.xMax - ow, button.y + 9, ow, 40), open, "folder", ButtonKind.Ghost) && live)
                {
                    Reveal(entry.Level.Folder);
                }
            }
        });
    }

    private void FingeringCard(FingeringCandidate file, Rect r, bool selected)
    {
        var hover = _ui.Hover("card" + file.Name, r);
        var lit = Motion.Ease("ed:card:" + file.Name, selected ? 1 : 0, 0.18f);
        Fill(r, With(Color.white, 0.04f + (0.03f * hover) + (0.03f * lit)), 16);
        Stroke(r, Color.Lerp(With(Color.white, 0.07f), With(Ok, 0.9f), lit), 1 + (0.5f * lit), 16);
        if (lit > 0.01f)
        {
            var a = Alpha;
            Alpha = a * lit;
            Glow(new Rect(r.x - 20, r.y - 16, r.width + 40, r.height + 32), With(Ok, 0.12f));
            Circle(new Vector2(r.xMax - 22, r.y + 22), 10 * lit, Ok);
            Icon(new Vector2(r.xMax - 22, r.y + 22), 13, "check", Ink);
            Alpha = a;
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
        var when = updated != default ? updated.LocalDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty;
        Label(new Rect(r.x + 18, r.yMax - 36, r.width - 36, 20), when, 12, Text3, Face.Mono);
        if (_ui.Click(r))
        {
            _libCard = selected ? null : file.Name;
        }
    }

    private void NewCard(Rect r, bool selected)
    {
        var hover = _ui.Hover("cardnew", r);
        var lit = Motion.Ease("ed:card:new", selected ? 1 : 0, 0.18f);
        Fill(r, With(Color.white, 0.02f + (0.03f * hover) + (0.03f * lit)), 16);
        Dashed(new Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 2), Color.Lerp(With(Color.white, 0.14f), With(Ok, 0.9f), lit));
        var c = new Vector2(r.center.x, r.y + 40);
        Circle(c, 17, Color.Lerp(With(Color.white, 0.08f), With(Ok, 0.25f), lit));
        Icon(c, 16, "plus", Mix(Text2, Text, lit));
        Label(new Rect(r.x, r.y + 64, r.width, 22), Lang.T("新建手序"), 14, Text, bold: true, anchor: TextAnchor.MiddleCenter);
        Label(new Rect(r.x, r.y + 88, r.width, 20), Lang.T("从自动排键开始"), 12, Text3, anchor: TextAnchor.MiddleCenter);
        if (_ui.Click(r))
        {
            _libCard = selected ? null : string.Empty;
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

        var p = Build(_pageAt, 0.1f, 0.6f);
        Shifted(24 * (1 - p), 0, p, () =>
        {
            Logo(new Rect(r.x, r.y + 40, 52, 44), _library.Scanning ? 1 : 0);
            Label(new Rect(r.x, r.y + 110, r.width, 40), title, 25, Text, Face.Display);
            Label(new Rect(r.x, r.y + 160, Mathf.Min(r.width, 640), 60), body, 14, Text3, wrap: true, anchor: TextAnchor.UpperLeft);
            if (_library.Error.Length > 0)
            {
                Label(new Rect(r.x, r.y + 230, r.width, 24), Lang.T("读取关卡时出错：{0}", _library.Error), 13, Danger);
            }
        });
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

    /// <summary>开始编辑：现在所在的关卡直接进编辑；别的关卡让游戏载入，载入好了再进（见 TickLoading）。封面从大封面飞走。</summary>
    private void StartEdit(LibEntry entry)
    {
        var prefer = _libCard; // 没点卡片：用游戏这一关会用的那份
        _flySource = _heroCover;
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
        _loadingEntry = entry;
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
            _loadingEntry = null;
            Main.Mod.Logger.Warning($"手序编辑器：载入关卡失败：{ex.Message}");
            Toast(Lang.T("无法载入关卡：{0}", ex.Message), false);
        }
    }

    /// <summary>
    /// 等关卡载入时盖一层：选中这一关的封面停在屏幕中间，下面一道光来回扫（不知道要多久，不画百分比），一句说明。
    /// 载入完成后封面从这里飞到编辑页顶栏。关卡里打开、只等快照时没有封面，只有光扫过。
    /// </summary>
    private void LoadingVeil(Rect whole)
    {
        var appear = OutQuart(Phase(_loadingSince, 0, 0.35f));
        var saved = Alpha;
        Alpha = saved * appear;
        Fill(whole, With(Base, 0.9f));
        var c = whole.center;
        var entry = _loadingEntry;
        if (entry != null)
        {
            var size = 220f;
            var cover = new Rect(c.x - (size / 2), c.y - 170, size, size);
            var breathe = 0.5f + (0.5f * Mathf.Sin(Now * 2.4f));
            Glow(new Rect(cover.x - 80, cover.y - 60, cover.width + 160, cover.height + 140), With(entry.Hue, 0.18f + (0.1f * breathe)));
            Shadow(cover, 26, 0.6f, 10);
            CoverArt(cover, entry.Level?.Cover, entry.Hue, entry.Level?.Points, 22);
            _flySource = cover;
            Label(new Rect(whole.x, cover.yMax + 26, whole.width, 34), Ellipsize(entry.Song, 25, whole.width - 200, Face.Display), 25, Text, Face.Display,
                anchor: TextAnchor.MiddleCenter);
        }
        else
        {
            Logo(new Rect(c.x - 26, c.y - 90, 52, 44), 1);
        }

        var bar = new Rect(c.x - 140, c.y + 110, 280, 3);
        Fill(bar, With(Color.white, 0.08f), 2);
        var t = (Now * 0.8f) % 1;
        var head = bar.x + (bar.width * InOutCubic(t));
        Glow(new Rect(head - 50, bar.y - 12, 100, 27), With(Accent, 0.45f));
        Fill(new Rect(Mathf.Max(bar.x, head - 60), bar.y, Mathf.Min(60, head - bar.x), 3), Accent, 2);
        Label(new Rect(whole.x, bar.y + 16, whole.width, 26), Lang.T("正在载入关卡"), 15, Text2, anchor: TextAnchor.MiddleCenter);
        Label(new Rect(whole.x, bar.y + 42, whole.width, 22), Lang.T("载入完成后自动进入编辑。"), 13, Text3, anchor: TextAnchor.MiddleCenter);
        Alpha = saved;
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
