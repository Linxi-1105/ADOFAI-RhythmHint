using System.Collections.Generic;
using RhythmHint.Core;
using UnityEngine;

namespace RhythmHint;

/// <summary>仍在原来的 IMGUI 组内绘制。把填充、描边和阴影缓存成一张纹理，
/// 每帧只改采样位置。横条和圆球从出现到消失始终使用同一套坐标。</summary>
internal static class NoteSprites
{
    private readonly record struct Shape(int Width, int Height, float Radius, float Rim, Color32 Color, bool Ball);
    private static readonly Dictionary<Shape, Texture2D> Cache = new();

    private const int Pad = 2;

    public static void Clear()
    {
        foreach (var texture in Cache.Values) { Object.Destroy(texture); }
        Cache.Clear();
    }

    public static void Bar(Rect rect, Color color, float scale) =>
        Draw(rect.center, new Shape(Pixels(rect.width), Pixels(rect.height), 4 * scale, 2 * scale, color, false));

    public static void Ball(Vector2 center, float radius, Color color, float rim)
    {
        var size = Pixels(2 * radius + rim);
        Draw(center, new Shape(size, size, size * .5f, rim, color, true));
    }

    public static void Beat(Rect rect, Color color) =>
        Draw(rect.center, new Shape(Pixels(rect.width), Pixels(rect.height), 0, 0, color, false));

    private static int Pixels(float value) => Mathf.Max(1, Mathf.RoundToInt(value));

    private static Texture2D Texture(Shape shape)
    {
        if (!Cache.TryGetValue(shape, out var texture) || texture == null)
        {
            // 缩放或反复换布局不无限积累纹理。
            if (Cache.Count >= 96) { Clear(); }
            Cache[shape] = texture = Bake(shape);
        }

        return texture;
    }

    private static void Draw(Vector2 center, Shape shape)
    {
        var texture = Texture(shape);
        var w = texture.width;
        var h = texture.height;
        var x = SpriteAxis.Place(center.x, w);
        var y = SpriteAxis.Place(center.y, h);
        // GUI 坐标向下，纹理坐标向上。两像素透明边防止双线性采样截掉轮廓。
        var uv = new Rect((float)-x.Shift / w, (float)y.Shift / h, 1, 1);
        var saved = GUI.color;
        GUI.color = new Color(saved.r, saved.g, saved.b, saved.a * Painter.Alpha);
        try
        {
            GUI.DrawTextureWithTexCoords(new Rect(x.Start, y.Start, w, h), texture, uv, true);
        }
        finally { GUI.color = saved; }
    }

    private static Texture2D Bake(Shape shape)
    {
        int w = shape.Width + 2 * Pad, h = shape.Height + 2 * Pad;
        var pixels = BakeBox(shape, w, h);
        var result = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            name = "RhythmHint note",
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };
        result.SetPixels32(pixels);
        result.Apply(false, true);
        return result;
    }

    private static Color32[] BakeBox(Shape shape, int w, int h)
    {
        var pixels = new Color32[w * h];
        var radius = Mathf.Min(shape.Radius, Mathf.Min(shape.Width, shape.Height) * .5f);
        Color fill = shape.Color;
        for (int y = 0; y < h; ++y)
        {
            for (int x = 0; x < w; ++x)
            {
                var dx = Mathf.Abs(x + .5f - w * .5f) - shape.Width * .5f + radius;
                var dy = Mathf.Abs(y + .5f - h * .5f) - shape.Height * .5f + radius;
                var distance = radius - Mathf.Min(Mathf.Max(dx, dy), 0)
                    - Mathf.Sqrt(Mathf.Max(dx, 0) * Mathf.Max(dx, 0) + Mathf.Max(dy, 0) * Mathf.Max(dy, 0));
                var inside = distance - (shape.Ball ? shape.Rim * .5f : 0);
                var white = shape.Rim > 0 ? Mathf.Clamp01(shape.Rim - inside + .5f) : 0;
                var color = Color.Lerp(fill, Color.white, white * (shape.Ball ? 1 : .85f));
                var body = shape.Ball ? Mathf.Clamp01(inside + .5f) : 1;
                color = Color.Lerp(Color.black, color, body);
                color.a = fill.a * Mathf.Clamp01(distance + .5f) * (.75f + .25f * body);
                pixels[y * w + x] = color;
            }
        }

        return pixels;
    }
}
