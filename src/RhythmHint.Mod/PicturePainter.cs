using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace RhythmHint;

/// <summary>
/// 在摄像机渲染过程中画进这台摄像机自己的画面：Camera.onPostRender 时场景已经画完、画面后处理（OnRenderImage，关卡的滤镜）还没开始，
/// 这时用 GL 立即模式画的东西会和场景一起交给滤镜处理（回放的砖上标记用，见 ReplayHud.Picture.cs）。
/// 坐标和 IMGUI、<see cref="TileProjector"/> 一样：原点左上角、单位像素、y 是 Screen.height 减去摄像机的屏幕坐标，
/// 画到贴图（camRT）、带滤镜时先画到中间贴图，都按这台摄像机的视口对上（见 <see cref="Begin"/>）。
/// 形状（圆角矩形、圆、描边）自己算圆角多边形，边缘 1 像素渐变抗锯齿；字用 TextGenerator（旧版排字，ReplayHud.GlyphSpan 也用它）
/// 排同一套系统字体，按字体贴图画。材质复制 UI 默认材质（Canvas.GetDefaultCanvasMaterial，游戏的 uGUI 一直在用），
/// 画的时候把 unity_GUIZTestMode 临时设成 Always，不和场景的深度比。只在 <see cref="Begin"/> 和 <see cref="End"/> 之间调用。
/// </summary>
internal static class PicturePainter
{
    private static readonly int ZTestMode = Shader.PropertyToID("unity_GUIZTestMode");
    private static readonly List<Vector2> Points = new();
    private static readonly List<Vector2> Normals = new();
    private static readonly List<Vector2> Centers = new();
    private static readonly List<UIVertex> Scratch = new();
    private static readonly Dictionary<GlyphKey, UIVertex[]> Glyphs = new();
    private static readonly Dictionary<GlyphKey, float> Widths = new();
    private static TextGenerator? _generator;
    private static Material? _shape;
    private static Material? _glyph;
    private static Material? _current;
    private static Texture? _currentTexture;
    private static float _zTest;
    private static bool _linear;
    private static bool _active;
    private static bool _watching;
    private static int _depth;

    /// <summary>
    /// 开始在这台摄像机的画面上画：坐标换成 IMGUI 那样的像素坐标。x 从视口左边 pixelRect.xMin 到右边 xMax；
    /// y 是 Screen.height − 摄像机的屏幕 y（和 TileProjector 一样），视口下边对 Screen.height − yMin、上边对 Screen.height − yMax。
    /// 摄像机画到贴图、或者带滤镜先画到和视口一样大的中间贴图时，GL 的像素矩阵都是对着当前视口的，所以同一套坐标都对。
    /// 取不到 UI 默认材质时返回 false（不画）。
    /// </summary>
    public static bool Begin(Camera camera)
    {
        if (_active || !Ready())
        {
            return false;
        }

        var r = camera.pixelRect;
        GL.PushMatrix();
        GL.LoadPixelMatrix(r.xMin, r.xMax, Screen.height - r.yMin, Screen.height - r.yMax);
        _zTest = Shader.GetGlobalFloat(ZTestMode);
        Shader.SetGlobalFloat(ZTestMode, (float)CompareFunction.Always);
        _linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
        _current = null;
        _currentTexture = null;
        _depth = 0;
        _active = true;
        return true;
    }

    /// <summary>画完：还原矩阵和深度测试的全局设置。没有 Begin 过时什么也不做。</summary>
    public static void End()
    {
        if (!_active)
        {
            return;
        }

        for (; _depth > 0; _depth--)
        {
            GL.PopMatrix();
        }

        GL.PopMatrix();
        Shader.SetGlobalFloat(ZTestMode, _zTest);
        _active = false;
    }

