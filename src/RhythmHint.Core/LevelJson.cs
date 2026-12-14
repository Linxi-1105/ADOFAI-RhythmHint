using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RhythmHint.Core;

/// <summary>
/// 宽松地解析关卡文件里的一段 JSON。Newtonsoft 本来就接受注释、尾随逗号；有些老谱还有三种游戏能读、标准 JSON 不认的写法：
/// 数组属性后面漏写逗号、对象属性之间写两个逗号、数组里两个对象之间漏写逗号。先按标准解析，失败了再在字符串外面补上这几处边界。
/// 不引用 Unity，可在任意线程调用。
/// </summary>
public static class LevelJson
{
    /// <summary>解析失败（修补后仍然不是合法 JSON）时为 null。</summary>
    public static JToken? TryParse(string text)
    {
        text = text.TrimStart('﻿');
        try
        {
            return JToken.Parse(text);
        }
        catch (JsonReaderException)
        {
            // 预料之中的老谱格式问题：下面修补后再解析一次
        }

        try
        {
            return JToken.Parse(Repair(text));
        }
        catch (JsonReaderException)
        {
            return null; // 修补后仍然读不出来：交给调用方当作坏文件
        }
    }

    /// <summary>在字符串和注释外面补上漏写的逗号、去掉多写的逗号；其余字符原样保留。</summary>
    internal static string Repair(string text)
    {
        var output = new StringBuilder(text.Length + 64);
        var containers = new Stack<char>();
        bool quoted = false, escaped = false, lineComment = false, blockComment = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            output.Append(c);
            if (lineComment)
            {
                lineComment = c is not ('\r' or '\n');
                continue;
            }

            if (blockComment)
            {
                if (c == '*' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    output.Append(text[++i]);
                    blockComment = false;
                }

                continue;
            }

            if (quoted)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (c == '\\')
                {
                    escaped = true;
                }
                else if (c == '"')
                {
                    quoted = false;
                }

                continue;
            }

            if (c == '/' && i + 1 < text.Length && text[i + 1] is '/' or '*')
            {
                lineComment = text[i + 1] == '/';
                blockComment = !lineComment;
                output.Append(text[++i]);
                continue;
            }

            if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',' && containers.Count > 0 && containers.Peek() == '{')
            {
                // 对象属性之间写了两个逗号（如 "requiredMods": [],,）
                var next = SkipSpace(text, i + 1);
                if (next < text.Length && text[next] == ',')
                {
                    i = next;
                }
            }
            else if (c is '[' or '{')
            {
                containers.Push(c);
            }
            else if (c is ']' or '}')
            {
                var opened = containers.Count > 0 ? containers.Pop() : '\0';
                if (c == ']' && opened == '[' && containers.Count > 0 && containers.Peek() == '{' && NextIsKey(text, i + 1))
                {
                    // 数组属性后面漏了逗号，下一个属性直接开始
                    output.Append(',');
                }
                else if (c == '}' && opened == '{' && containers.Count > 0 && containers.Peek() == '['
                    && SkipSpace(text, i + 1) < text.Length && text[SkipSpace(text, i + 1)] == '{')
                {
                    // 数组里两个对象之间漏了逗号（如 actions 里的 "} {"）
                    output.Append(',');
                }
            }
        }

        return output.ToString();
    }

    private static int SkipSpace(string text, int i)
    {
        while (i < text.Length && char.IsWhiteSpace(text[i]))
        {
            i++;
        }

        return i;
    }

    /// <summary>从 i 开始（跳过空白）是不是「"键":」。</summary>
    private static bool NextIsKey(string text, int i)
    {
        i = SkipSpace(text, i);
        if (i >= text.Length || text[i++] != '"')
        {
            return false;
        }

        var escaped = false;
        while (i < text.Length)
        {
            var c = text[i++];
            if (escaped)
            {
                escaped = false;
            }
            else if (c == '\\')
            {
                escaped = true;
            }
            else if (c == '"')
            {
                break;
            }
        }

        i = SkipSpace(text, i);
        return i < text.Length && text[i] == ':';
    }
}
