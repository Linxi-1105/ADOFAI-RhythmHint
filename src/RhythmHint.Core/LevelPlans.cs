using System;
using System.Collections.Generic;

namespace RhythmHint.Core;

/// <summary>一次读谱共用同一份原谱数据。只有 4K 有强弱拍参考，文件参考保留各自的键数。</summary>
public sealed class LevelPlans
{
    private readonly IReadOnlyList<TileHit> _hits;
    private readonly FingeringOptions _options;
    private readonly FingeringRhythm _rhythm;
    private readonly Dictionary<(AccentStrength, int), List<PlannedNote>> _plans = new();

    public LevelPlans(IReadOnlyList<TileHit> hits, FingeringOptions options, IReadOnlyList<PathPoint> path)
    {
        _hits = hits;
        _options = options.Copy();
        _rhythm = FingeringRhythm.FromPath(path);
    }

    public List<PlannedNote> Automatic(int keys) => For(_options.Accent, keys);

    public List<PlannedNote> For(AccentStrength strength, int keys)
    {
        if (keys != Lanes.Count) strength = AccentStrength.Off;
        if (_plans.TryGetValue((strength, keys), out var found)) return found;
        var options = _options.Copy();
        options.Keys = keys;
        options.Accent = strength;
        var notes = NotePlanner.Plan(_hits, options, _rhythm);
        _plans.Add((strength, keys), notes);
        return notes;
    }

    public void AddReferences(SessionVariant variant, IEnumerable<FingeringCandidate> files)
    {
        var keys = variant.Fingering.Keys;
        variant.Standard = For(AccentStrength.Off, keys);
        var refs = variant.AdditionalReferences;
        if (keys == Lanes.Count)
        {
            refs.Add("accentRegular", For(AccentStrength.Regular, keys));
            refs.Add("accentHigh", For(AccentStrength.High, keys));
        }

        foreach (var reference in FingeringMatcher.EditorReferences(files, _hits, Automatic(keys), _options.LeftHanded, keys))
            refs.Add("file:" + reference.Name, reference.Notes);
    }
}
