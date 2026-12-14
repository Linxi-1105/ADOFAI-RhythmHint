using System.Collections.Generic;
using System.Linq;

namespace RhythmHint.Core;

/// <summary>撤销栈里的一步：改了哪些音符，改之前、改之后按哪几个键。</summary>
public sealed class EditStep
{
    internal EditStep(int id, IReadOnlyList<(int Note, IReadOnlyList<LanePress> Before, IReadOnlyList<LanePress> After)> changes)
    {
        Id = id;
        Changes = changes;
    }

    /// <summary>这一步的编号（从 1 起，不会重复）。</summary>
    public int Id { get; }

    public IReadOnlyList<(int Note, IReadOnlyList<LanePress> Before, IReadOnlyList<LanePress> After)> Changes { get; }
}

/// <summary>
/// 撤销、重做（网页版 model.js 的 History）。每一步有自己的编号，「现在的样子」= 撤销栈顶那一步；
/// 保存时记下它，之后比的是同一步而不是步数（只数步数时，改 A → 保存 → 撤销 → 改 B 会显示已保存）。
/// 每次改动后重算待检查（<see cref="EditDocument.MarkReview"/>）：改过的自动补齐音符不再待检查，撤销回去又算。
/// </summary>
public sealed class EditHistory
{
    private readonly EditDocument _doc;
    private readonly List<EditStep> _undo = new();
    private readonly List<EditStep> _redo = new();
    private int _lastId;
    private int _savedId;

    public EditHistory(EditDocument doc)
    {
        _doc = doc;
    }

    /// <summary>现在停在哪一步（0 = 打开时的样子）。</summary>
    public int Current => _undo.Count > 0 ? _undo[_undo.Count - 1].Id : 0;

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>和最后一次保存时不一样。</summary>
    public bool Dirty => Current != _savedId;

    /// <summary>下一次撤销会改的那一步（界面做动画用）；没有为 null。</summary>
    public EditStep? NextUndo => _undo.Count > 0 ? _undo[_undo.Count - 1] : null;

    /// <summary>下一次重做会改的那一步；没有为 null。</summary>
    public EditStep? NextRedo => _redo.Count > 0 ? _redo[_redo.Count - 1] : null;

    /// <summary>落下一次编辑（<see cref="EditOps"/> 算的）；null 或空的不做，返回 false。做了清掉重做栈。</summary>
    public bool Apply(EditChange? change)
    {
        if (change == null || change.Count == 0)
        {
            return false;
        }

        var changes = new List<(int, IReadOnlyList<LanePress>, IReadOnlyList<LanePress>)>(change.Count);
        foreach (var kv in change.OrderBy(kv => kv.Key))
        {
            var note = _doc.Notes[kv.Key];
            changes.Add((kv.Key, note.Lanes, kv.Value));
            note.Lanes = kv.Value;
        }

        _undo.Add(new EditStep(++_lastId, changes));
        _redo.Clear();
        _doc.MarkReview();
        return true;
    }

    /// <summary>撤销一步，返回改了的音符 Id；没有可撤销的为 null。</summary>
    public IReadOnlyList<int>? Undo() => Move(_undo, _redo, before: true);

    /// <summary>重做一步，返回改了的音符 Id；没有可重做的为 null。</summary>
    public IReadOnlyList<int>? Redo() => Move(_redo, _undo, before: false);

    /// <summary>记成已保存。<paramref name="step"/>：存进去的是哪一步（保存期间又改了时只算开始保存时的那一步）。</summary>
    public void MarkSaved(int step) => _savedId = step;

    /// <summary>记成现在这一步已保存。</summary>
    public void MarkSaved() => _savedId = Current;

    private IReadOnlyList<int>? Move(List<EditStep> from, List<EditStep> to, bool before)
    {
        if (from.Count == 0)
        {
            return null;
        }

        var step = from[from.Count - 1];
        from.RemoveAt(from.Count - 1);
        foreach (var (note, b, a) in step.Changes)
        {
            _doc.Notes[note].Lanes = before ? b : a;
        }

        to.Add(step);
        _doc.MarkReview();
        return step.Changes.Select(c => c.Note).ToArray();
    }
}
