using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace RhythmHint;

/// <summary>
/// 回放用到的 Harmony 补丁（2026-12-08 用户放开补丁限制，起因就是要做游戏内回放）。每个补丁单独装，装不上只关掉用到它的部分：
/// 录制要前四个，重演还要接下来四个，倍速再要最后三个。补丁只在回放中改游戏的行为（扔掉真实按键、注入录下的按键、暂停不弹菜单、不写成绩），
/// 平时只读，不改判定。
/// </summary>
internal static class ReplayPatches
{
    private const string HarmonyId = "RhythmHint.Replay";

    private static Harmony? _harmony;

    /// <summary>录制用的补丁都装上了。</summary>
    public static bool RecordReady { get; private set; }

    /// <summary>重演用的补丁都装上了（含录制的）。</summary>
    public static bool PlayReady { get; private set; }

    /// <summary>倍速用的补丁（按录制结果判定、倍速下不过载）也装上了；没装上时回放只能原速。</summary>
    public static bool ForceReady { get; private set; }

    public static void Apply()
    {
        if (_harmony != null)
        {
            return;
        }

        _harmony = new Harmony(HarmonyId);
        // scrController.ProcessKeyInputs(long)：游戏把这一时刻按下、松开的键放进 keyDownMask / keyUpMask 后逐个时刻调用它。
        // 非补不可：按键的系统时间戳只在这里出现，游戏不保存；在这里读才和游戏判定用的是同一批按键、同一个时间
        var keys = Try("scrController.ProcessKeyInputs", () => Prefix(ProcessKeyInputsTarget(), nameof(ReplayHooks.ProcessKeyInputsPrefix)));
        // scrPlanet.SwitchChosen(long?)：每一次判定都走这里。非补不可：偏差毫秒数只是它的局部变量，游戏不保存
        var hit = Try("scrPlanet.SwitchChosen", () => PrefixPostfix(SwitchChosenTarget(), nameof(ReplayHooks.SwitchChosenPrefix), nameof(ReplayHooks.SwitchChosenPostfix)));
        // scrMarginTracker.AddHit(HitMargin)：SwitchChosen 里把判定种类记进成绩，在这里拿到种类（太快不前进的也有）
        var margin = Try("scrMarginTracker.AddHit", () => Postfix(AddHitTarget(), nameof(ReplayHooks.AddHitPostfix)));
        // scrController.OnPlayerDied：死亡原因（漏按、过载、多押）只在参数里
        var died = Try("scrController.OnPlayerDied", () => Postfix(OnPlayerDiedTarget(), nameof(ReplayHooks.OnPlayerDiedPostfix)));
        RecordReady = keys && hit && margin && died;

        // scrController.UpdateInput()：每帧从 AsyncInputManager.keyQueue 取按键。非补不可：回放时要在它取之前
        // 扔掉玩家的真实按键、放进录下的按键，游戏才会按原样重演（星球、长按、多押、判定字都是游戏自己的）
        var inject = Try("scrController.UpdateInput", () => Prefix(UpdateInputTarget(), nameof(ReplayHooks.UpdateInputPrefix)));
        // PauseMenu.Show：回放里暂停复用游戏自己的暂停（停音乐、停时间），但不弹暂停菜单
        var pause = Try("PauseMenu.Show", () => Prefix(PauseMenuShowTarget(), nameof(ReplayHooks.PauseMenuShowPrefix)));
        // scrPlayerManager.AnyValidInputWasTriggered：死亡、通关画面「按任意键重来 / 继续」用它。回放中返回 false，
        // 免得玩家按回放的快捷键时游戏自己重开这一关（游戏操作的按键在回放里已经被扔掉，用不到它）；
        // 鼠标停在死亡画面的「观看这一局」按钮上时也返回 false（鼠标键在游戏里也算按键，点按钮不能同时重来）。
        // 回放每次重开后游戏停在「按任意键开始」，这时返回一次 true 替玩家开始（见 ReplayPlayer.StartPressDue）
        var anyKey = Try("scrPlayerManager.AnyValidInputWasTriggered", () => Postfix(AnyValidInputTarget(), nameof(ReplayHooks.AnyValidInputPostfix)));
        // scrMistakesManager.SaveCustom：自制关卡死亡、通关时游戏用它写最佳进度、首次通关、速度试炼记录。非补不可：
        // 回放是重演录下的按键，回放里死亡、通关都不能当成玩家的新成绩。回放中跳过它、返回「没有新纪录」
        var save = Try("scrMistakesManager.SaveCustom", () => Prefix(SaveCustomTarget(), nameof(ReplayHooks.SaveCustomPrefix)));
        PlayReady = RecordReady && inject && pause && anyKey && save;

        // scrMisc.GetHitMarginInSec / GetHitMarginInDeg：判定种类。非补不可：倍速不是 1× 时游戏的判定窗口按毫秒下限变化，
        // 同一下可能判出不同结果（原本死了、慢放时没死）。回放中把这一下的结果换成录制时的，只在回放里、只换正在注入的那一下
        var forceSec = Try("scrMisc.GetHitMarginInSec", () => Postfix(HitMarginInSecTarget(), nameof(ReplayHooks.HitMarginPostfix)));
        var forceDeg = Try("scrMisc.GetHitMarginInDeg", () => Postfix(HitMarginInDegTarget(), nameof(ReplayHooks.HitMarginPostfix)));
        // scrFailBar.Damage：过载计数。倍速下按键间隔的真实时间变了，过载条会多涨或少涨，回放中倍速不是 1× 时不涨，死不死照录制
        var failBar = Try("scrFailBar.Damage", () => Prefix(FailBarDamageTarget(), nameof(ReplayHooks.FailBarDamagePrefix)));
        ForceReady = PlayReady && forceSec && forceDeg && failBar;
        Main.Mod.Logger.Log($"回放：补丁{(ForceReady ? "已全部装上" : PlayReady ? "倍速相关的没装上，回放只能原速" : RecordReady ? "只装上录制部分，重演关闭" : "没装全，回放关闭")}");
    }

