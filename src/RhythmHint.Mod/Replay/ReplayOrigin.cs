namespace RhythmHint;

/// <summary>回放为播别的关卡把它载入之前，玩家所在的地方（场景名、游戏记的自制关卡文件、官方关卡编号），退出回放时回到这里。</summary>
internal sealed record ReplayOrigin(string Scene, string[]? LevelPaths, string? InternalLevel);
