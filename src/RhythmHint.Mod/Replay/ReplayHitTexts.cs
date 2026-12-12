using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RhythmHint.Core;
using UnityEngine;

namespace RhythmHint;

/// <summary>
/// 读游戏自己的判定字（「完美！」「稍快！」这些，scrHitTextMesh：世界空间的 TextMeshPro，打中时出现在星球旁，0.5 秒后 0.7 秒淡出，1.25 秒后收起）。
/// 回放里砖上的 ±毫秒标签贴在它旁边，和它一起出现、跟着走、淡出（2026-12-09 用户：放在游戏的判定提示旁边观感好很多）。
/// 判定字是游戏进关卡时一次建好的对象池（scrHitTextManager 的构造：每种判定 100 个，共一千多个，之后不再增减），
/// 所以只在池子还没找到、或者换了关卡池子被销毁时找一遍（Resources.FindObjectsOfTypeAll），不定时重扫，免得一千多个对象每隔几秒扫一次、帧时间出尖刺；
/// 每帧只看 dead 字段，没显示的直接跳过。每个显示着的对象记下第一次见到它显示的那一帧，用来按新旧排。
/// 只读不改。scrHitTextMesh 的 dead、text、hitMargin 是 1.5.1 之前没用过的接口，只写在不内联的方法里，缺了只关掉这个功能、退回砖上标签。
/// text 是 TextMeshPro，Mod 不引用 TextMeshPro 的程序集：按反射取出来当 Component 用，颜色也按反射读。
/// </summary>
internal static class ReplayHitTexts
{
    private static Component[] _pool = Array.Empty<Component>();
    private static float _poolAt = float.NegativeInfinity;
    private static readonly Dictionary<int, int> FirstSeen = new();
    private static readonly HashSet<int> AliveNow = new();
    private static bool _broken;
    private static System.Reflection.FieldInfo? _textField;
    private static System.Reflection.PropertyInfo? _colorProperty;

    /// <summary>这一帧显示着的判定字，新的在前。读不到游戏的接口时返回 false（之后都不再读）。</summary>
    public static bool Collect(List<HitText> into)
    {
        into.Clear();
        if (_broken)
        {
            return false;
        }

        try
        {
            CollectCore(into);
            return true;
        }
        catch (Exception ex) when (ex is TypeLoadException or MissingMemberException)
        {
            _broken = true;
            Main.Mod.Logger.Warning($"回放：读游戏判定字的接口缺失（{ex.Message}），砖上的毫秒数改回标在砖旁");
            return false;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CollectCore(List<HitText> into)
    {
        // 池子没找到（还没进关卡）时最多每 2 秒找一次；找到后只在它被销毁（换了关卡）时重找
        var stale = _pool.Length == 0 ? Time.unscaledTime - _poolAt > 2f : _pool[0] == null;
        if (stale)
        {
            var found = new List<Component>();
            foreach (var t in Resources.FindObjectsOfTypeAll<scrHitTextMesh>())
            {
                if (t != null && t.gameObject.scene.IsValid())
                {
                    found.Add(t);
                }
            }

            _pool = found.ToArray();
            _poolAt = Time.unscaledTime;
        }

        AliveNow.Clear();
        foreach (var component in _pool)
        {
            var t = (scrHitTextMesh)component;
            if (t.dead || !t.gameObject.activeInHierarchy || TextOf(t) is not Component text)
            {
                continue; // 大多数对象都是 dead（没显示），只读一个字段就跳过
            }

            var renderer = text.GetComponent<Renderer>();
            if (renderer == null)
            {
                continue;
            }

            var id = t.GetInstanceID();
            AliveNow.Add(id);
            if (!FirstSeen.TryGetValue(id, out var frame))
            {
                frame = Time.frameCount;
                FirstSeen[id] = frame;
            }

            into.Add(new HitText(renderer.bounds, AlphaOf(text), frame, JudgmentRules.FromGameName(t.hitMargin.ToString())));
        }

        // 收起了的对象忘掉：池子里的对象下次显示时重新记第一次见到的那一帧
        if (FirstSeen.Count > AliveNow.Count)
        {
            var gone = new List<int>();
            foreach (var id in FirstSeen.Keys)
            {
                if (!AliveNow.Contains(id))
                {
                    gone.Add(id);
                }
            }

            foreach (var id in gone)
            {
                FirstSeen.Remove(id);
            }
        }

        into.Sort((a, b) => b.Frame.CompareTo(a.Frame));
    }

    /// <summary>判定字的 TextMeshPro（字段 text）。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Component? TextOf(scrHitTextMesh t)
    {
        _textField ??= typeof(scrHitTextMesh).GetField("text") ?? throw new MissingFieldException("scrHitTextMesh", "text");
        return _textField.GetValue(t) as Component;
    }

    /// <summary>判定字现在的透明度（游戏用 DOFade 淡出，改的是文字颜色）。读不到颜色时当作不透明。</summary>
    private static float AlphaOf(Component text)
    {
        _colorProperty ??= text.GetType().GetProperty("color");
        return _colorProperty?.GetValue(text, null) is Color c ? c.a : 1;
    }
}

/// <summary>一个显示着的判定字：世界空间的包围盒、透明度（游戏淡出时变小）、第一次见到的帧、判定种类（认不出时 null）。</summary>
internal readonly struct HitText
{
    public HitText(Bounds bounds, float alpha, int frame, Judgment? judgment)
    {
        Bounds = bounds;
        Alpha = alpha;
        Frame = frame;
        Judgment = judgment;
    }

    public Bounds Bounds { get; }

    public float Alpha { get; }

    public int Frame { get; }

    public Judgment? Judgment { get; }
}
