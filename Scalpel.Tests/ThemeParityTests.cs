using System.IO;
using System.Windows.Media;
using System.Xml.Linq;
using Scalpel.Services.Wizards;
using Xunit;

namespace Scalpel.Tests;

/// <summary>
/// ThemeManager copies a theme's keys into the live dictionary one by one, so a key missing from one
/// file silently keeps the previous theme's value. These tests hold the per-layer key-set contract:
/// all base themes share one key set, all accent overlays share one key set, and every icon key the
/// task catalog names exists in _Shared.xaml with a glyph in the bundled icon font.
/// </summary>
public sealed class ThemeParityTests
{
    private static readonly string RepoRoot = FindRepoRoot();
    private static readonly string ThemesDirectory = Path.Combine(RepoRoot, "Themes");
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static readonly string[] BaseThemes = ["Light.xaml", "Dark.xaml", "HighContrast.xaml"];

    private static readonly string[] TaskHomeTokens =
    [
        "RailBg", "RailItemHover", "RailItemActiveBg", "CardBg", "CanvasBg", "LineSoft", "WizardBg",
        "StepBg", "StepActiveBg", "StepActiveBorder", "StepNumberBg", "DocBarBg",
        "TextInk", "TextInk2", "TextInk3",
        // Added with the Task Home styles: text on an accent fill, strong line, rail icon tile, shadow colour.
        "TextOnAccent", "LineStrong", "RailIconTileBg", "ShadowColor",
    ];

    [Fact]
    public void AllBaseThemesShareKeySet()
    {
        var reference = Keys(Path.Combine(ThemesDirectory, BaseThemes[0]));
        Assert.NotEmpty(reference);
        foreach (var file in BaseThemes.Skip(1))
            AssertSameKeys(reference, Keys(Path.Combine(ThemesDirectory, file)), BaseThemes[0], file);
    }

    [Fact]
    public void AllAccentOverlaysShareKeySet()
    {
        var files = Directory.GetFiles(Path.Combine(ThemesDirectory, "Accents"), "*.xaml").OrderBy(f => f).ToArray();
        Assert.Equal(6, files.Length);
        var reference = Keys(files[0]);
        Assert.Equal(11, reference.Count);
        foreach (var file in files.Skip(1))
            AssertSameKeys(reference, Keys(file), Path.GetFileName(files[0]), Path.GetFileName(file));
    }

    [Fact]
    public void BaseThemesDefineTaskHomeTokens()
    {
        foreach (var file in BaseThemes)
        {
            var keys = Keys(Path.Combine(ThemesDirectory, file));
            var missing = TaskHomeTokens.Where(t => !keys.Contains(t)).ToArray();
            Assert.True(missing.Length == 0, $"{file} lacks the Task Home tokens: {string.Join(", ", missing)}");
        }
    }

    [Fact]
    public void EveryCatalogIconKeyExistsInShared()
    {
        var shared = IconMap();
        var missing = CatalogIconKeys().Where(k => !shared.ContainsKey(k)).ToArray();
        Assert.True(missing.Length == 0, $"_Shared.xaml lacks these icon keys: {string.Join(", ", missing)}");
    }

    [Fact]
    public void EveryIconKeyHasAGlyphInTheBundledFont()
    {
        var font = new GlyphTypeface(new Uri(Path.Combine(RepoRoot, "Resources", "Fonts", "tabler-icons.ttf")));
        var missing = IconMap()
            .Where(kv => kv.Value.Length != 1 || !font.CharacterToGlyphMap.ContainsKey(kv.Value[0]))
            .Select(kv => $"{kv.Key} (U+{(kv.Value.Length > 0 ? ((int)kv.Value[0]).ToString("X4") : "empty")})")
            .ToArray();
        Assert.True(missing.Length == 0, $"tabler-icons.ttf has no glyph for: {string.Join(", ", missing)}");
    }

