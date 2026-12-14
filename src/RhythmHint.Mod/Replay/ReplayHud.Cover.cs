using System;
using System.Globalization;
using RhythmHint.Core;
using UnityEngine;

namespace RhythmHint;

/// <summary>
/// 打开回放时的加载过渡（2026-12-14 用户：加一个加载界面过渡的 MG 动画）。开始播一局时先由一道金色色带（回放这一类的颜色，外观升级时由橙色换成金色，时机不变）领着深色幕布从左往右扫过整个屏幕
/// （提示面板、太鼓条一起盖住），盖满以后才去载入关卡或重开（<see cref="ReplayController"/> 等 <see cref="Opening"/> 返回的时间再动手），
/// 游戏自己的擦黑、换场景、面板滑进来都在幕布后面；幕布上依次浮出「回放」、曲名、从哪里开始和录制时间、一条加载条。
/// 游戏到了起点（新的一局进了开局状态，预备拍开始）、画面稳下来就揭开：文字淡出，幕布带着色带往右扫走，赶在开始播放之前露出游戏
/// （2026-12-14 用户录屏：原来等开始播放才揭开，过渡还没消失回放就开始了；只盖游戏画面时面板在旁边滑进来、幕布跟着缩，字也跳了一下）。
/// 跳转、换倍速、对齐不盖。画在单独的一层（<see cref="ReplayCoverLayer"/>），盖在提示面板和回放界面上面，设置窗口仍在最上面。
/// </summary>
internal sealed partial class ReplayHud
{
    private const float CoverIn = 0.38f;    // 盖上：幕布扫过屏幕用的时间（盖满以后才载入、重开）
    private const float CoverWipe = 0.36f;  // 揭开：幕布扫走用的时间
    private const float CoverLag = 0.04f;   // 色带领先（盖上）或落后（揭开）幕布的时间：两者之间露出的那一道就是色带
    private const float CoverMin = 0.9f;    // 最少盖多久：关卡编辑器里重开当场完成，文字也要看得清
    private const float CoverFade = 0.1f;   // 揭开前文字淡出用的时间
    private const float MaxStep = 1f / 30f; // 动画一帧最多走这么久：载入、重开卡住的那一帧过后接着走，不跳一大截
    private const int SettleFrames = 8;     // 揭开前要连续这么多帧不卡（每帧不到 1/30 秒）
    private const float SettleMax = 0.3f;   // 到了起点后最多再等这么久（电脑本来就慢时不一直等）

    private static readonly Color CoverInk = new(14 / 255f, 15 / 255f, 18 / 255f, 1f);
    private static readonly Color CoverBand = WindowSkin.Gold; // 色带、「回放」前的圆点、加载条（2026-12-14 外观升级：橙换成金色）

    private static bool _cover;            // 过渡正在画
    private static float _clock;           // 盖上以来动画走过的时间（每帧最多 MaxStep）
    private static float _outClock = -1;   // 揭开以来动画走过的时间；-1 还没揭
    private static int _clockFrame = -1;   // 动画时间这一帧已经走过（OnGUI 一帧调好几次）
    private static float _fill;            // 加载条填到哪里（0–1），按载入、重开的阶段往前填
    private static int _smooth;            // 连续几帧没卡
    private static float _settleSince = -1; // 载入、重开都完成的时刻（真实时间）；-1 还没完成
    private static float _coverStarted;    // 开始盖上的真实时间（日志用）
    private static int _coverHitches;      // 这次过渡里超过 50 毫秒的帧（日志用）
    private static string _coverTitle = string.Empty;
    private static string _coverNote = string.Empty;
    private static string _coverWhen = string.Empty;
    private static float _cs = 1;          // 过渡这一层的缩放（同回放界面：按屏幕高度 / 960）
    private static bool _coverFailed;

    /// <summary>幕布已经盖满（或没有过渡、画过渡出错）：可以载入关卡、重开了。</summary>
    public static bool CoverReady => !_cover || _coverFailed || (_outClock < 0 && _clock >= CoverIn + CoverLag);

    /// <summary>
    /// 开始播一局时调用：盖上幕布，直到游戏到了起点（<see cref="ReplayController.Loading"/> 结束、<see cref="ReplayPlayer.Arrived"/>）并且画面稳下来。
    /// note 是从哪里开始（如「从死亡前 10 秒开始」）；null 时按这一局写从头或从第几块开始。
    /// 返回是否已经整个盖住（还在载入时又换了一局）：盖住了调用方马上动手，否则等 <see cref="CoverReady"/>。
    /// </summary>
    public static bool Opening(ReplayRecording recording, string? note)
    {
        _coverTitle = ReplayShelf.TitleOf(recording.DisplayTitle, recording.LevelPath);
        _coverNote = note ?? (recording.StartFloor > 0 ? Lang.T("从第 {0} 块开始", recording.StartFloor) : Lang.T("从头开始"));
        _coverWhen = recording.RecordedAt.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        var covered = _cover && _outClock < 0 && _clock >= CoverIn + CoverLag;
        _outClock = -1;
        _settleSince = -1;
        if (covered)
        {
            return true; // 接着盖，不重扫
        }

        _cover = true;
        _clock = 0;
        _fill = 0;
        _smooth = 0;
        _clockFrame = Time.frameCount; // 这一帧（点按钮、读回放文件的这一帧）不算进动画，下一帧才开始走
        _coverStarted = Time.unscaledTime;
        _coverHitches = 0;
        return false;
    }

