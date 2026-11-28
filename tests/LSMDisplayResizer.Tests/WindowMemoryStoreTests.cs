using LSMDisplayResizer.Logging;
using LSMDisplayResizer.Tracking;

namespace LSMDisplayResizer.Tests;

public class WindowMemoryStoreTests
{
    private static readonly DateTime Now = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);

    private static StoredWindow Entry(string identity, DateTime lastUsed, int width = 1200) =>
        new(identity, "S:DEL:BLS34Z3#1", "DELL U3425WE", new StoredRect(10, 20, width, 800), new StoredRect(0, 0, 1720, 1392),
            1.0, null, new Dictionary<string, StoredLayout> { ["S:DEL:BLS34Z3#1|S:DEL:BLS34Z3#2"] = new("S:DEL:BLS34Z3#2", true) },
            lastUsed);

    [Fact]
    public void Prune_RemovesEntriesUnusedFor90Days()
    {
        var result = WindowMemoryStore.Prune([Entry("alt.exe|x", Now.AddDays(-91)), Entry("neu.exe|x", Now.AddDays(-89))], Now);
        Assert.Equal(["neu.exe|x"], result.Select(e => e.Identity));
    }

    [Fact]
    public void Prune_KeepsAtMost200MostRecent()
    {
        var entries = Enumerable.Range(0, 250).Select(i => Entry($"p{i}.exe|x", Now.AddMinutes(-i)));
        var result = WindowMemoryStore.Prune(entries, Now);

        Assert.Equal(WindowMemoryStore.MaxEntries, result.Count);
        Assert.DoesNotContain(result, e => e.Identity == "p249.exe|x");   // ältester fällt heraus
        Assert.Equal("p0.exe|x", result[^1].Identity);                    // jüngster zuletzt
    }

    [Fact]
    public void Prune_KeepsNewestEntryPerProgram()
    {
        var result = WindowMemoryStore.Prune([Entry("claude.exe|w", Now.AddHours(-2), 1000), Entry("CLAUDE.EXE|w", Now, 1500)], Now);
        Assert.Equal(1500, Assert.Single(result).Frame.Width);
    }

    [Fact]
    public void SaveAndLoad_RoundTrip()
    {
        string dir = Path.Combine(Path.GetTempPath(), "LSMDisplayResizer.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new WindowMemoryStore(Path.Combine(dir, "windows.json"));
            var entry = Entry("claude.exe|chrome_widgetwin_1", Now) with { Aspect = 1200.0 / 1300 };
            Assert.True(store.Save([entry], Now));

            var loaded = Assert.Single(store.Load(Now));
            Assert.Equal(entry.Identity, loaded.Identity);
            Assert.Equal(entry.Frame, loaded.Frame);
            Assert.Equal(entry.Aspect, loaded.Aspect);
            Assert.Equal("S:DEL:BLS34Z3#2", loaded.Layouts!["S:DEL:BLS34Z3#1|S:DEL:BLS34Z3#2"].MonitorId);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Load_BrokenFile_StartsEmpty()
    {
        string dir = Path.Combine(Path.GetTempPath(), "LSMDisplayResizer.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "windows.json");
            File.WriteAllText(file, "{ kaputt");
            Assert.Empty(new WindowMemoryStore(file).Load(Now));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}

public class LogCleanupTests
{
    [Fact]
    public void KeepFrom_DropsLinesOlderThanCutoff()
    {
        string[] lines =
        [
            "2026-10-01 08:00:00 INFO  alt",
            "2026-10-20 08:00:00 INFO  auch alt",
            "2026-11-05 08:00:00 INFO  neu",
            "Fortsetzung ohne Zeitstempel",
            "2026-11-28 08:00:00 INFO  ganz neu",
        ];
        var kept = Log.KeepFrom(lines, new DateTime(2026, 10, 29));
        Assert.Equal(lines[2..], kept);
    }

    [Fact]
    public void KeepFrom_AllOld_KeepsNothing()
    {
        Assert.Empty(Log.KeepFrom(["2026-01-01 00:00:00 INFO  alt"], new DateTime(2026, 10, 29)));
    }
}
