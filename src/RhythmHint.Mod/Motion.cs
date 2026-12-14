using System.Collections.Generic;
using UnityEngine;

namespace RhythmHint;

/// <summary>
/// 苹果式弹簧的两个参数（WWDC23「Animate with springs」）：时长 d（大约是落定的时间）和弹性 b（0 不过冲）。
/// 换算成物理量：质量 1，角频率 ω = 2π / d，阻尼比 ζ = 1 − b。
/// </summary>
internal readonly struct SpringSpec
{
    public SpringSpec(float duration, float bounce)
    {
        Duration = Mathf.Max(0.01f, duration);
        Bounce = Mathf.Clamp(bounce, 0f, 0.9f);
    }

    public float Duration { get; }

    public float Bounce { get; }

    public float Omega => 2 * Mathf.PI / Duration;

    public float Damping => 1 - Bounce;
}

/// <summary>
/// Mod 界面的动效（2026-12-14 用户：苹果 smooth，标题飞行 0.38 秒、弹性 0；所有和 Mod 有关的动画都用，不合适的曲线全换掉）。
/// 两种用法：
/// <list type="bullet">
/// <item>有状态的弹簧 <see cref="Animate"/>：按名字记住值和速度，每帧向目标走；换目标时保留速度（可以打断，不从头重播、不先停住再反向）。
/// 用在交互触发的动画上（悬停、展开、选中条、窗口、面板移动）。</item>
/// <item>无状态的弹簧曲线 <see cref="SpringEase"/>：同一个弹簧的阶跃响应，归一化到 0–1，当缓动函数用在按时间编排的动画上（换页进场、引导动画、加载过渡），不破坏时间轴。</item>
/// </list>
/// IMGUI 一帧里会调用好几次（布局、绘制、鼠标事件），同一帧只前进一次；第一次用到时直接等于目标，刚出现的东西不从 0 动起来。
/// 用不缩放的时间（游戏暂停时照常动），每帧最多走 1/30 秒（卡一帧不跳一大截）。
/// 跟音乐、时间对齐的（下落音符、节拍线、太鼓条、判定字的时长、BPM、回放进度）不走这里。
/// </summary>
internal static class Motion
{
    // ---------- 预设（同一类用同一个） ----------

    /// <summary>标题飞行（用户指定）。</summary>
    public static readonly SpringSpec TitleFly = new(0.38f, 0f);

    /// <summary>换页、错开淡入、展开收起、标签页下划线和选中条、颜色晕染的变化。</summary>
    public static readonly SpringSpec Page = new(0.35f, 0f);

    /// <summary>设置窗口打开、关闭。</summary>
    public static readonly SpringSpec Window = new(0.30f, 0f);

    /// <summary>小反馈：悬停变亮、按下、颜色和透明度变化、提示淡入、滚动。</summary>
    public static readonly SpringSpec Feedback = new(0.20f, 0f);

    /// <summary>开关的圆钮、勾选、选中时弹出的小图标：带一点苹果开关那种回弹。</summary>
    public static readonly SpringSpec Toggle = new(0.25f, 0.15f);

    /// <summary>面板和界面整体移动（换键数、换位置、开关面板，窗口挪位置和改大小，回放控制栏、卡片显隐）。</summary>
    public static readonly SpringSpec Panel = new(0.40f, 0f);

    /// <summary>数字滚动（本局总结往上数这类）。</summary>
    public static readonly SpringSpec Count = new(0.35f, 0f);

    private const float MaxFrame = 1f / 30f;
    private const float Substep = 0.001f; // 积分步长 1 毫秒：帧率低时也稳

    private static readonly Dictionary<string, Track> Tracks = new();

    /// <summary>
    /// 精简动效（通用页「界面动效：精简」，2026-12-14 外观升级）：只留淡入淡出，去掉滑入、浮上、标题飞行、涟漪和数字滚动。
    /// 直接读设置，设置窗口、回放界面里都跟着。
    /// </summary>
    public static bool Reduced => Main.Settings?.ReduceMotion ?? false;

    /// <summary>位移类动效的距离（滑入、浮上多少像素）：精简时为 0。</summary>
    public static float Move(float distance) => Reduced ? 0 : distance;

    /// <summary>有状态的弹簧：id 这个值向 target 走，返回这一帧的值。换目标时保留当前速度。</summary>
    public static float Animate(string id, float target, SpringSpec spec)
    {
        var t = Get(id, target, out var dt);
        if (dt > 0 && (t.Value != target || t.Velocity != 0))
        {
            Step(ref t.Value, ref t.Velocity, target, spec, dt);
            if (Mathf.Abs(target - t.Value) < 0.001f && Mathf.Abs(t.Velocity) < 0.01f)
            {
                t.Value = target;
                t.Velocity = 0;
            }
        }

        return t.Value;
    }