    /// <summary>由 <see cref="ReplayCoverLayer"/> 每个 GUI 事件调用：走动画时间、画过渡，过渡结束后清掉。</summary>
    internal static void DrawCoverLayer()
    {
        if (!_cover || _coverFailed)
        {
            return;
        }

        var saved = WindowSkin.Alpha;
        try
        {
            if (_clockFrame != Time.frameCount)
            {
                _clockFrame = Time.frameCount;
                AdvanceCover();
                if (!_cover)
                {
                    return;
                }
            }

            WindowSkin.Ensure();
            WindowSkin.Alpha = 1; // 不沿用别处留下的透明度（原来画在回放界面里，跟着顶上提示的淡出一起变半透明，一闪一闪）
            _cs = Mathf.Clamp(Screen.height / 960f, 0.6f, 2f);
            DrawCover(new Rect(0, 0, Screen.width, Screen.height));
        }
        catch (Exception ex) when (ex is not ExitGUIException)
        {
            _coverFailed = true;
            _cover = false;
            Main.Mod.Logger.Error($"回放：画加载过渡出错（之后不再画过渡）：{ex}");
        }
        finally
        {
            WindowSkin.Alpha = saved;
        }
    }

    /// <summary>
    /// 每帧走一次：动画时间最多走 <see cref="MaxStep"/>；加载条按阶段往前填（等盖满、载入关卡、重开、到了起点）；
    /// 到了起点、连续 <see cref="SettleFrames"/> 帧不卡（最多再等 <see cref="SettleMax"/> 秒）、盖够 <see cref="CoverMin"/> 后开始揭开。
    /// 过渡期间超过 50 毫秒的帧记日志（2026-12-14 用户：加载页面还是会卡顿，尽量减少）。
    /// </summary>
    private static void AdvanceCover()
    {
        var real = Time.unscaledDeltaTime;
        var dt = Mathf.Min(real, MaxStep);
        _smooth = real < MaxStep * 1.05f ? _smooth + 1 : 0;
        if (real > 0.05f && _coverHitches < 20)
        {
            _coverHitches++;
            Main.Mod.Logger.Log($"回放：加载过渡期间一帧 {real * 1000:F0} 毫秒（"
                + $"{(_outClock >= 0 ? "揭开中" : _clock < CoverIn + CoverLag ? "盖上中" : ReplayController.Launching ? "等盖满" : ReplayController.Loading ? "载入关卡" : ReplayPlayer.Starting && !ReplayPlayer.Arrived ? "重开中" : "等画面稳定")}）");
        }

        if (_outClock >= 0)
        {
            _outClock += dt;
            if (_outClock > CoverFade + CoverWipe + CoverLag)
            {
                _cover = false;
                Main.Mod.Logger.Log($"回放：加载过渡共 {Time.unscaledTime - _coverStarted:0.00} 秒，其中 {_coverHitches} 帧超过 50 毫秒");
            }

            return;
        }

        _clock += dt;
        var starting = ReplayPlayer.Starting && !ReplayPlayer.Arrived;
        var loading = ReplayController.Loading || starting;
        var target = ReplayController.Launching ? 0.1f : ReplayController.Loading ? 0.55f : starting ? 0.85f : 1f;
        _fill = Mathf.MoveTowards(_fill, target, dt * (target >= 1 ? 3f : 0.8f));
        if (loading)
        {
            _settleSince = -1;
            return;
        }

        if (_settleSince < 0)
        {
            _settleSince = Time.unscaledTime;
        }

        var settled = _smooth >= SettleFrames || Time.unscaledTime - _settleSince > SettleMax;
        if (_clock >= CoverMin && settled && _fill >= 0.999f)
        {
            _outClock = 0;
        }
    }

    private static void DrawCover(Rect area)
    {
        var inT = _clock;
        var outT = _outClock;
        if (outT < 0)
        {
            // 盖上：色带先走，幕布晚一点跟上，两者的右边都从屏幕左边扫到右边
            Band(area, 0, InOutCubic(inT / CoverIn), CoverBand);
            Band(area, 0, InOutCubic((inT - CoverLag) / CoverIn), CoverInk);
        }
        else
        {
            // 揭开：文字淡出后幕布先走，色带跟着，两者的左边都扫到屏幕右边
            var wipe = outT - CoverFade;
            Band(area, InOutCubic((wipe - CoverLag) / CoverWipe), 1, CoverBand);
            Band(area, InOutCubic(wipe / CoverWipe), 1, CoverInk);
        }

        var fade = outT < 0 ? 1 : 1 - Mathf.Clamp01(outT / CoverFade);
        if (fade > 0.001f)
        {
            CoverContent(area, inT, fade, outT < 0 ? 0 : (1 - fade) * C(8));
        }

        WindowSkin.Alpha = 1;
    }

