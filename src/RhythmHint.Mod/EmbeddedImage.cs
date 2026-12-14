using UnityEngine;

namespace RhythmHint;

/// <summary>读编进 DLL 的 PNG（难度徽章、设置窗口的图标）。只能在主线程用。</summary>
internal static class EmbeddedImage
{
    // 用反射取 byte[] 那个重载：Unity 6 的 ImageConversion.LoadImage 还有 ReadOnlySpan 重载，
    // net48 编译环境里没有这个类型，直接调用或转成委托都会编译失败（CS0518）
    private static readonly System.Reflection.MethodInfo? LoadImageMethod =
        typeof(ImageConversion).GetMethod(nameof(ImageConversion.LoadImage), new[] { typeof(Texture2D), typeof(byte[]), typeof(bool) });

    /// <summary>读出一张图；资源不存在或解不开时为 null（调用方记日志并退回别的画法）。</summary>
    /// <param name="name">资源名，如 RhythmHint.SettingsIcons.home.png。</param>
    /// <param name="mipmaps">缩小显示时用 mipmap，边缘不发毛。</param>
    public static Texture2D? Load(string name, bool mipmaps = true)
    {
        using var stream = typeof(EmbeddedImage).Assembly.GetManifestResourceStream(name);
        if (stream == null)
        {
            return null;
        }

        var bytes = new byte[stream.Length];
        var read = 0;
        while (read < bytes.Length)
        {
            var n = stream.Read(bytes, read, bytes.Length - read);
            if (n <= 0)
            {
                break;
            }

            read += n;
        }

        return FromBytes(bytes, mipmaps);
    }

    /// <summary>把一张 PNG / JPG 的内容解成贴图（手序编辑器曲库的关卡试听图）；解不开为 null。只能在主线程用。</summary>
    /// <param name="readable">留着像素数据（之后要读颜色）；默认读完就扔，省内存。</param>
    public static Texture2D? FromBytes(byte[] bytes, bool mipmaps = true, bool readable = false)
    {
        if (LoadImageMethod == null)
        {
            return null;
        }

        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, mipmaps)
        {
            filterMode = mipmaps ? FilterMode.Trilinear : FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };
        if (LoadImageMethod.Invoke(null, new object[] { texture, bytes, !readable }) is true)
        {
            return texture;
        }

        Object.Destroy(texture);
        return null;
    }
}