    [Fact]
    public void TaskHomeStylesApplyAndFollowTheirStates() => RunSta(() =>
    {
        _ = System.IO.Packaging.PackUriHelper.UriSchemePack; // registers pack:// for the FontFamily resources
        var resources = new System.Windows.ResourceDictionary();
        resources.MergedDictionaries.Add(LoadDictionary(Path.Combine(ThemesDirectory, "Light.xaml")));
        resources.MergedDictionaries.Add(LoadDictionary(Path.Combine(ThemesDirectory, "Accents", "Light_Green.xaml")));
        resources.MergedDictionaries.Add(LoadDictionary(Path.Combine(ThemesDirectory, "_Shared.xaml")));
        var host = new System.Windows.Controls.StackPanel { Resources = resources };

        System.Windows.Controls.Control Add(System.Windows.Controls.Control c, string style)
        {
            c.Style = (System.Windows.Style)resources[style];
            host.Children.Add(c);
            return c;
        }

        var rail = (System.Windows.Controls.RadioButton)Add(new System.Windows.Controls.RadioButton { Content = "Mark up", Tag = "x", IsChecked = true }, "RailTaskButton");
        var step = (System.Windows.Controls.RadioButton)Add(new System.Windows.Controls.RadioButton { Content = "Step", Tag = "2", IsChecked = null }, "WizardStepRow");
        var choice = (System.Windows.Controls.RadioButton)Add(new System.Windows.Controls.RadioButton { Content = "Choice", IsChecked = true }, "WizardChoiceCard");
        var emptyTagChoice = (System.Windows.Controls.RadioButton)Add(new System.Windows.Controls.RadioButton { Content = "Choice", Tag = "" }, "WizardChoiceCard");
        foreach (var key in new[] { "RailFooterButton", "WizardPrimaryButton", "WizardSecondaryButton", "DocBarButton", "HomeQuickCard", "HomeRecentCard" })
            Add(new System.Windows.Controls.Button { Content = key, Tag = "x" }, key);
        var docBar = new System.Windows.Controls.Border { Style = (System.Windows.Style)resources["DocBarSurface"] };
        host.Children.Add(docBar);

        host.Measure(new System.Windows.Size(800, 2000));
        host.Arrange(new System.Windows.Rect(0, 0, 800, 2000));

        foreach (var c in host.Children.OfType<System.Windows.Controls.ContentControl>())
            Assert.True(c.Template is not null && System.Windows.Media.VisualTreeHelper.GetChildrenCount(c) > 0, $"{c.Content} has no template");

        Brush Part(System.Windows.Controls.Control c, string name) =>
            ((System.Windows.Controls.Border)c.Template.FindName(name, c)).Background;
        var accentDim = ((SolidColorBrush)resources["AccentDim"]).Color;
        var accent = ((SolidColorBrush)resources["Accent"]).Color;

        // Checked rail item: the icon tile takes the accent wash.
        Assert.Equal(accentDim, ((SolidColorBrush)Part(rail, "Tile")).Color);
        // Done step (IsChecked = null): the badge is filled with the accent and shows the check glyph.
        Assert.Equal(accent, ((SolidColorBrush)Part(step, "Badge")).Color);
        Assert.Equal(System.Windows.Visibility.Visible, ((System.Windows.FrameworkElement)step.Template.FindName("Chk", step)).Visibility);
        // A choice card without a Tag hides its icon tile; checked = accent wash.
        Assert.Equal(System.Windows.Visibility.Collapsed, ((System.Windows.FrameworkElement)choice.Template.FindName("Tile", choice)).Visibility);
        Assert.Equal(accentDim, ((SolidColorBrush)Part(choice, "Bd")).Color);
        Assert.Equal(System.Windows.Visibility.Collapsed, ((System.Windows.FrameworkElement)emptyTagChoice.Template.FindName("Tile", emptyTagChoice)).Visibility);

        // Shadows take the theme's ShadowColor, in a template part and in a style setter, and follow a theme switch
        // (ThemeManager swaps values key by key in the theme dictionary).
        System.Windows.Media.Color RailShadow() =>
            ((System.Windows.Media.Effects.DropShadowEffect)((System.Windows.Controls.Border)rail.Template.FindName("Plate", rail)).Effect).Color;
        System.Windows.Media.Color DocBarShadow() => ((System.Windows.Media.Effects.DropShadowEffect)docBar.Effect).Color;
        var lightShadow = (System.Windows.Media.Color)resources["ShadowColor"];
        Assert.Equal(lightShadow, RailShadow());
        Assert.Equal(lightShadow, DocBarShadow());
        var darkShadow = (System.Windows.Media.Color)LoadDictionary(Path.Combine(ThemesDirectory, "Dark.xaml"))["ShadowColor"];
        Assert.NotEqual(lightShadow, darkShadow);
        resources.MergedDictionaries[0]["ShadowColor"] = darkShadow;
        Assert.Equal(darkShadow, RailShadow());
        Assert.Equal(darkShadow, DocBarShadow());
    });

    private static System.Windows.ResourceDictionary LoadDictionary(string path)
    {
        using var stream = File.OpenRead(path);
        return (System.Windows.ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream,
            new System.Windows.Markup.ParserContext { BaseUri = new Uri(path) });
    }

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception e) { failure = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static IEnumerable<string> CatalogIconKeys() =>
        TaskCatalog.All.Select(t => t.Icon)
            .Concat(TaskCatalog.All.SelectMany(t => TaskCatalog.Commands(t.Id)).Select(c => c.Icon))
            .Concat(TaskCatalog.All.SelectMany(t => t.Steps).SelectMany(s => s.Choices).Select(c => c.Icon))
            .Where(k => !string.IsNullOrEmpty(k))
            .Distinct();

    private static Dictionary<string, string> IconMap() =>
        XDocument.Load(Path.Combine(ThemesDirectory, "_Shared.xaml")).Root!.Elements()
            .Select(e => (Key: e.Attribute(Xaml + "Key")?.Value, e.Value))
            .Where(p => p.Key is not null && p.Key.StartsWith("Ico_", StringComparison.Ordinal))
            .ToDictionary(p => p.Key!, p => p.Value);

    private static HashSet<string> Keys(string path)
    {
        var keys = XDocument.Load(path).Root!.Elements()
            .Select(e => e.Attribute(Xaml + "Key")?.Value)
            .Where(k => k is not null)
            .Select(k => k!)
            .ToList();
        var duplicates = keys.GroupBy(k => k).Where(g => g.Count() > 1).Select(g => g.Key).ToArray();
        Assert.True(duplicates.Length == 0, $"{Path.GetFileName(path)} defines keys twice: {string.Join(", ", duplicates)}");
        return [.. keys];
    }

    private static void AssertSameKeys(HashSet<string> reference, HashSet<string> other, string refName, string otherName)
    {
        var missing = reference.Except(other).OrderBy(x => x).ToArray();
        var extra = other.Except(reference).OrderBy(x => x).ToArray();
        Assert.True(missing.Length == 0 && extra.Length == 0,
            $"{otherName} differs from {refName}. Missing: [{string.Join(", ", missing)}] Extra: [{string.Join(", ", extra)}]");
    }

    // Walk up from the test bin dir to the repo root (the folder that has a Themes dir).
    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "Themes")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return directory!.FullName;
    }
}