    /// <summary>之后画的东西绕 pivot 缩放（同 GUIUtility.ScaleAroundPivot），用 <see cref="PopScale"/> 还原。</summary>
    public static void PushScale(Vector2 pivot, float scale)
    {
        if (!_active)
        {
            return;
        }

        GL.PushMatrix();
        var around = Matrix4x4.Translate(pivot) * Matrix4x4.Scale(new Vector3(scale, scale, 1)) * Matrix4x4.Translate(-pivot);
        GL.modelview *= around;
        _depth++;
    }

    public static void PopScale()
    {
        if (!_active || _depth == 0)
        {
            return;
        }

        GL.PopMatrix();
        _depth--;
    }

    /// <summary>圆角矩形（radius 不小于短边一半时是圆或胶囊），同 WindowSkin.Fill。</summary>
    public static void Fill(Rect r, Color c, float radius)
    {
        if (!_active || c.a <= 0.002f || r.width < 0.5f || r.height < 0.5f)
        {
            return;
        }

        Outline(r, radius);
        var solid = Out(c);
        var clear = solid;
        clear.a = 0;
        Use(_shape!, Texture2D.whiteTexture);
        GL.Begin(GL.TRIANGLES);
        GL.TexCoord2(0.5f, 0.5f);
        var center = r.center;
        var n = Points.Count;
        for (var i = 0; i < n; i++)
        {
            var j = (i + 1) % n;

            // 边往里收半个像素的多边形实心填满，边外再放 1 像素从实到透明的渐变（覆盖的总面积和原来的形状一样）
            var a0 = Points[i] - (Normals[i] * 0.5f);
            var a1 = Points[j] - (Normals[j] * 0.5f);
            Vertex(center, solid);
            Vertex(a0, solid);
            Vertex(a1, solid);
            Band(a0, a1, Points[j] + (Normals[j] * 0.5f), Points[i] + (Normals[i] * 0.5f), solid, clear);
        }

        GL.End();
    }

    /// <summary>描边：外沿是 r，往里 width 像素（同 WindowSkin.Stroke，IMGUI 的边框也画在矩形里面）。</summary>
    public static void Stroke(Rect r, Color c, float width, float radius)
    {
        if (!_active || c.a <= 0.002f || width <= 0 || r.width < 0.5f || r.height < 0.5f)
        {
            return;
        }

        if (width * 2 >= Mathf.Min(r.width, r.height))
        {
            Fill(r, c, radius);
            return;
        }

        if (width < 1)
        {
            c.a *= width; // 不到 1 像素的细线画成 1 像素、按粗细变淡
            width = 1;
        }

        var rad = Outline(r, radius);
        var reach = Mathf.Max(rad, width); // 内沿的圆角圆心离外沿多远：圆角比线细时内沿是直角
        var inner = Mathf.Max(rad - width, 0);
        var solid = Out(c);
        var clear = solid;
        clear.a = 0;
        Use(_shape!, Texture2D.whiteTexture);
        GL.Begin(GL.TRIANGLES);
        GL.TexCoord2(0.5f, 0.5f);
        var n = Points.Count;
        for (var i = 0; i < n; i++)
        {
            var j = (i + 1) % n;
            var qi = InnerPoint(r, i, rad, reach, inner);
            var qj = InnerPoint(r, j, rad, reach, inner);
            var ni = Normals[i] * 0.5f;
            var nj = Normals[j] * 0.5f;

            // 外沿 1 像素渐变、中间实心、内沿 1 像素渐变（1 像素的线中间那条带宽度为 0）
            Band(Points[i] - ni, Points[j] - nj, Points[j] + nj, Points[i] + ni, solid, clear);
            Band(qi + ni, qj + nj, Points[j] - nj, Points[i] - ni, solid, solid);
            Band(qi + ni, qj + nj, qj - nj, qi - ni, solid, clear);
        }

        GL.End();
    }

