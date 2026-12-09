using System.Runtime.CompilerServices;
using UnityEngine;

namespace RhythmHint;

/// <summary>
/// 把游戏世界里的点换算成 IMGUI 坐标（原点左上角，单位像素）。游戏画面由 scrCamera.camobj 拍：
/// 平常直接画到屏幕上（自适应游戏画幅缩在一块区域里时，WorldToScreenPoint 已经算进去）；
/// 开了渲染贴图时（scrCamera.SetupRTCam：部分滤镜、自定义帧率）先画到和屏幕一样大的贴图上，再由 Overlaycam 拍一块贴着这张图的面片（quad）显示，
/// 这时先换算到贴图上的位置，再经面片和 Overlaycam 换算到屏幕。面片是 1×1、中心在原点的：
/// 游戏把它放大成 (2 × 正交大小 × 宽高比, 2 × 正交大小)，正好铺满 Overlaycam 的画面。
/// </summary>
internal readonly struct TileProjector
{
    private readonly Camera _camera;
    private readonly Transform? _quad;
    private readonly Camera? _overlay;

    private TileProjector(Camera camera, Transform? quad, Camera? overlay)
    {
        _camera = camera;
        _quad = quad;
        _overlay = overlay;
    }

    /// <summary>
    /// 读游戏现在的摄像机；读不到、或者画到贴图上却找不到显示它的面片时为 false（这一帧不画）。
    /// scrController.camy、scrCamera.camobj / quad / Overlaycam 是 1.5.1 之前没用过的接口，只写在这个方法里、不内联：
    /// 旧版游戏缺哪个时第一次调用就抛 MissingMemberException，由调用处接住、只关掉用到它的功能（同 JudgmentApi 的规矩；回放的砖旁毫秒数在 ReplayHud 里用）。
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryCreate(out TileProjector projector)
    {
        projector = default;
        var controller = ADOBase.controller;
        var game = controller != null ? controller.camy : null;
        var camera = game != null ? game.camobj : null;
        if (game == null || camera == null || !camera.isActiveAndEnabled)
        {
            return false;
        }

        if (camera.targetTexture == null)
        {
            projector = new TileProjector(camera, null, null);
            return true;
        }

        var quad = game.quad;
        var overlay = game.Overlaycam;
        if (quad == null || !quad.activeInHierarchy || overlay == null || !overlay.isActiveAndEnabled)
        {
            return false;
        }

        projector = new TileProjector(camera, quad.transform, overlay);
        return true;
    }

    /// <param name="gui">换算出的 IMGUI 坐标。</param>
    /// <param name="unit">这一点处 1 个世界单位在屏幕上多少像素（沿镜头的横向量，镜头转了、缩放了也对）。</param>
    public bool TryProject(Vector3 world, out Vector2 gui, out float unit)
    {
        var half = _camera.transform.right * 0.5f;
        if (!TryScreen(world, out var center) || !TryScreen(world - half, out var left) || !TryScreen(world + half, out var right))
        {
            gui = default;
            unit = 0;
            return false;
        }

        gui = new Vector2(center.x, Screen.height - center.y);
        unit = Vector2.Distance(left, right);
        return true;
    }

    /// <summary>只换算位置、不量大小（一帧要换算很多块砖时用）。</summary>
    public bool TryPoint(Vector3 world, out Vector2 gui)
    {
        if (!TryScreen(world, out var screen))
        {
            gui = default;
            return false;
        }

        gui = new Vector2(screen.x, Screen.height - screen.y);
        return true;
    }

    /// <summary>屏幕坐标（原点左下角）；在镜头后面、算出来不是有限数时为 false。</summary>
    private bool TryScreen(Vector3 world, out Vector2 screen)
    {
        Vector3 point;
        if (_quad == null || _overlay == null)
        {
            point = _camera.WorldToScreenPoint(world);
        }
        else
        {
            var view = _camera.WorldToViewportPoint(world);
            var rect = _camera.rect;
            var onQuad = new Vector3(rect.x + (view.x * rect.width) - 0.5f, rect.y + (view.y * rect.height) - 0.5f, 0);
            point = _overlay.WorldToScreenPoint(_quad.TransformPoint(onQuad));
            point.z = view.z;
        }

        screen = point;
        return point.z > 0 && !float.IsNaN(point.x) && !float.IsNaN(point.y) && !float.IsInfinity(point.x) && !float.IsInfinity(point.y);
    }
}
