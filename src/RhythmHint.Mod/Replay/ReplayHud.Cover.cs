using System.Globalization;
using RhythmHint.Core;

namespace RhythmHint;

/// <summary>
/// 打开回放时的加载过渡（2026-12-14 用户：加一个加载界面过渡的 MG 动画）：用 Mod 统一的加载界面（<see cref="LoadingScreen"/>，金色）。
/// 开始播一局时先盖上整个屏幕（提示面板、太鼓条一起盖住），盖满以后 <see cref="ReplayController"/> 才去载入关卡或重开，
/// 游戏自己的擦黑、换场景、面板滑进来都在幕布后面；幕布上写「回放」、曲名、从哪里开始和录制时间、加载条。
/// 游戏到了起点（新的一局进了开局状态，预备拍开始）、画面稳下来就揭开，赶在开始播放之前露出游戏
/// （2026-12-14 用户录屏：原来等开始播放才揭开，过渡还没消失回放就开始了）。跳转、换倍速、对齐不盖。
/// </summary>
internal sealed partial class ReplayHud
{
    /// <summary>幕布已经盖满（或没有过渡、画过渡出错）：可以载入关卡、重开了。</summary>
    public static bool CoverReady => LoadingScreen.Covered;

    /// <summary>
    /// 开始播一局时调用：盖上幕布，直到游戏到了起点（<see cref="ReplayController.Loading"/> 结束、<see cref="ReplayPlayer.Arrived"/>）并且画面稳下来。
    /// note 是从哪里开始（如「从死亡前 10 秒开始」）；null 时按这一局写从头或从第几块开始。
    /// 返回是否已经整个盖住（还在载入时又换了一局）：盖住了调用方马上动手，否则等 <see cref="CoverReady"/>。
    /// </summary>
    public static bool Opening(ReplayRecording recording, string? note)
    {
        var title = ReplayShelf.TitleOf(recording.DisplayTitle, recording.LevelPath);
        var start = note ?? (recording.StartFloor > 0 ? Lang.T("从第 {0} 块开始", recording.StartFloor) : Lang.T("从头开始"));
        var when = recording.RecordedAt.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        return LoadingScreen.Begin(WindowSkin.Gold, Lang.T("回放"), title, start, when, Progress);
    }

    /// <summary>加载条按阶段往前填：等盖满、载入关卡、重开，到了起点就准备好。</summary>
    private static LoadingScreen.Status Progress()
    {
        var starting = ReplayPlayer.Starting && !ReplayPlayer.Arrived;
        return ReplayController.Launching ? new(0.1f, false)
            : ReplayController.Loading ? new(0.55f, false)
            : starting ? new(0.85f, false)
            : new(1f, true);
    }
}