    /// <summary>
    /// 在 r 里按 anchor 对齐写一段字（同 ReplayHud.Text：不换行、超出不裁）。整体挪到整像素上，字边缘清楚（同 uGUI 的 Text）。
    /// 字体贴图没准备好、排不出字时不画。
    /// </summary>
    public static void Text(Rect r, string text, Font font, int size, FontStyle style, TextAnchor anchor, Color c)
    {
        if (!_active || text.Length == 0 || c.a <= 0.002f)
        {
            return;
        }

        var glyphs = Layout(text, font, size, style, anchor, r.size);
        var texture = font.material != null ? font.material.mainTexture : null;
        if (glyphs.Length < 4 || texture == null)
        {
            return;
        }

        // TextGenerator 的坐标以 r 的中心为原点、向上为正
        var first = glyphs[0].position;
        var origin = r.center;
        origin.x += Mathf.Round(origin.x + first.x) - (origin.x + first.x);
        origin.y += Mathf.Round(origin.y - first.y) - (origin.y - first.y);
        Use(_glyph!, texture);
        GL.Begin(GL.QUADS);
        GL.Color(Out(c));
        foreach (var v in glyphs)
        {
            GL.TexCoord2(v.uv0.x, v.uv0.y);
            GL.Vertex3(origin.x + v.position.x, origin.y - v.position.y, 0);
        }

        GL.End();
    }

    /// <summary>一段字排出来多宽（像素，按 TextGenerator 量，和 <see cref="Text"/> 画出来的一致）。按字、字体、字号、粗细缓存。</summary>
    public static float Width(string text, Font font, int size, FontStyle style)
    {
        var key = new GlyphKey(text, font, size, style, TextAnchor.MiddleLeft, 0, 0);
        if (Widths.TryGetValue(key, out var width))
        {
            return width;
        }

        if (Widths.Count > 1024)
        {
            Widths.Clear();
        }

        _generator ??= new TextGenerator();
        return Widths[key] = _generator.GetPreferredWidth(text, Settings(font, size, style, TextAnchor.MiddleLeft, Vector2.zero));
    }

    /// <summary>
    /// 复制 UI 默认材质两份：形状用白贴图；字用字体贴图，字体贴图只有透明通道，加 (1,1,1,0) 当白色字（同 uGUI 画 Text 的做法）。
    /// 字体贴图重建时（Font.textureRebuilt）字形在贴图上的位置会变，缓存的排字结果全部作废。
    /// </summary>
    private static bool Ready()
    {
        if (_shape != null && _glyph != null)
        {
            return true;
        }

        var ui = Canvas.GetDefaultCanvasMaterial();
        if (ui == null)
        {
            return false;
        }

        _shape = new Material(ui) { name = "RhythmHint Picture Shape", hideFlags = HideFlags.HideAndDontSave, mainTexture = Texture2D.whiteTexture };
        _glyph = new Material(ui) { name = "RhythmHint Picture Glyph", hideFlags = HideFlags.HideAndDontSave };
        _glyph.SetVector("_TextureSampleAdd", new Vector4(1, 1, 1, 0));
        if (!_watching)
        {
            Font.textureRebuilt += _ => Glyphs.Clear();
            _watching = true;
        }

        return true;
    }

    private static void Use(Material material, Texture texture)
    {
        if (_current == material && _currentTexture == texture)
        {
            return;
        }

        material.mainTexture = texture;
        material.SetPass(0);
        _current = material;
        _currentTexture = texture;
    }

    /// <summary>线性色彩空间时顶点色要先换成线性值（IMGUI、uGUI 自己会换，GL 不会）。</summary>
    private static Color Out(Color c) => _linear ? new Color(Mathf.GammaToLinearSpace(c.r), Mathf.GammaToLinearSpace(c.g), Mathf.GammaToLinearSpace(c.b), c.a) : c;

    private static void Vertex(Vector2 p, Color c)
    {
        GL.Color(c);
        GL.Vertex3(p.x, p.y, 0);
    }

    /// <summary>一条四边形带：a0、a1 一边用颜色 near，b1、b0 一边用颜色 far（两个三角形）。</summary>
    private static void Band(Vector2 a0, Vector2 a1, Vector2 b1, Vector2 b0, Color near, Color far)
    {
        Vertex(a0, near);
        Vertex(a1, near);
        Vertex(b1, far);
        Vertex(a0, near);
        Vertex(b1, far);
        Vertex(b0, far);
    }

