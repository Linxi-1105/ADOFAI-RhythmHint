namespace RhythmHint;

/// <summary>
/// 临时开关太鼓条、下落面板，不改设置（2026-12-09 用户：回放的播放条上加这两个开关，只针对回放界面）。
/// 现在只有回放用：回放开始、结束时清掉，退出回放就是设置里的样子。叠加层读这两个开关一律经过这里（OverlayFrame、Overlay、TopBarView）。
/// 记下覆盖时设置里的值：之后设置里改了（比如回放中打开 F8 切换），以设置为准、覆盖作废。
/// </summary>
internal static class PanelOverride
{
    private static (bool Value, bool Base)? _taiko;
    private static (bool Value, bool Base)? _lanes;

    /// <summary>太鼓条（和 BPM 框分开）现在该不该显示。</summary>
    public static bool Taiko(Settings s) => _taiko is { } o && o.Base == s.ShowTaiko ? o.Value : s.ShowTaiko;

    /// <summary>下落面板现在该不该显示（4K、6K、8K 都是它）。</summary>
    public static bool Lanes(Settings s) => _lanes is { } o && o.Base == s.ShowLanes ? o.Value : s.ShowLanes;

    public static void ToggleTaiko(Settings s) => _taiko = (!Taiko(s), s.ShowTaiko);

    public static void ToggleLanes(Settings s) => _lanes = (!Lanes(s), s.ShowLanes);

    public static void Clear()
    {
        _taiko = null;
        _lanes = null;
    }
}
