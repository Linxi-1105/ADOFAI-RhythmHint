using System;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace RhythmHint;

/// <summary>
/// 曲库的试听（2026-12-14 用户：怎么没有做网页上的试听）：选中一关停 0.35 秒后读它的歌，从关卡设置的试听起点放试听长度
/// （previewSongStart、previewSongDuration；没写时从全曲三分之一处放 15 秒），开头结尾各淡 0.4 秒、循环；换关卡时旧的淡出、新的淡入；
/// 音量跟游戏的音乐音量（<see cref="ReplayApi.LevelVolume"/>）。没有目标（进编辑页、关编辑器、回游戏、加载界面盖着）时淡出停下。
/// 歌用 UnityWebRequest 在后台解码（保持压缩，能跳到任意位置），主线程只轮询结果，不卡界面。读不了的歌（格式不支持、文件不在）不放，不报错。
/// </summary>
internal sealed class LibraryPreview : IDisposable
{
    private const float Fade = 0.4f;
    private const float Settle = 0.35f;
    private const float DefaultLength = 15;

    private GameObject? _host;
    private Voice? _now;
    private Voice? _old;
    private string _want = string.Empty;
    private float _wantSince;
    private UnityWebRequest? _loading;
    private string _loadingPath = string.Empty;
    private (double Start, double Length) _loadingSpan;

    /// <summary>正在放（或正在淡入）的是哪一首歌（文件路径）；没有为空。</summary>
    public string Playing => _now?.Path ?? string.Empty;

    /// <summary>
    /// 每帧调用：<paramref name="song"/> 是现在该放的歌（完整路径，空串表示不放），<paramref name="start"/>、<paramref name="length"/> 是试听片段（秒，不大于 0 表示没写）。
    /// </summary>
    public void Tick(string song, double start, double length)
    {
        var now = Time.unscaledTime;
        if (song != _want)
        {
            _want = song;
            _wantSince = now;
        }

        // 换了歌：现在放的淡出
        if (_now != null && _now.Path != _want)
        {
            _old?.Stop();
            _old = _now;
            _old.FadeOutFrom = now;
            _now = null;
        }

        if (_want.Length > 0 && _now == null && _loading == null && now - _wantSince >= Settle && File.Exists(_want))
        {
            Load(_want, start, length);
        }

        Poll();
        var volume = ReplayApi.LevelVolume();
        _now?.Tick(now, volume);
        if (_old != null && !_old.Tick(now, volume))
        {
            _old.Stop();
            _old = null;
        }
    }

    private void Load(string path, double start, double length)
    {
        var type = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".ogg" => AudioType.OGGVORBIS,
            ".mp3" => AudioType.MPEG,
            ".wav" => AudioType.WAV,
            ".aif" or ".aiff" => AudioType.AIFF,
            _ => AudioType.UNKNOWN,
        };
        if (type == AudioType.UNKNOWN)
        {
            _want = string.Empty; // 认不出的格式：这首不放
            return;
        }

        var request = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, type);
        if (request.downloadHandler is DownloadHandlerAudioClip handler)
        {
            handler.streamAudio = false;
            handler.compressed = true;  // 保持压缩：长歌也不占大内存，还能跳到试听起点
        }

        request.SendWebRequest();
        _loading = request;
        _loadingPath = path;
        _loadingSpan = (start, length);
    }

    private void Poll()
    {
        if (_loading == null || !_loading.isDone)
        {
            return;
        }

        var request = _loading;
        _loading = null;
        try
        {
            if (request.result != UnityWebRequest.Result.Success || _loadingPath != _want)
            {
                if (request.result != UnityWebRequest.Result.Success)
                {
                    Main.Mod.Logger.Log($"曲库试听：读不了 {Path.GetFileName(_loadingPath)}（{request.error}）");
                    _want = string.Empty;
                }

                return;
            }

            var clip = DownloadHandlerAudioClip.GetContent(request);
            if (clip == null || clip.length < 1)
            {
                return;
            }

            var (start, length) = _loadingSpan;
            if (length <= 0)
            {
                length = DefaultLength;
            }

            if (start <= 0 || start >= clip.length - 1)
            {
                start = clip.length / 3.0;
            }

            length = Math.Max(2, Math.Min(length, clip.length - start));
            _host ??= new GameObject("RhythmHint library preview") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(_host);
            var source = _host.AddComponent<AudioSource>();
            source.clip = clip;
            source.playOnAwake = false;
            source.loop = false;
            source.volume = 0;
            source.time = (float)start;
            source.Play();
            _now = new Voice(_loadingPath, source, (float)start, (float)length, Time.unscaledTime);
        }
        finally
        {
            request.Dispose();
        }
    }

    public void Dispose()
    {
        _now?.Stop();
        _old?.Stop();
        _now = null;
        _old = null;
        _loading?.Abort();
        _loading?.Dispose();
        _loading = null;
        if (_host != null)
        {
            UnityEngine.Object.Destroy(_host);
            _host = null;
        }
    }

    /// <summary>正在放的一首：片段循环，每圈开头结尾各淡 <see cref="Fade"/> 秒；FadeOutFrom 之后整体淡出。</summary>
    private sealed class Voice
    {
        private readonly AudioSource _source;
        private readonly float _start;
        private readonly float _length;
        private float _loopAt;

        public Voice(string path, AudioSource source, float start, float length, float now)
        {
            Path = path;
            _source = source;
            _start = start;
            _length = length;
            _loopAt = now;
        }

        public string Path { get; }

        public float FadeOutFrom { get; set; } = float.MaxValue;

        /// <summary>更新音量、到片段末尾时回到起点；完全淡出后返回 false。</summary>
        public bool Tick(float now, float volume)
        {
            if (_source == null)
            {
                return false;
            }

            var inLoop = now - _loopAt;
            if (inLoop >= _length)
            {
                _loopAt = now;
                inLoop = 0;
                _source.time = _start;
                if (!_source.isPlaying)
                {
                    _source.Play();
                }
            }

            var edge = Mathf.Min(Mathf.Clamp01(inLoop / Fade), Mathf.Clamp01((_length - inLoop) / Fade));
            var outK = 1 - Mathf.Clamp01((now - FadeOutFrom) / Fade);
            _source.volume = volume * edge * outK;
            return outK > 0;
        }

        public void Stop()
        {
            if (_source == null)
            {
                return;
            }

            var clip = _source.clip;
            _source.Stop();
            UnityEngine.Object.Destroy(_source);
            if (clip != null)
            {
                UnityEngine.Object.Destroy(clip);
            }
        }
    }
}