    /// <summary>
    /// 圆角矩形的外沿：四个角各一段圆弧（左上、右上、右下、左下，y 向下），每个点记下位置、朝外的法线和所在角的圆心。
    /// 圆角夹在 [1 像素, 短边一半] 之间（不到 1 像素的直角也当 1 像素的圆角，抗锯齿的法线才有方向）；每个角的段数按半径取，误差不到 0.15 像素。
    /// 返回实际用的圆角半径。
    /// </summary>
    private static float Outline(Rect r, float radius)
    {
        Points.Clear();
        Normals.Clear();
        Centers.Clear();
        var most = Mathf.Min(r.width, r.height) / 2;
        var rad = Mathf.Clamp(radius, Mathf.Min(1f, most), most);
        var segments = Mathf.Clamp(Mathf.CeilToInt(rad / 3) + 1, 2, 24);
        Corner(new Vector2(r.xMin + rad, r.yMin + rad), rad, 180, segments);
        Corner(new Vector2(r.xMax - rad, r.yMin + rad), rad, 270, segments);
        Corner(new Vector2(r.xMax - rad, r.yMax - rad), rad, 0, segments);
        Corner(new Vector2(r.xMin + rad, r.yMax - rad), rad, 90, segments);
        return rad;
    }

    private static void Corner(Vector2 center, float rad, float from, int segments)
    {
        for (var k = 0; k <= segments; k++)
        {
            var angle = (from + (90f * k / segments)) * Mathf.Deg2Rad;
            var normal = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            Points.Add(center + (normal * rad));
            Normals.Add(normal);
            Centers.Add(center);
        }
    }

    /// <summary>描边内沿上和第 i 个外沿点对应的点：内沿圆角的圆心比外沿的往矩形里挪 reach − rad，半径 inner。</summary>
    private static Vector2 InnerPoint(Rect r, int i, float rad, float reach, float inner)
    {
        var c = Centers[i];
        var toward = new Vector2(c.x < r.center.x ? 1 : -1, c.y < r.center.y ? 1 : -1);
        return c + (toward * (reach - rad)) + (Normals[i] * inner);
    }

    /// <summary>排字结果（位置以 extents 的中心为原点、向上为正），按字、字体、字号、粗细、对齐、框的大小缓存。</summary>
    private static UIVertex[] Layout(string text, Font font, int size, FontStyle style, TextAnchor anchor, Vector2 extents)
    {
        var key = new GlyphKey(text, font, size, style, anchor, Mathf.RoundToInt(extents.x), Mathf.RoundToInt(extents.y));
        if (Glyphs.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (Glyphs.Count > 512)
        {
            Glyphs.Clear();
        }

        _generator ??= new TextGenerator();
        if (!_generator.PopulateWithErrors(text, Settings(font, size, style, anchor, new Vector2(key.Width, key.Height)), null))
        {
            return Array.Empty<UIVertex>(); // 排不出来时不缓存，下次再试
        }

        _generator.GetVertices(Scratch);
        return Glyphs[key] = Scratch.ToArray();
    }

    private static TextGenerationSettings Settings(Font font, int size, FontStyle style, TextAnchor anchor, Vector2 extents) => new()
    {
        font = font,
        fontSize = size,
        fontStyle = style,
        textAnchor = anchor,
        generationExtents = extents,
        pivot = new Vector2(0.5f, 0.5f),
        richText = false,
        scaleFactor = 1,
        color = Color.white,
        lineSpacing = 1,
        horizontalOverflow = HorizontalWrapMode.Overflow,
        verticalOverflow = VerticalWrapMode.Overflow,
        generateOutOfBounds = true,
    };

    private readonly record struct GlyphKey(string Text, Font Font, int Size, FontStyle Style, TextAnchor Anchor, int Width, int Height);
}
