using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace RhythmHint;

/// <summary>
/// 手序编辑器轨道预览里的游戏画面（2026-12-14 用户：轨道预览尽量把游戏的原生轨道做进去）。
/// 这一关已经载入在场景里：另放一台正交相机，照游戏主相机的层和背景色，只渲染到卡片大小的 RenderTexture，由编辑器画进卡片。
/// 砖块的贴图、颜色、轨道样式、装饰都是游戏自己画的样子；镜头只对准编辑器给的位置（选中的音符那块砖、播放时的播放头），
/// 不用关卡自带的镜头事件，也不挂游戏主相机上的滤镜，画面干净。
/// 渲染：要更新画面的那一帧把相机打开，由游戏这一帧正常的渲染流程画进 RenderTexture，下一帧关掉（不手动调 Camera.Render，
/// 游戏用内置管线还是可编程管线都一样能画）。
/// 不改游戏状态：只多一台相机；游戏的两颗星球停在游戏暂停的地方，和编辑器选中的地方对不上，
/// 这台相机开始渲染时先把它们的渲染器关掉，渲染完马上照原样打开（内置管线挂 Camera.onPreCull / onPostRender，
/// 可编程管线挂 RenderPipelineManager 的开始、结束渲染；两种都挂上，只认这台相机），星球由编辑器自己画在选中的那块砖上。
/// 读不到主相机、渲染出错时返回 false，编辑器退回自己画的预览；出过一次错就不再试（日志记一次）。
/// </summary>
internal sealed class TrackCamera : IDisposable
{
    private readonly List<Renderer> _hidden = new();
    private readonly List<Renderer> _buffer = new();
    private GameObject? _host;
    private Camera? _camera;
    private RenderTexture? _texture;
    private bool _broken;
    private bool _hooked;
    private int _enabledFrame = -10;

    /// <summary>最近一次渲染的画面；还没渲染、已释放时为 null。</summary>
    public RenderTexture? Texture => _texture;

    /// <summary>出过错，不再用游戏画面。</summary>
    public bool Broken => _broken;

