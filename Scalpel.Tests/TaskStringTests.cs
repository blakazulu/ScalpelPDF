using System.IO;
using System.Xml.Linq;
using Scalpel.Services.Wizards;
using Xunit;

namespace Scalpel.Tests;

public class TaskStringTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void EveryCatalogStringKeyExistsInEnglish()
    {
        var english = ReadEnglishKeys();

        var needed = new List<string>();
        foreach (var task in TaskCatalog.All)
        {
            needed.Add(task.TitleKey);
            needed.Add(task.ExplainerKey);
            foreach (var cmd in TaskCatalog.Commands(task.Id))
            {
                needed.Add(cmd.TitleKey);
                needed.Add(cmd.HintKey);
            }
        }

        Assert.NotEmpty(needed);
        var missing = needed.Distinct().Where(k => !english.Contains(k)).OrderBy(k => k).ToArray();
        Assert.True(missing.Length == 0, "en-US.xaml is missing: " + string.Join(", ", missing));
    }

    internal static HashSet<string> ReadEnglishKeys()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Strings")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var path = Path.Combine(dir!.FullName, "Strings", "en-US.xaml");
        return XDocument.Load(path).Root!.Elements()
            .Select(e => e.Attribute(Xaml + "Key")?.Value)
            .Where(k => k is not null)
            .Select(k => k!)
            .ToHashSet();
    }
}
