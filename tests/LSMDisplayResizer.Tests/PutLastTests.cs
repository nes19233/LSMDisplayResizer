using LSMDisplayResizer.Tracking;

namespace LSMDisplayResizer.Tests;

/// <summary>
/// „Zuletzt benutzt“ steht am Ende: Bei Dictionary genügt Entfernen und neu Einfügen nicht – der frei gewordene Platz wird
/// wiederverwendet. Davon hängen ab, welche Konstellation als jüngste gilt und welche gemerkten Einträge herausfallen.
/// </summary>
public class PutLastTests
{
    [Fact]
    public void EntfernenUndEinfuegen_BleibtAnAlterStelle()
    {
        // Das Verhalten, das PutLast nötig macht.
        var dict = new Dictionary<string, int> { ["a"] = 1, ["b"] = 2, ["c"] = 3 };
        dict.Remove("a");
        dict["a"] = 4;
        Assert.Equal(["a", "b", "c"], dict.Keys);
    }

    [Fact]
    public void PutLast_SetztAnsEnde()
    {
        var dict = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["a"] = 1, ["b"] = 2, ["c"] = 3 };
        WindowTracker.PutLast(dict, "A", 4);
        Assert.Equal(["b", "c", "A"], dict.Keys);
        Assert.Equal(4, dict["a"]);
        Assert.Equal(StringComparer.OrdinalIgnoreCase, dict.Comparer);

        WindowTracker.PutLast(dict, "d", 5);
        Assert.Equal(["b", "c", "A", "d"], dict.Keys);

        WindowTracker.PutLast(dict, "d", 6); // schon am Ende
        Assert.Equal(["b", "c", "A", "d"], dict.Keys);
        Assert.Equal(6, dict["d"]);
    }
}
