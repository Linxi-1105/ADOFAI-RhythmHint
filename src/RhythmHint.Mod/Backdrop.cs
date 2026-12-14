using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace RhythmHint;

/// <summary>
/// 磨砂玻璃的底（2026-12-14 用户：设置界面的卡片尽量做成磨砂玻璃的质感，像苹果那样，但要照顾性能）。
/// 只模糊一次：在最后一个画到屏幕的相机画完以后（CameraEvent.AfterEverything，IMGUI 还没画，设置窗口自己不会被拍进去），
/// 用 CommandBuffer 把画面拷出来、每次缩一半缩到 1/16、再放回 1/8，最后只裁出窗口那一块，得到一张很糊的小图；
/// 设置窗口先画这张图，再叠半透明的深色底和色晕，卡片在上面叠更亮的半透明层（<see cref="WindowSkin.Glass"/>）。
/// 后方的提示画面在动，所以窗口开着时每帧都做；图很小（1180 × 820 的窗口在 2560 × 1600 下约 220 × 150），代价很小。
/// 精简动效、找不到相机、出错时不做，窗口退回不透明的底。写成共用的，以后手序编辑器也可以用。
/// </summary>
internal static class Backdrop
{
    private const int Steps = 4;            // 缩几次：1/2、1/4、1/8、1/16
    private const int RescanFrames = 60;    // 每隔多少帧重新找一次最后的相机（换场景时相机会换）

    private static readonly Camera[] Cameras = new Camera[32];
    private static readonly int[] Ids = { Shader.PropertyToID("_RhythmHintBlur0"), Shader.PropertyToID("_RhythmHintBlur1"), Shader.PropertyToID("_RhythmHintBlur2"), Shader.PropertyToID("_RhythmHintBlur3") };
    private static Camera? _camera;
    private static CommandBuffer? _buffer;
    private static RenderTexture? _crop;     // 裁出来的窗口那一块（已经模糊）
    private static Rect _request;            // 设置窗口这一帧在屏幕上的范围（像素，左上角为原点）
    private static int _requestFrame = -100;
    private static int _scanFrame = -RescanFrames;
    private static bool _failed;
    private static bool _ready;              // 这一帧的模糊图已经做好

    /// <summary>窗口这一帧要用磨砂底（OnGUI 里调用，给出窗口在屏幕上的范围）。下一帧的 Update 照这个范围准备图。</summary>
    public static void Request(Rect screenRect)
    {
        _request = screenRect;
        _requestFrame = Time.frameCount;
    }

    /// <summary>这一帧有没有做好的模糊图（窗口画底时用；没有就画不透明的底）。</summary>
    public static Texture? Image => _ready && !_failed && _crop != null && _crop.IsCreated() ? _crop : null;

    /// <summary>每帧调用一次（Overlay 的 Update）：最近两帧有人要就挂上、更新命令；没人要就摘掉、放掉贴图。</summary>
    public static void Update()
    {
        var wanted = !_failed && !Motion.Reduced && Time.frameCount - _requestFrame <= 2 && _request.width >= 16 && _request.height >= 16;
        if (!wanted)
        {
            Detach();
            return;
        }

        try
        {
            if (_camera == null || !_camera.isActiveAndEnabled || Time.frameCount - _scanFrame >= RescanFrames)
            {
                _scanFrame = Time.frameCount;
                var last = LastScreenCamera();
                if (last != _camera)
                {
                    Detach();
                    _camera = last;
                    if (_camera != null)
                    {
                        Main.Mod.Logger.Log($"磨砂玻璃：挂在相机 {_camera.name}（深度 {_camera.depth}），屏幕 {Screen.width} × {Screen.height}");
                    }
                }
            }

            if (_camera == null)
            {
                _ready = false;
                return;
            }

            Record();
        }
        catch (Exception ex)
        {
            // 只是好看：出错就不再做，窗口退回不透明的底，只记一次
            _failed = true;
            Detach();
            Main.Mod.Logger.Warning($"磨砂玻璃出错，之后不再做（设置窗口用不透明的底）：{ex.Message}");
        }
    }

    /// <summary>画到屏幕上（不画进贴图）、开着的相机里深度最大的一个：它画完时屏幕上就是 IMGUI 之前的整个画面。</summary>
    private static Camera? LastScreenCamera()
    {
        var count = Math.Min(Camera.allCamerasCount, Cameras.Length);
        Camera.GetAllCameras(Cameras);
        Camera? best = null;
        for (var i = 0; i < count; i++)
        {
            var c = Cameras[i];
            if (c != null && c.isActiveAndEnabled && c.targetTexture == null && (best == null || c.depth >= best.depth))
            {
                best = c;
            }
        }

        Array.Clear(Cameras, 0, Cameras.Length);
        return best;
    }

    /// <summary>重写这一帧的命令：拷屏、缩小几次再放大一次，最后把窗口那一块裁进 <see cref="_crop"/>。</summary>
    private static void Record()
    {
        int w = Screen.width, h = Screen.height;
        var cropW = Mathf.Max(8, Mathf.CeilToInt(_request.width / 8));
        var cropH = Mathf.Max(8, Mathf.CeilToInt(_request.height / 8));
        if (_crop == null || _crop.width != cropW || _crop.height != cropH)
        {
            Release();
            _crop = new RenderTexture(cropW, cropH, 0, RenderTextureFormat.ARGB32) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "RhythmHintBackdrop" };
            _crop.Create();
        }

        if (_buffer == null)
        {
            _buffer = new CommandBuffer { name = "RhythmHint backdrop" };
            _camera!.AddCommandBuffer(CameraEvent.AfterEverything, _buffer);
        }

        _buffer.Clear();
        var ids = Ids; // 每帧重写命令时不新建数组、不拼名字
        RenderTargetIdentifier source = BuiltinRenderTextureType.CurrentActive;
        for (var i = 0; i < Steps; i++)
        {
            _buffer.GetTemporaryRT(ids[i], Mathf.Max(1, w >> (i + 1)), Mathf.Max(1, h >> (i + 1)), 0, FilterMode.Bilinear, RenderTextureFormat.ARGB32);
            _buffer.Blit(source, ids[i]);
            source = ids[i];
        }

        // 从 1/16 放回 1/8：双线性再抹一遍，块状的边更圆
        _buffer.Blit(ids[Steps - 1], ids[Steps - 2]);

        // 只裁窗口那一块（贴图坐标原点在左下角）
        var scale = new Vector2(_request.width / w, _request.height / h);
        var offset = new Vector2(_request.x / w, 1 - ((_request.y + _request.height) / h));
        _buffer.Blit(ids[Steps - 2], _crop, scale, offset);
        for (var i = 0; i < Steps; i++)
        {
            _buffer.ReleaseTemporaryRT(ids[i]);
        }

        _ready = true;
    }

    private static void Detach()
    {
        _ready = false;
        if (_buffer != null)
        {
            if (_camera != null)
            {
                _camera.RemoveCommandBuffer(CameraEvent.AfterEverything, _buffer);
            }

            _buffer.Release();
            _buffer = null;
        }

        _camera = null;
        Release();
    }

    private static void Release()
    {
        if (_crop != null)
        {
            _crop.Release();
            UnityEngine.Object.Destroy(_crop);
            _crop = null;
        }
    }
}
