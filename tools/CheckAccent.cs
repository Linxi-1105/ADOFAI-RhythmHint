#:project ../src/RhythmHint.Core/RhythmHint.Core.csproj
#:property TargetFramework=net10.0
#:property PublishAot=false

// dotnet run tools/CheckAccent.cs -- <训练稿目录> [更正稿.rht.json ...]
// 本地只读对照。按编辑器的稿件优先级选取同一关、同一档、同一惯用手的一个版本。
// 手改结果仅用于比对，不参与排键。游戏内的原始速度信息比导出的 tempo 更完整。
using System.Text.Json;
using RhythmHint.Core;

if (args.Length == 0)
{
    Console.Error.WriteLine("dotnet run tools/CheckAccent.cs -- <训练稿目录> [更正稿.rht.json ...]");
    return 2;
}

var samples = new Dictionary<(string Chart, AccentStrength Mode, bool Left), Sample>();
var errors = 0;
foreach (var path in args.SelectMany(a => Directory.Exists(a)
    ? Directory.EnumerateFiles(a, "*.rht.json", SearchOption.AllDirectories) : new[] { a }))
{
    try
    {
        using var file = JsonDocument.Parse(File.ReadAllText(path));
        var x = file.RootElement;
        if (x.GetProperty("format").GetString() != "rhythmhint-training-sample" || x.GetProperty("schemaVersion").GetInt32() != 1)
            throw new FormatException("无法识别训练稿版本");
        if (x.GetProperty("keys").GetInt32() != 4 || x.GetProperty("excluded").GetBoolean()
            || x.GetProperty("status").GetString() is not ("complete" or "partial")
            || x.GetProperty("reviewedTiles").GetArrayLength() == 0) continue;
        var mode = x.GetProperty("strength").GetString() switch
        {
            "regular" => AccentStrength.Regular, "high" => AccentStrength.High, _ => AccentStrength.Off
        };
        if (mode == AccentStrength.Off) continue;
        var key = (x.GetProperty("chartId").GetString()!, mode, x.GetProperty("fingering").GetProperty("leftHanded").GetBoolean());
        var item = new Sample(path, x.GetProperty("fullReview").GetBoolean(), x.GetProperty("createdAt").GetDateTimeOffset());
        if (!samples.TryGetValue(key, out var prior) || (item.Full != prior.Full ? item.Full : item.At > prior.At))
            samples[key] = item;
    }
    catch (Exception e) { Reject(path, e.Message); }
}

var total = 0;
var fixedCount = 0;
var changed = 0;
var lost = 0;
Console.WriteLine("档位\t已审\t手改\t还原手改\t未改处差异\t稿件\t前 12 个差异砖号");
foreach (var (key, sample) in samples.OrderBy(p => p.Key.Chart).ThenBy(p => p.Key.Mode))
{
    try
    {
        using var file = JsonDocument.Parse(File.ReadAllText(sample.Path));
        var x = file.RootElement;
        var goal = CustomFingering.Parse(x.GetProperty("fingering").GetRawText());
        var reviewed = x.GetProperty("reviewedTiles").EnumerateArray().Select(v => v.GetInt32()).ToHashSet();
        var edits = x.GetProperty("editedTiles").EnumerateArray().Select(v => v.GetInt32()).ToHashSet();
        if (goal.Keys != 4 || !edits.IsSubsetOf(reviewed) || !reviewed.IsSubsetOf(goal.Notes.Select(n => n.TileIndex))
            || sample.Full && reviewed.Count != goal.Notes.Count) throw new FormatException("审核范围与手序不一致");

        var options = new FingeringOptions { LeftHanded = key.Left, Accent = key.Mode };
        var plan = new LevelPlans(goal.Hits, options, ReadPath(x)).Automatic(4);
        var diff = new List<int>();
        var ok = 0;
        if (plan.Count != goal.Notes.Count) throw new FormatException("分组数有变化，需重新对齐");
        for (var i = 0; i < plan.Count; i++)
        {
            var a = plan[i];
            var b = goal.Notes[i];
            if (a.TileIndex != b.TileIndex || a.LastTileIndex != b.LastTileIndex || a.Lanes.Count != b.Lanes.Count)
                throw new FormatException($"第 {b.TileIndex} 砖分组有变化，需重新对齐");
            if (!reviewed.Contains(b.TileIndex)) continue;
            if (!a.Lanes.Keys.SequenceEqual(b.Lanes.Keys)) diff.Add(b.TileIndex);
            else if (edits.Contains(b.TileIndex)) ok++;
        }
        var regressions = diff.Count(t => !edits.Contains(t));
        var title = CustomFingering.PlainText($"{goal.Artist} {goal.Song}").ReplaceLineEndings(" ").Replace('\t', ' ');
        Console.WriteLine($"{key.Mode}\t{reviewed.Count}\t{edits.Count}\t{ok}\t{regressions}\t{title}\t{string.Join(',', diff.Take(12))}");
        total += reviewed.Count;
        fixedCount += ok;
        changed += edits.Count;
        lost += regressions;
    }
    catch (Exception e) { Reject(sample.Path, e.Message); }
}
var summary = total == 0 ? "没有可用的已审落点" : $"已审落点吻合 {total - (changed - fixedCount) - lost}/{total}";
var editsSummary = changed == 0 ? "没有手改落点" : $"手改吻合 {fixedCount}/{changed}";
Console.WriteLine($"{summary}，{editsSummary}，其它已审位置不一致 {lost}，读取错误 {errors}。");
return total == 0 || errors != 0 ? 2 : fixedCount == changed && lost == 0 ? 0 : 1;

void Reject(string path, string message)
{
    Console.Error.WriteLine($"{path}　{message}");
    errors++;
}

static List<PathPoint> ReadPath(JsonElement root)
{
    var tempo = root.GetProperty("tempo");
    var count = tempo.GetArrayLength();
    var j = 0;
    var path = new List<PathPoint>();
    foreach (var p in root.GetProperty("path").EnumerateArray())
    {
        var time = p[2].GetDouble();
        // 这块砖上的变速作用于出砖，进砖仍用前一段速度。
        while (j + 1 < count && tempo[j + 1][0].GetDouble() < time - .000005) j++;
        var entry = p[5].ValueKind == JsonValueKind.Number ? p[5].GetDouble() : double.NaN;
        path.Add(new PathPoint(p[4].GetInt32(), p[0].GetDouble(), p[1].GetDouble(), time, p[3].GetInt32() != 0, entry)
            { IncomingSpeed = count > 0 ? tempo[j][1].GetDouble() : 0 });
    }
    return path;
}

record Sample(string Path, bool Full, DateTimeOffset At);
