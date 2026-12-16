using MoonLeap.Core.Models;

namespace MoonLeap.Core.Tests;

public sealed class ModelLocationsTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "moonleap-models-" + Guid.NewGuid().ToString("N"));

    public ModelLocationsTests() => Directory.CreateDirectory(_temp);

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private string MakeModel(string root, string id, bool complete = true)
    {
        var dir = Path.Combine(root, id);
        Directory.CreateDirectory(dir);
        foreach (var f in new[] { "encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx", "tokens.txt" })
            if (complete || f != "joiner.int8.onnx") File.WriteAllText(Path.Combine(dir, f), "x");
        return dir;
    }

    [Fact]
    public void CatalogIdsAreUniqueValidFolderNamesWithPinnedHashes()
    {
        Assert.Equal(ModelCatalog.All.Count, ModelCatalog.All.Select(m => m.Id).Distinct().Count());
        foreach (var m in ModelCatalog.All)
        {
            Assert.True(ModelLocations.IsValidId(m.Id), m.Id);
            Assert.Matches("^[0-9a-f]{64}$", m.Sha256);
            Assert.StartsWith("https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/", m.Url.ToString());
            Assert.EndsWith(".tar.bz2", m.Url.ToString());
        }
    }

    [Theory]
    [InlineData("parakeet-v2", true)]
    [InlineData("", false)]
    [InlineData(".work-parakeet-v2", false)]
    [InlineData("..", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    public void OnlyPlainFolderNamesAreValidIds(string id, bool valid) => Assert.Equal(valid, ModelLocations.IsValidId(id));

    [Fact]
    public void FindsAModelInTheUserFolder()
    {
        var user = Path.Combine(_temp, "user");
        var expected = MakeModel(user, "parakeet-v2");
        var program = Path.Combine(_temp, "app", "bin");
        Directory.CreateDirectory(program);

        Assert.Equal(expected, ModelLocations.Find("parakeet-v2", program, user));
        Assert.Null(ModelLocations.Find("parakeet-v3", program, user));
    }

    [Fact]
    public void ANearerModelsFolderWinsOverTheUserFolder()
    {
        var user = Path.Combine(_temp, "user");
        MakeModel(user, "parakeet-v2");
        var program = Path.Combine(_temp, "app", "bin");
        Directory.CreateDirectory(program);
        var near = MakeModel(Path.Combine(_temp, "app", "models"), "parakeet-v2");

        Assert.Equal(near, ModelLocations.Find("parakeet-v2", program, user));
    }

    [Fact]
    public void InstalledListsOnlyCompleteModelsAndIgnoresDotFolders()
    {
        var user = Path.Combine(_temp, "user");
        MakeModel(user, "parakeet-v2");
        MakeModel(user, "parakeet-v3", complete: false);
        MakeModel(user, ".work-parakeet-110m");
        var program = Path.Combine(_temp, "bin");
        Directory.CreateDirectory(program);

        Assert.Equal(["parakeet-v2"], ModelLocations.Installed(program, user).Select(m => m.Id));
    }

    [Fact]
    public void FindModelRootAcceptsTheWrappedAndTheFlatLayout()
    {
        var wrapped = Path.Combine(_temp, "wrapped");
        var inner = MakeModel(wrapped, "sherpa-onnx-nemo-parakeet");
        Assert.Equal(inner, ModelLocations.FindModelRoot(wrapped));

        var flat = MakeModel(_temp, "flat");
        Assert.Equal(flat, ModelLocations.FindModelRoot(flat));

        var empty = Path.Combine(_temp, "empty");
        Directory.CreateDirectory(empty);
        Assert.Null(ModelLocations.FindModelRoot(empty));
    }
}
