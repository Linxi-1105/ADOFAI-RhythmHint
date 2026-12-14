// 冻结副本，不能改：v2.0.0 标签里 src/RhythmHint.Core/SettingsFields.cs 的公开字段（XmlSerializer 读写的就是这些），
// 用来测「以后写出的 Settings.xml，玩家降级回 2.0.0 也能整份读」。写法同 Settings150.cs：只抄字段，枚举抄成 2.0.0 的值，
// 默认值写成当时的数（自动选键分界 P20、U3 抄成 20、43）。2.0.0 比 1.5.0 多 21 项：对齐屏幕刷新、箭头音符（NoteShape）、音符方向、
// 太鼓条音符时值（ShowNoteValues，2.0.0 发布前加的，样例同时补上）、判定线位置、回放八项（自动保存、快捷键、每关保留、结算按钮、按键面板、常驻、从哪里开始）、六个一号二号互换、强弱拍、两个旧排法标记。
using System.Xml.Serialization;

namespace RhythmHint.Core.Tests.Frozen;

/// <summary>2.0.0 的 RhythmHint.Core.FingeringStyle（旧排法，只为读老文件保留）。</summary>
public enum FingeringStyle200
{
    TimeReset,
    ReviewPreferenceV1,
    SteadyHands,
    ReviewedTime,
    Workbench4K,
    GroupedTime,
}

/// <summary>2.0.0 的 RhythmHint.Core.AccentStrength。</summary>
public enum AccentStrength200
{
    Off,
    Regular,
    High,
}

/// <summary>v2.0.0 的 Settings（75 个字段：比 1.5.0 多 21 项）。</summary>
[XmlRoot("Settings")]
public sealed class Settings200
{
    public bool ShowPreview = true;
    public bool PreviewSound = true;
    public float PreviewVolume = 0.6f;
    public bool ShrinkGameView = true;
    public bool ShowLanes = true;
    public bool NativeFramePacing = true;
    public bool RoundNotes;
    public int NoteShape;
    public bool NotesUpward;
    public bool ShowTaiko = true;
    public bool ShowBpm = true;
    public bool ShowDifficulty = true;
    public bool ShowRealBpm = true;
    public bool ShowChordCount = true;
    public bool ShowNoteValues = true;
    public bool ShowJudgments = true;
    public bool ShowPerfectJudgments = true;
    public bool LanesOnRight;
    public bool TaikoAtBottom;
    public bool LanesInCenter;
    public float UiScale = 1f;
    public float LaneSpeed = 1f;
    public float TaikoSpeed = 1f;
    public float PanelOpacity = 0.92f;
    public float NoteOpacity = 1f;
    public float JudgeLineRaise;
    public int VisualOffsetMs;
    public string KeyLabels = "D F J K";
    public string KeyLabels6 = "S D F J K L";
    public string KeyLabels8 = "A S D F J K L ;";
    public bool LightKeysOnPress = true;
    public string SettingsHotkey = "F8";
    public bool AutoSaveReplays = true;
    public string ReplayHotkey = "F7";
    public int ReplaysPerLevel;
    public bool ShowReplayButton = true;
    public bool ShowReplayKeys = true;
    public bool PinReplayKeys = true;
    public int ReplayStartSeconds = 10;
    public string Language = string.Empty;
    public string LatestVersion = string.Empty;
    public bool AutoUpdate = true;
    public int GuideVersion;
    public int ChordAngleDeg = 30;
    public int ResetWindowMs = 130;
    public int ChordFocusMs = 450;
    public int JackWindowMs = 150;
    public bool UseRoll = true;
    public bool OuterRoll = true;
    public bool SwapLeft4;
    public bool SwapRight4;
    public bool SwapLeft6;
    public bool SwapRight6;
    public bool SwapLeft8;
    public bool SwapRight8;
    public AccentStrength200 Accent = AccentStrength200.Off;
    public FingeringStyle200 Style = FingeringStyle200.TimeReset;
    public bool UseSteadyHands;
    public bool UseReviewedTime;
    public bool UseWorkbench4K;
    public bool UseGroupedTime;
    public int DefaultsRevision;
    public int ReviewShortMinGapMs = 60;
    public float ReviewShortMaxGapMs = 82.5f;
    public int ReviewShortMinNotes = 4;
    public int ReviewShortMaxNotes = 5;
    public float ReviewTimingToleranceMs = 1f;
    public bool UseCustomFingering = true;
    public string FingeringChoices = string.Empty;
    public bool LeftHanded;
    public bool ChordsOnOtherHand;
    public bool AutoKeyCount = true;
    public int KeyCount = 4;
    public int SixKeysFromTier = 20;
    public int EightKeysFromTier = 43;
}