    /// <summary>
    /// 把一个弹簧（值 value、速度 velocity）向 target 推进 dt 秒：a = −ω²·(x − 目标) − 2ζω·v，1 毫秒一步。
    /// 自己管状态的动画（标题飞行）直接用它。
    /// </summary>
    public static void Step(ref float value, ref float velocity, float target, SpringSpec spec, float dt)
    {
        var omega = spec.Omega;
        var k = omega * omega;
        var c = 2 * spec.Damping * omega;
        var steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Min(dt, MaxFrame) / Substep));
        var h = Mathf.Min(dt, MaxFrame) / steps;
        for (var i = 0; i < steps; i++)
        {
            velocity += ((-k * (value - target)) - (c * velocity)) * h;
            value += velocity * h;
        }
    }

    /// <summary>
    /// 无状态的弹簧曲线：从静止出发的阶跃响应，p 是这一段走了多少（0–1，按时间线性），返回进度（0–1，有弹性时中途会略超过 1）。
    /// 弹性 0 时是临界阻尼 1 − (1 + ωt)·e^(−ωt)，有弹性时用欠阻尼的解；ω·d = 2π，曲线和时长无关，除以 p = 1 时的值归一化，正好落在 1。
    /// </summary>
    public static float SpringEase(float p, float bounce = 0f)
    {
        if (p <= 0)
        {
            return 0;
        }

        if (p >= 1)
        {
            return 1;
        }

        return Response(2 * Mathf.PI * p, 1 - Mathf.Clamp(bounce, 0f, 0.9f)) / Response(2 * Mathf.PI, 1 - Mathf.Clamp(bounce, 0f, 0.9f));
    }

    /// <summary>按 spec 的弹性取弹簧曲线。</summary>
    public static float SpringEase(float p, SpringSpec spec) => SpringEase(p, spec.Bounce);

    // 单位弹簧（ω = 1）从 0 走向 1 的阶跃响应，wt 是 ω·t
    private static float Response(float wt, float zeta)
    {
        if (zeta >= 0.999f)
        {
            return 1 - ((1 + wt) * Mathf.Exp(-wt));
        }

        var wd = Mathf.Sqrt(1 - (zeta * zeta));
        return 1 - (Mathf.Exp(-zeta * wt) * (Mathf.Cos(wd * wt) + (zeta / wd * Mathf.Sin(wd * wt))));
    }

    // ---------- 按时间走的一段（换页进场） ----------

    private static readonly Dictionary<string, float> Starts = new();
    private static float _now;
    private static int _nowFrame = -1;

    /// <summary>
    /// 界面动画的时钟（秒）：每帧最多走 1/30 秒。第一次画某一页、换场景这类重活卡住的那一帧过后接着走，
    /// 动画不会一下跳过一大截。
    /// </summary>
    public static float Now
    {
        get
        {
            var frame = Time.frameCount;
            if (frame != _nowFrame)
            {
                _nowFrame = frame;
                _now += Mathf.Min(Time.unscaledDeltaTime, MaxFrame);
            }

            return _now;
        }
    }

    /// <summary>从现在开始重新走 id 这一段（换页时）。</summary>
    public static void Restart(string id) => Starts[id] = Now;

    /// <summary>id 这一段走了多少（0–1，按 <see cref="Now"/> 线性走 seconds 秒）；没开始过的算走完。要缓动时再套 <see cref="SpringEase(float, float)"/>。</summary>
    public static float Progress(string id, float seconds) =>
        Starts.TryGetValue(id, out var at) ? Mathf.Clamp01((Now - at) / Mathf.Max(0.001f, seconds)) : 1;

    // ---------- 状态 ----------

    /// <summary>直接设成某个值（之后从这里开始动），比如换页时把内容的透明度设回 0。</summary>
    public static void Set(string id, float value)
    {
        var t = Get(id, value, out _);
        t.Value = value;
        t.Velocity = 0;
    }

    /// <summary>忘掉一个动画值：下次用到时直接等于目标，不从旧值动过去（后台预排页面以后，导航选中条不该从预排的页滑回来）。</summary>
    public static void Forget(string id) => Tracks.Remove(id);

    /// <summary>忘掉名字不以 keep 里任何一个开头的动画值（后台预排完设置窗口各页后用：留下的选中条、色晕不该在第一次打开时从预排的页动回来）。</summary>
    public static void ForgetAllExcept(params string[] keep)
    {
        foreach (var key in Tracks.Keys)
        {
            if (!System.Array.Exists(keep, k => key.StartsWith(k, System.StringComparison.Ordinal)))
            {
                Stale.Add(key);
            }
        }

        foreach (var key in Stale)
        {
            Tracks.Remove(key);
        }

        Stale.Clear();
    }

    private static Track Get(string id, float initial, out float dt)
    {
        var frame = Time.frameCount;
        if (!Tracks.TryGetValue(id, out var t))
        {
            if (Tracks.Count >= 4096)
            {
                Prune(frame);
            }

            t = new Track { Value = initial, Frame = frame };
            Tracks[id] = t;
            dt = 0;
            return t;
        }

        // 一帧最多走 1/30 秒：卡顿或很久没画（换到别的页）回来时不会一下跳完
        dt = frame == t.Frame ? 0 : Mathf.Min(Time.unscaledDeltaTime, MaxFrame);
        t.Frame = frame;
        return t;
    }

    private static readonly List<string> Stale = new();

    /// <summary>动画值太多时清掉 600 帧（约 10 秒）没用过的：名字按内容拼的动画值（列表行、回放局）只增不减，开得久了会越积越多（2026-12-14 验收）。</summary>
    private static void Prune(int frame)
    {
        foreach (var pair in Tracks)
        {
            if (frame - pair.Value.Frame > 600)
            {
                Stale.Add(pair.Key);
            }
        }

        foreach (var key in Stale)
        {
            Tracks.Remove(key);
        }

        Stale.Clear();
    }

    private sealed class Track
    {
        public float Value;
        public float Velocity;
        public int Frame;
    }
}
