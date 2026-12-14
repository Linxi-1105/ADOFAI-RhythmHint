using System;
using System.IO;
using RhythmHint.Core;
using Xunit;

namespace RhythmHint.Core.Tests;

public class AtomicFileTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "rhythmhint-atomic-" + Guid.NewGuid().ToString("N"));

    public AtomicFileTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void WritesANewFileAndReplacesAnOldOneWithoutLeavingTheTemp()
    {
        var path = Path.Combine(_folder, "a.json");
        AtomicFile.WriteAllText(path, "one");
        Assert.Equal("one", File.ReadAllText(path));
        AtomicFile.WriteAllText(path, "two");
        Assert.Equal("two", File.ReadAllText(path));
        Assert.False(File.Exists(path + ".tmp"));
    }
}