    public static void Remove()
    {
        _harmony?.UnpatchAll(HarmonyId);
        _harmony = null;
        RecordReady = PlayReady = ForceReady = false;
    }

    private static bool Try(string what, Action patch)
    {
        try
        {
            patch();
            return true;
        }
        catch (Exception ex) when (ex is TypeLoadException or MissingMemberException or HarmonyException or ArgumentException or NullReferenceException)
        {
            Main.Mod.Logger.Warning($"回放：补丁 {what} 装不上（{ex.GetType().Name}：{ex.Message}），回放关闭，其他功能照常");
            return false;
        }
    }

    private static void Prefix(MethodBase target, string hook) =>
        _harmony!.Patch(target, prefix: new HarmonyMethod(typeof(ReplayHooks).GetMethod(hook, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)));

    private static void Postfix(MethodBase target, string hook) =>
        _harmony!.Patch(target, postfix: new HarmonyMethod(typeof(ReplayHooks).GetMethod(hook, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)));

    private static void PrefixPostfix(MethodBase target, string prefix, string postfix) =>
        _harmony!.Patch(target,
            prefix: new HarmonyMethod(typeof(ReplayHooks).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)),
            postfix: new HarmonyMethod(typeof(ReplayHooks).GetMethod(postfix, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)));

    // 找目标方法：游戏类型只写在不内联的方法里，缺了只在这里抛
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MethodBase ProcessKeyInputsTarget() => Need(AccessTools.Method(typeof(scrController), "ProcessKeyInputs", new[] { typeof(long) }), "scrController.ProcessKeyInputs");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MethodBase SwitchChosenTarget() => Need(AccessTools.Method(typeof(scrPlanet), "SwitchChosen", new[] { typeof(long?) }), "scrPlanet.SwitchChosen");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MethodBase AddHitTarget() => Need(AccessTools.Method(typeof(scrMarginTracker), "AddHit", new[] { typeof(HitMargin) }), "scrMarginTracker.AddHit");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MethodBase OnPlayerDiedTarget() => Need(AccessTools.Method(typeof(scrController), "OnPlayerDied"), "scrController.OnPlayerDied");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MethodBase UpdateInputTarget() => Need(AccessTools.Method(typeof(scrController), "UpdateInput", Type.EmptyTypes), "scrController.UpdateInput");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MethodBase PauseMenuShowTarget() => Need(AccessTools.Method(typeof(PauseMenu), "Show"), "PauseMenu.Show");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MethodBase AnyValidInputTarget() => Need(AccessTools.Method(typeof(scrPlayerManager), "AnyValidInputWasTriggered", Type.EmptyTypes), "scrPlayerManager.AnyValidInputWasTriggered");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MethodBase HitMarginInSecTarget() => Need(AccessTools.Method(typeof(scrMisc), "GetHitMarginInSec"), "scrMisc.GetHitMarginInSec");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MethodBase HitMarginInDegTarget() => Need(AccessTools.Method(typeof(scrMisc), "GetHitMarginInDeg"), "scrMisc.GetHitMarginInDeg");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MethodBase FailBarDamageTarget() => Need(AccessTools.Method(typeof(scrFailBar), "Damage", new[] { typeof(float) }), "scrFailBar.Damage");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MethodBase SaveCustomTarget() => Need(AccessTools.Method(typeof(scrMistakesManager), "SaveCustom"), "scrMistakesManager.SaveCustom");

    private static MethodBase Need(MethodBase? method, string name) => method ?? throw new MissingMethodException(name);
}

