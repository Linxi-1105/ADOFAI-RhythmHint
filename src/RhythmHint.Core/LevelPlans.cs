using System;
using System.Collections.Generic;
using System.Linq;

namespace RhythmHint.Core;

/// <summary>一次读谱共用同一份原谱数据。只有 4K 有强弱拍参考，文件参考保留各自的键数。</summary>
public sealed class LevelPlans
{
    private readonly IReadOnlyList<TileHit> _hits;
    private readonly FingeringOptions _options;
    private readonly FingeringRhythm _rhythm;
    private readonly Dictionary<(AccentStrength, int, bool), List<PlannedNote>> _plans = new();

    public LevelPlans(IReadOnlyList<TileHit> hits, FingeringOptions options, IReadOnlyList<PathPoint> path)
    {
        _hits = hits;
        _options = options.Copy();
        _rhythm = FingeringRhythm.FromPath(path);
    }

    public List<PlannedNote> Automatic(int keys) => For(_options.Accent, keys);

    public List<PlannedNote> For(AccentStrength strength, int keys) => For(strength, keys, _options.UsePulseRolls);

    private List<PlannedNote> For(AccentStrength strength, int keys, bool pulseRolls)
    {
        if (keys != Lanes.Count) strength = AccentStrength.Off;
        if (_plans.TryGetValue((strength, keys, pulseRolls), out var found)) return found;
        var options = _options.Copy();
        options.Keys = keys;
        options.Accent = strength;
        options.UsePulseRolls = pulseRolls;
        var notes = NotePlanner.Plan(_hits, options, _rhythm);
        _plans.Add((strength, keys, pulseRolls), notes);
        return notes;
    }

    public void AddReferences(SessionVariant variant, IEnumerable<FingeringCandidate> files)
    {
        var keys = variant.Fingering.Keys;
        // 审核时可回到未修正的原稿。基线与参考列分开，专属手序不会冒充自动稿。
        var baseline = For(AccentStrength.Off, keys);
        variant.TrainingBaseline = baseline;
        var refs = variant.AdditionalReferences;
        if (keys == Lanes.Count)
        {
            refs.Add("accentRegular", For(AccentStrength.Regular, keys));
            refs.Add("accentHigh", For(AccentStrength.High, keys));
        }
        else if (_options.UseRoll)
        {
            // 只有试排确实改变按键时才增设对照列。
            var other = For(AccentStrength.Off, keys, !_options.UsePulseRolls);
            for (var i = 0; i < other.Count; i++)
            {
                if (baseline[i].Lanes.Keys.SequenceEqual(other[i].Lanes.Keys)) continue;
                refs.Add(_options.UsePulseRolls ? "classicRolls" : "pulseRolls", other);
                break;
            }
        }

        foreach (var reference in FingeringMatcher.EditorReferences(files, _hits, Automatic(keys), _options.LeftHanded, keys))
            refs.Add("file:" + reference.Name, reference.Notes);
    }
}
