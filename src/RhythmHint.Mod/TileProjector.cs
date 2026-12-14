using System.Runtime.CompilerServices;
using UnityEngine;

namespace RhythmHint;

/// <summary>
/// 把游戏世界里的点换算成 IMGUI 坐标（原点左上角，单位像素）。游戏画面由 scrCamera.camobj 拍：
/// 平常直接画到屏幕上（自适应游戏画幅缩在一块区域里时，WorldToScreenPoint 已经算进去）；
/// 开了渲染贴图时（scrCamera.SetupRTCam：部分滤镜、自定义帧率）先画到和屏幕一样大的贴图上，再由 Overlaycam 拍一块贴着这张图的面片（quad）显示，
/// 这时先换算到贴图上的位置，再经面片和 Overlaycam 换算到屏幕。面片是 1×1、中心在原点的：
/// 游戏把它放大成 (2 × 正交大小 × 宽高比, 2 × 正交大小)，正好铺满 Overlaycam 的画面。
/// 关卡开了自定义帧率（SetFrameRate）时，摄像机每帧照样画到贴图上，面片上显示的却是按自定义帧率才拷一次的另一张图，
/// 画面比摄像机慢；这时按拷图那一刻记下的摄像机矩阵换算（<see cref="CaptureShown"/>，回放的补丁在游戏拷图后调用），
/// 标记才和看到的画面对得上（2026-12-09 用户：画面缩放这类特效时标记对不上）。
/// </summary>
internal readonly struct TileProjector
{
    private static Frozen? _shown;

    private readonly Camera _camera;
    private readonly Transform? _quad;
    private readonly Camera? _overlay;
    private readonly Frozen? _frozen;

    private TileProjector(Camera camera, Transform? quad, Camera? overlay, Frozen? frozen)
    {
        _camera = camera;
        _quad = quad;
        _overlay = overlay;
        _frozen = frozen;
    }

    /// <summary>游戏按自定义帧率把画面拷到面片上时，记下这时摄像机的矩阵和视口（scrCamera.UpdateCustomFrameRateScreen 之后调用）。</summary>
    public static void CaptureShown(Camera camera) => _shown = new Frozen(camera.worldToCameraMatrix, camera.projectionMatrix, camera.rect);

    /// <summary>换算方式的粗略指纹（日志只在它变了时记）：正交大小按 10% 一档、视口、镜头角度按 5° 一档、是否画到贴图、是否自定义帧率。</summary>
    public string Key =>
        $"{Mathf.RoundToInt(Mathf.Log(Mathf.Max(0.01f, _camera.orthographicSize)) / 0.0953f)}|{_camera.rect}|{Mathf.RoundToInt(_camera.transform.eulerAngles.z / 5)}|{_quad != null}|{_frozen != null}";

    /// <summary>摄像机的正交大小（关卡的镜头缩放就是改它）。以下几项给日志对照用。</summary>
    public float Zoom => _camera.orthographicSize;

    /// <summary>摄像机的视口（Mod 缩小游戏画面时改它）。</summary>
    public Rect Viewport => _camera.rect;

    /// <summary>镜头角度（度）。</summary>
    public float Angle => _camera.transform.eulerAngles.z;

    /// <summary>画到贴图再由面片显示。</summary>
    public bool ToTexture => _quad != null;

    /// <summary>按自定义帧率拷图时记下的矩阵换算。</summary>
    public bool CustomFrame => _frozen != null;

    /// <summary>画到贴图时显示它的面片和 Overlaycam（位置、大小、正交大小、视口）和贴图大小，日志对照用；直接画到屏幕时为 null。</summary>
    public (Vector3 Quad, Vector3 QuadScale, Vector3 Overlay, float OverlayZoom, Rect OverlayRect, int TextureWidth, int TextureHeight)? TextureInfo =>
        _quad == null || _overlay == null ? null
        : (_quad.position, _quad.lossyScale, _overlay.transform.position, _overlay.orthographicSize, _overlay.rect,
            _camera.targetTexture != null ? _camera.targetTexture.width : 0, _camera.targetTexture != null ? _camera.targetTexture.height : 0);

    /// <summary>
    /// 读游戏现在的摄像机；读不到、或者画到贴图上却找不到显示它的面片时为 false（这一帧不画）。
    /// scrController.camy、scrCamera.camobj / quad / Overlaycam 是 1.5.1 之前没用过的接口，只写在这个方法里、不内联：
    /// 旧版游戏缺哪个时第一次调用就抛 MissingMemberException，由调用处接住、只关掉用到它的功能（同 JudgmentApi 的规矩；回放的砖旁毫秒数在 ReplayHud 里用）。
    /// </summary>
    /// <param name="inPicture">
    /// 画进游戏画面（回放的砖上标记在 camobj 渲染过程中用 GL 画，扭曲类滤镜开着时，见 ReplayHud.Picture.cs）：只按 camobj 自己的画面换算，
    /// 不经面片、Overlaycam，也不用自定义帧率拷图时的矩阵（标记跟着这次渲染一起拷过去）。
    /// </param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryCreate(out TileProjector projector, bool inPicture = false)
    {
        projector = default;
        var controller = ADOBase.controller;
        var game = controller != null ? controller.camy : null;
        var camera = game != null ? game.camobj : null;
        if (game == null || camera == null || !camera.isActiveAndEnabled)
        {
            return false;
        }

        if (camera.targetTexture == null || inPicture)
        {
            projector = new TileProjector(camera, null, null, null);
            return true;
        }

        var quad = game.quad;
        var overlay = game.Overlaycam;
        if (quad == null || !quad.activeInHierarchy || overlay == null || !overlay.isActiveAndEnabled)
        {
            return false;
        }

        projector = new TileProjector(camera, quad.transform, overlay, game.enableCustomFPS ? _shown : null);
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
            var view = _frozen is { } frozen ? frozen.Viewport(world) : _camera.WorldToViewportPoint(world);
            var rect = _frozen?.Rect ?? _camera.rect;
            var onQuad = new Vector3(rect.x + (view.x * rect.width) - 0.5f, rect.y + (view.y * rect.height) - 0.5f, 0);
            point = _overlay.WorldToScreenPoint(_quad.TransformPoint(onQuad));
            point.z = view.z;
        }

        screen = point;
        return point.z > 0 && !float.IsNaN(point.x) && !float.IsNaN(point.y) && !float.IsInfinity(point.x) && !float.IsInfinity(point.y);
    }

    /// <summary>某一刻的摄像机：世界到摄像机、投影矩阵和视口。</summary>
    private sealed class Frozen
    {
        public Frozen(Matrix4x4 view, Matrix4x4 projection, Rect rect)
        {
            View = view;
            Projection = projection;
            Rect = rect;
        }

        public Matrix4x4 View { get; }

        public Matrix4x4 Projection { get; }

        public Rect Rect { get; }

        /// <summary>同 Camera.WorldToViewportPoint：x、y 是视口里的 0–1，z 是到摄像机的距离（在前面为正）。</summary>
        public Vector3 Viewport(Vector3 world)
        {
            var eye = View.MultiplyPoint(world);
            var clip = Projection * new Vector4(eye.x, eye.y, eye.z, 1);
            var w = Mathf.Abs(clip.w) < 1e-6f ? 1e-6f : clip.w;
            return new Vector3((clip.x / w * 0.5f) + 0.5f, (clip.y / w * 0.5f) + 0.5f, -eye.z);
        }
    }
}