/// <summary>补丁的处理方法。参数名要和游戏方法的参数名一样（Harmony 按名字传）。出错只记日志、不往游戏里抛。</summary>
internal static class ReplayHooks
{
    internal static void ProcessKeyInputsPrefix(long eventTick) => Guard(() => ReplayRecorder.OnKeyInputs(eventTick));

    internal static void SwitchChosenPrefix(scrPlanet __instance, long? hitTick) => Guard(() => ReplayRecorder.BeginHit(__instance, hitTick));

    internal static void SwitchChosenPostfix(scrPlanet __result) => Guard(() => ReplayRecorder.EndHit(__result));

    internal static void AddHitPostfix(HitMargin hit) => Guard(() => ReplayRecorder.OnMargin(hit.ToString()));

    internal static void OnPlayerDiedPostfix(bool overload, bool multipress) => Guard(() => ReplayRecorder.OnDied(overload, multipress));

    internal static void UpdateInputPrefix() => Guard(ReplayPlayer.Inject);

    /// <summary>返回 false 时不执行游戏原来的 Show。</summary>
    internal static bool PauseMenuShowPrefix() => !ReplayPlayer.SuppressPauseMenu;

    /// <summary>回放中正在判定注入的那一下时，把游戏算出的判定换成录制时的。</summary>
    internal static void HitMarginPostfix(ref HitMargin __result)
    {
        var forced = ReplayPlayer.ForcedMargin;
        if (forced == null)
        {
            return;
        }

        try
        {
            if (Enum.TryParse<HitMargin>(forced, out var margin))
            {
                ReplayPlayer.NoteForced(__result.ToString() != forced);
                __result = margin;
            }
        }
        catch (Exception ex)
        {
            Main.Mod.Logger.Error($"回放：按录制结果判定出错：{ex.Message}");
        }
    }

    internal static void AnyValidInputPostfix(ref bool __result)
    {
        if (ReplayPlayer.StartPressDue)
        {
            ReplayPlayer.ConsumeStartPress();
            __result = true; // 重开后替玩家按「任意键开始」
            return;
        }

        if (ReplayPlayer.Active || ReplayHud.PointerOverButton)
        {
            __result = false;
        }
    }

    /// <summary>回放中不写成绩：跳过原方法，结果是「没有新纪录」（游戏据此不放掌声、不显示新纪录）。</summary>
    internal static bool SaveCustomPrefix(ref scrMistakesManager.EndLevelInfo __result)
    {
        if (!ReplayPlayer.Active)
        {
            return true;
        }

        __result = new scrMistakesManager.EndLevelInfo { endLevelType = EndLevelType.None, newBestType = NewBestType.None };
        return false;
    }

    /// <summary>返回 false 时过载条不涨（只在回放中、倍速不是录制时的速度时）。</summary>
    internal static bool FailBarDamagePrefix() => !ReplayPlayer.SuppressOverload;

    private static bool _reported;

    private static void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            // 补丁里的意外错误不能让游戏的方法跟着出错：只记一次日志，之后静默
            if (!_reported)
            {
                _reported = true;
                Main.Mod.Logger.Error($"回放：补丁处理出错（之后不再记录）：{ex}");
            }
        }
    }
}
