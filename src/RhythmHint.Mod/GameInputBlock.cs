using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace RhythmHint;

/// <summary>
/// 设置窗口在搜索框里打字、录按键时，不让游戏收到这些按键（2026-12-08 用户去掉了「窗口里不放输入框、不录按键」的限制）。
/// 游戏读键盘有异步输入 SkyHook（scrController.UpdateInput 从队列取）和按帧读的 RDInput（RDInputType_Keyboard，同步输入、菜单、选关）两条路，两边都补；
/// 「按任意键继续」的画面（死亡、通关）另走 scrPlayerManager.AnyValidInputWasTriggered，一起补。
/// 补丁只在 <see cref="Capturing"/> 为真时起作用，平时原样放行；装不上时 <see cref="Ready"/> 为假，
/// 设置窗口退回不打字的做法（搜索框只能点「遇到问题」，键位用屏幕键盘选），其他功能照常。
/// </summary>
internal static class GameInputBlock
{
    private const string HarmonyId = "RhythmHint.SettingsInput";

    private static Harmony? _harmony;

    /// <summary>两个补丁都装上了：设置窗口可以放输入框、录按键。</summary>
    public static bool Ready { get; private set; }

    /// <summary>设置窗口正占用键盘（搜索框有焦点，或正在录一个键）。每帧由设置窗口写。</summary>
    public static bool Capturing { get; set; }

    public static void Apply()
    {
        if (_harmony != null)
        {
            return;
        }

        _harmony = new Harmony(HarmonyId);
        try
        {
            // scrController.UpdateInput()：游戏每帧在这里读按键（异步输入从 AsyncInputManager.keyQueue 取）。
            // 非补不可：在窗口里打字时游戏照样收到按键，菜单里星球会转、关卡里会判定。打字时跳过它，并扔掉这期间排队的异步按键
            _harmony.Patch(UpdateInputTarget(), prefix: Hook(nameof(UpdateInputPrefix)));
            // scrPlayerManager.AnyValidInputWasTriggered()：死亡、通关画面「按任意键重来 / 继续」用它，打字时当作没按
            _harmony.Patch(AnyValidInputTarget(), postfix: Hook(nameof(AnyValidInputPostfix)));
            // RDInputType_Keyboard：同步输入（关掉异步输入时）和菜单、选关界面按帧读键盘走这里（2026-12-09 用户实测：只补 UpdateInput 时录键位，菜单里的星球还会动）。
            // Main / MainIgnoreActive 是「这一帧按了几个游戏键」，CheckKeyState / CheckAnyKeyState 是某个（某几个）键的状态，打字时都当作没按
            _harmony.Patch(KeyboardTarget("Main"), prefix: Hook(nameof(CountPrefix)));
            _harmony.Patch(KeyboardTarget("MainIgnoreActive"), prefix: Hook(nameof(CountPrefix)));
            _harmony.Patch(KeyboardTarget("CheckKeyState"), prefix: Hook(nameof(StatePrefix)));
            _harmony.Patch(KeyboardTarget("CheckAnyKeyState"), prefix: Hook(nameof(StatePrefix)));
            Ready = true;
        }
        catch (Exception ex) when (ex is TypeLoadException or MissingMemberException or AmbiguousMatchException or HarmonyException or ArgumentException or NullReferenceException)
        {
            // 旧版游戏、游戏更新改了名或给这几个方法加了重载（按名字找不唯一）：只关输入框和录键，设置窗口其余部分照常
            Main.Mod.Logger.Warning($"设置窗口：挡住游戏按键的补丁装不上（{ex.GetType().Name}：{ex.Message}），搜索框不能输入，键位改用屏幕键盘选择");
            _harmony.UnpatchAll(HarmonyId);
            Ready = false;
        }
    }

    public static void Remove()
    {
        _harmony?.UnpatchAll(HarmonyId);
        _harmony = null;
        Ready = false;
        Capturing = false;
    }

    private static HarmonyMethod Hook(string name) =>
        new(typeof(GameInputBlock).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic));

    /// <summary>返回 false 时游戏这一帧不读按键。</summary>
    private static bool UpdateInputPrefix()
    {
        // 回放进行中游戏要照常读按键（回放的补丁也挂在 UpdateInput 上，在这里把录下的按键送进游戏），这时不挡
        if (!Blocking)
        {
            return true;
        }

        try
        {
            DrainKeyQueue();
        }
        catch (Exception ex) when (ex is TypeLoadException or MissingMemberException)
        {
            // 没有异步输入的旧版游戏：只靠跳过 UpdateInput 挡住 Unity 输入
        }

        return false;
    }

    /// <summary>键盘这一帧按了几个键：打字、录键时当作 0。</summary>
    private static bool CountPrefix(ref int __result)
    {
        if (!Blocking)
        {
            return true;
        }

        __result = 0;
        return false;
    }

    /// <summary>某个键的状态：打字、录键时当作没按。</summary>
    private static bool StatePrefix(ref bool __result)
    {
        if (!Blocking)
        {
            return true;
        }

        __result = false;
        return false;
    }

    /// <summary>要不要挡：设置窗口占着键盘，且不在回放（回放靠游戏照常读键重演）。</summary>
    private static bool Blocking => Capturing && !ReplayPlayer.Active;

    private static void AnyValidInputPostfix(ref bool __result)
    {
        if (Blocking)
        {
            __result = false;
        }
    }

    // 游戏类型只写在不内联的方法里，缺了只在调用处抛
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DrainKeyQueue()
    {
        while (AsyncInputManager.keyQueue.TryDequeue(out _))
        {
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MethodBase UpdateInputTarget() =>
        AccessTools.Method(typeof(scrController), "UpdateInput", Type.EmptyTypes) ?? throw new MissingMethodException("scrController.UpdateInput");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MethodBase KeyboardTarget(string name) =>
        AccessTools.Method(typeof(RDInputType_Keyboard), name) ?? throw new MissingMethodException("RDInputType_Keyboard." + name);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static MethodBase AnyValidInputTarget() =>
        AccessTools.Method(typeof(scrPlayerManager), "AnyValidInputWasTriggered", Type.EmptyTypes)
        ?? throw new MissingMethodException("scrPlayerManager.AnyValidInputWasTriggered");
}
