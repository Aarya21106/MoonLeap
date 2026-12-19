using MoonLeap.Core.Brain;
using MoonLeap.Core.Nlu;

namespace MoonLeap.Core.Tests;

public class SetupTests
{
    [Fact]
    public void PicksTheNewestSmallGemmaAndNeverAnEmbeddingModel()
    {
        Assert.Equal("gemma4:e2b", OllamaLocator.PickGemma(["llama3:8b", "gemma3:4b", "gemma4:e4b", "gemma4:e2b", "embeddinggemma:latest"]));
        Assert.Equal("gemma3:4b", OllamaLocator.PickGemma(["gemma3:1b", "gemma3:27b", "gemma3:4b"]));
        Assert.Null(OllamaLocator.PickGemma(["llama3:8b", "embeddinggemma:latest"]));
    }

    [Fact]
    public void ReadsOllamaModelNamesFromTheManifestFolders()
    {
        var root = Path.Combine(Path.GetTempPath(), "moonleap-ollama-" + Guid.NewGuid().ToString("N"));
        try
        {
            var library = Path.Combine(root, "manifests", "registry.ollama.ai", "library", "gemma4");
            Directory.CreateDirectory(library);
            File.WriteAllText(Path.Combine(library, "e2b"), "{}");
            var user = Path.Combine(root, "manifests", "hf.co", "someone", "repo");
            Directory.CreateDirectory(user);
            File.WriteAllText(Path.Combine(user, "Q4"), "{}");
            Assert.Equal(["gemma4:e2b", "hf.co/someone/repo:Q4"], OllamaLocator.ModelsOnDisk(root).Order(StringComparer.Ordinal));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void EveryGuideSectionHasTextAndEveryCommandHasATab()
    {
        Assert.All(GuideTopics.All, t => { Assert.NotEmpty(t.Body); Assert.All(t.Examples, e => Assert.NotEmpty(e.TryIt)); });
        foreach (var group in GuideTopics.All.SelectMany(t => t.Groups)) Assert.Contains(group, CommandCatalog.Groups);
        foreach (var title in GuideTopics.All.SelectMany(t => t.Titles)) Assert.Contains(CommandCatalog.All, e => e.Title == title);
    }
}