    private static float C(float v) => v * _cs;

    /// <summary>屏幕上从 from 到 to（占宽度的比例）的一段竖条。</summary>
    private static void Band(Rect area, float from, float to, Color color)
    {
        if (to - from <= 0.0005f)
        {
            return;
        }

        WindowSkin.Fill(new Rect(area.x + (area.width * from), area.y, area.width * (to - from), area.height), color);
    }

    /// <summary>幕布上的字：「回放」、曲名、从哪里开始和录制时间、加载条，一行接一行浮上来（每行晚 0.06 秒）。lift：揭开前往上移的距离。</summary>
    private static void CoverContent(Rect area, float inT, float fade, float lift)
    {
        var width = Mathf.Min(area.width - C(128), C(640));
        var titleSize = Mathf.RoundToInt(C(34));
        var titleWidth = MeasureText(_coverTitle, titleSize, WindowSkin.Face.Display, true).x;
        if (titleWidth > width)
        {
            titleSize = Mathf.Max(Mathf.RoundToInt(C(18)), Mathf.FloorToInt(titleSize * width / titleWidth)); // 长曲名缩小到放得下
        }

        var height = C(20) + C(14) + C(44) + C(8) + C(22) + C(26) + C(3);
        var x = area.center.x - (width / 2);
        var y = area.center.y - (height / 2) - lift;

        var label = Rise(inT, 0);
        WindowSkin.Alpha = fade * label.Alpha;
        var labelRow = new Rect(x, y + label.Drop, width, C(20));
        WindowSkin.Circle(new Vector2(x + C(4), labelRow.center.y), C(4), CoverBand);
        MidText(new Rect(x + C(16), labelRow.y, width - C(16), labelRow.height), Lang.T("回放"), Mathf.RoundToInt(C(14)), Text2, WindowSkin.Face.Body, true);
        y += C(20) + C(14);

        var title = Rise(inT, 1);
        WindowSkin.Alpha = fade * title.Alpha;
        MidText(new Rect(x, y + title.Drop, width, C(44)), _coverTitle, titleSize, Text1, WindowSkin.Face.Display, true);
        y += C(44) + C(8);

        var note = Rise(inT, 2);
        WindowSkin.Alpha = fade * note.Alpha;
        var noteSize = Mathf.RoundToInt(C(15));
        var noteRect = new Rect(x, y + note.Drop, width, C(22));
        MidText(noteRect, _coverNote, noteSize, Text2);
        var noteWidth = MeasureText(_coverNote, noteSize).x + C(14); // 和画字同一套字体量（原来用设置窗口的字体量，量短了，时间压在字上）
        MidText(new Rect(x + noteWidth, noteRect.y, Mathf.Max(0, width - noteWidth), noteRect.height), _coverWhen, noteSize, Text3);
        y += C(22) + C(26);

        // 加载条：轨道从左往右画出来，金色按载入、重开的阶段往前填（卡住时停一下是载入的样子；原来一小段来回扫，一卡就看得出来）
        var track = Rise(inT, 3);
        WindowSkin.Alpha = fade * track.Alpha;
        var line = new Rect(x, y, width * OutCubic((inT - 0.4f) / 0.5f), C(3));
        if (line.width > 0.5f)
        {
            WindowSkin.Fill(line, Tint2, C(1.5f));
            var filled = Mathf.Min(line.width, width * _fill);
            if (filled > 0.5f)
            {
                WindowSkin.Fill(new Rect(line.x, line.y, filled, line.height), CoverBand, C(1.5f));
            }
        }
    }

    /// <summary>第 index 行浮上来的进度：幕布快盖满时（0.22 秒）开始，每行晚 0.06 秒，0.36 秒从下面 16 像素浮到位、淡入。</summary>
    private static (float Alpha, float Drop) Rise(float inT, int index)
    {
        var p = OutCubic((inT - 0.22f - (0.06f * index)) / 0.36f);
        return (p, (1 - p) * C(16));
    }

    private static float InOutCubic(float t)
    {
        t = Mathf.Clamp01(t);
        return t < 0.5f ? 4 * t * t * t : 1 - (Mathf.Pow((-2 * t) + 2, 3) / 2);
    }

    private static float OutCubic(float t)
    {
        t = Mathf.Clamp01(t);
        return 1 - Mathf.Pow(1 - t, 3);
    }

}

/// <summary>
/// 回放加载过渡单独的一层：GUI.depth 比提示面板（100）和回放界面（101）小，盖在它们上面；设置窗口是 GUI.Window，仍在最上面。
/// </summary>
internal sealed class ReplayCoverLayer : MonoBehaviour
{
    private void OnGUI()
    {
        GUI.depth = 90;
        ReplayHud.DrawCoverLayer();
    }
}