    /// <summary>
    /// 对准 center（世界坐标）在这一帧渲染：画面 width × height 像素，竖着看得见 viewHeight 个世界单位。设置成功返回 true。
    /// 在 Update 里调；不需要更新画面的帧调 <see cref="Idle"/>。
    /// </summary>
    public bool Render(Vector2 center, int width, int height, float viewHeight)
    {
        if (_broken || width < 8 || height < 8)
        {
            return false;
        }

        try
        {
            return RenderNow(center, width, height, viewHeight);
        }
        catch (Exception ex) when (ex is NullReferenceException or MissingMemberException or TypeLoadException or InvalidOperationException or ArgumentException)
        {
            // 游戏接口变了、场景正在切换：不再用游戏画面，编辑器退回自己画的预览
            _broken = true;
            Main.Mod.Logger.Warning($"手序编辑器：轨道预览读不了游戏画面，改用简化的预览：{ex.Message}");
            Dispose();
            return false;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool RenderNow(Vector2 center, int width, int height, float viewHeight)
    {
        var main = Camera.main;
        if (main == null)
        {
            return false;
        }

        Ensure(width, height);
        var cam = _camera!;
        cam.orthographic = true;
        cam.orthographicSize = viewHeight / 2;
        cam.aspect = width / (float)height;
        cam.cullingMask = main.cullingMask & ~(1 << 5); // 不画 UI 层（游戏的界面）
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = main.backgroundColor;
        cam.nearClipPlane = main.nearClipPlane;
        cam.farClipPlane = main.farClipPlane;
        cam.transform.SetPositionAndRotation(new Vector3(center.x, center.y, main.transform.position.z), Quaternion.identity);
        cam.depth = main.depth - 1;
        cam.enabled = true; // 这一帧由游戏的渲染流程画进 RenderTexture
        _enabledFrame = Time.frameCount;
        return true;
    }

    /// <summary>这一帧不用更新画面：上一帧打开的相机关掉（画面留在 RenderTexture 里）。</summary>
    public void Idle()
    {
        if (_camera != null && _camera.enabled && Time.frameCount > _enabledFrame)
        {
            _camera.enabled = false;
        }
    }

    private void BeforeRender(Camera camera)
    {
        if (camera == _camera)
        {
            Guarded(HidePlanets);
        }
    }

    private void AfterRender(Camera camera)
    {
        if (camera == _camera)
        {
            ShowPlanets();
        }
    }

    private void BeforeRender(ScriptableRenderContext context, Camera camera) => BeforeRender(camera);

    private void AfterRender(ScriptableRenderContext context, Camera camera) => AfterRender(camera);

    /// <summary>渲染回调里出错：不能往外抛（会打断游戏的渲染），记一次、以后不再用游戏画面。</summary>
    private void Guarded(Action run)
    {
        try
        {
            run();
        }
        catch (Exception ex) when (ex is NullReferenceException or MissingMemberException or TypeLoadException)
        {
            _broken = true;
            Main.Mod.Logger.Warning($"手序编辑器：轨道预览藏不了游戏的星球，改用简化的预览：{ex.Message}");
        }
    }

    private void Ensure(int width, int height)
    {
        if (_host == null)
        {
            _host = new GameObject("RhythmHint Track Preview") { hideFlags = HideFlags.HideAndDontSave };
            _camera = _host.AddComponent<Camera>();
            _camera.enabled = false; // 平时不渲染，要更新画面的那一帧才打开
        }

        if (!_hooked)
        {
            Camera.onPreCull += BeforeRender;
            Camera.onPostRender += AfterRender;
            RenderPipelineManager.beginCameraRendering += BeforeRender;
            RenderPipelineManager.endCameraRendering += AfterRender;
            _hooked = true;
        }

        if (_texture == null || _texture.width != width || _texture.height != height)
        {
            if (_texture != null)
            {
                _texture.Release();
                UnityEngine.Object.Destroy(_texture);
            }

            _texture = new RenderTexture(width, height, 16, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 4,
                hideFlags = HideFlags.HideAndDontSave,
            };
            _texture.Create();
        }

        _camera!.targetTexture = _texture;
    }

    /// <summary>关掉两颗星球（连同轨迹、光环这些子物体）的渲染器，记下原来开着的，渲染完照原样打开。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void HidePlanets()
    {
        _hidden.Clear();
        var system = scrController.instance != null && scrController.instance.playerOne != null ? scrController.instance.playerOne.planetarySystem : null;
        if (system == null)
        {
            return;
        }

        foreach (var planet in new[] { system.planetRed, system.planetBlue })
        {
            if (planet == null)
            {
                continue;
            }

            planet.GetComponentsInChildren(false, _buffer);
            foreach (var r in _buffer)
            {
                if (r.enabled)
                {
                    r.enabled = false;
                    _hidden.Add(r);
                }
            }
        }
    }

    private void ShowPlanets()
    {
        foreach (var r in _hidden)
        {
            if (r != null)
            {
                r.enabled = true;
            }
        }

        _hidden.Clear();
    }

    /// <summary>拿掉相机和画面（离开编辑页、关上编辑器、换关卡时）。</summary>
    public void Dispose()
    {
        if (_hooked)
        {
            Camera.onPreCull -= BeforeRender;
            Camera.onPostRender -= AfterRender;
            RenderPipelineManager.beginCameraRendering -= BeforeRender;
            RenderPipelineManager.endCameraRendering -= AfterRender;
            _hooked = false;
        }

        ShowPlanets();
        if (_texture != null)
        {
            _texture.Release();
            UnityEngine.Object.Destroy(_texture);
            _texture = null;
        }

        if (_host != null)
        {
            UnityEngine.Object.Destroy(_host);
            _host = null;
            _camera = null;
        }
    }
}
