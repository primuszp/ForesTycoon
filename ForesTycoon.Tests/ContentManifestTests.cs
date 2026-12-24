using System.Text.RegularExpressions;

namespace ForesTycoon.Tests;

[Collection("missing sounds")]
public class ContentManifestTests
{
    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "ForesTycoon.sln"))) folder = folder.Parent;
        return folder?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    [Fact]
    public void OnlyLibraryAndLicensedPathsAreListed()
    {
        var files = ContentManifest.Files(["""{"a":"Library/sound_fx/UI/UI_Click.wav","b":"Assets/Models/fence-post.glb","c":["Assets/Licensed/depot.glb"],"d":{"e":"Library/sound_fx/UI/UI_Click.wav"}}"""]);
        Assert.Contains("Library/sound_fx/UI/UI_Click.wav", files);
        Assert.Contains("Assets/Licensed/depot.glb", files);
        Assert.DoesNotContain("Assets/Models/fence-post.glb", files);
        Assert.Equal(files.Distinct().OrderBy(file => file, StringComparer.Ordinal), files);
    }

    [Fact]
    public void FilesNamedInCodeAreAlwaysListed() =>
        Assert.All(ContentManifest.NamedInCode, file => Assert.Contains(file, ContentManifest.Files([])));

    [Fact]
    public void TheShippedSoundsAndMusicAreListedThoughOnlyCodeNamesThem()
    {
        var files = ContentManifest.Files([]);
        Assert.Contains("Library/sound_fx/UI/UI_Click_v1.wav", files);
        Assert.Contains(files, file => file.StartsWith("Library/sound_fx/Music/", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{"a":"Library/../secret.wav"}""")]
    [InlineData("""{"a":"Assets/Licensed/../../x.glb"}""")]
    [InlineData("""{"a":"Library/C:/x.wav"}""")]
    public void APathThatLeavesItsFolderIsNotListed(string project) =>
        Assert.DoesNotContain(ContentManifest.Files([project]), file => file.Contains("..") || file.Contains(':'));

    [Fact]
    public void NoShippedPathLeavesItsFolder() =>
        Assert.All(ContentManifest.Shipped(), file => Assert.False(file.Contains("..") || file.Contains(':') || Path.IsPathRooted(file), file));

    // The package holds what this list names; a model the code asks for by a new literal must be added to the list.
    [Fact]
    public void EveryPurchasedFileTheCodeNamesIsInTheList()
    {
        var listed = ContentManifest.Files([]);
        var named = new[] { "ForesTycoon", "ForesTycoon.Desktop", "ForesTycoon.Rules", "ForesTycoon.Simulation" }
            .SelectMany(project => Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), project), "*.cs", SearchOption.AllDirectories))
            .Where(file => !file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar) && !file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                && !file.EndsWith("ContentManifest.cs", StringComparison.Ordinal))
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), """"Assets/Licensed/([\w.\-]+\.\w+)"|LoadLocal\("([\w.\-]+)"""")
                .Select(match => "Assets/Licensed/" + (match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value)))
            .Distinct().ToArray();
        Assert.NotEmpty(named);
        Assert.All(named, file => Assert.Contains(file, listed));
    }

    [Fact]
    public void AMissingSoundIsCountedOnceAndNotLoggedByItself()
    {
        string root = Path.Combine(Path.GetTempPath(), "forestycoon-no-sounds-" + Guid.NewGuid().ToString("N"));
        var lines = new List<string>();
        Assert.Null(ForesTycoon.Audio.AudioContent.TryRead(root, "absent-a.wav", "cue", lines.Add));
        Assert.Null(ForesTycoon.Audio.AudioContent.TryRead(root, "absent-a.wav", "cue", lines.Add));
        Assert.False(ForesTycoon.Audio.AudioContent.Exists(root, "absent-b.wav"));
        Assert.Empty(lines);
        Assert.Matches(@"^\d+ hangfájl hiányzik; a játék nélkülük fut\.$", ForesTycoon.Audio.AudioContent.TakeMissingSummary());
    }
}
