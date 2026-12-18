using System.Text.RegularExpressions;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Settings;

namespace MoonLeap.Core.Tests;

public class LocalBrainCatalogTests
{
    private static readonly Regex Sha256 = new("^[0-9a-f]{64}$");
    private static readonly Regex Commit = new("^[0-9a-f]{40}$");

    [Fact]
    public void IdsAreUniqueAndPlainFolderNames()
    {
        var ids = LocalBrainCatalog.All.Select(m => m.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(ids, id => Assert.Matches("^[a-z0-9][a-z0-9.-]*$", id));
    }

    [Fact]
    public void ModelsArePinnedToACommitAndAHash()
    {
        Assert.All(LocalBrainCatalog.All, m =>
        {
            Assert.Matches(Sha256, m.Sha256);
            Assert.Matches(Commit, m.Commit);
            Assert.True(m.Bytes > 0);
            Assert.True(m.RamMb > 0);
            Assert.EndsWith(".gguf", m.File, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(m.Title));
            Assert.False(string.IsNullOrWhiteSpace(m.Summary));
            Assert.False(string.IsNullOrWhiteSpace(m.Benefits));
            Assert.Equal(Uri.UriSchemeHttps, m.Url.Scheme);
            Assert.Equal("huggingface.co", m.Url.Host);
            Assert.Equal($"/{m.Repo}/resolve/{m.Commit}/{m.File}", m.Url.AbsolutePath);
            Assert.DoesNotContain("/main/", m.Url.AbsolutePath, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void RuntimeIsPinned()
    {
        var r = LocalBrainCatalog.Runtime;
        Assert.Matches(Sha256, r.Sha256);
        Assert.True(r.Bytes > 0);
        Assert.True(r.UnpackedBytes > r.Bytes);
        Assert.Equal(Uri.UriSchemeHttps, r.Url.Scheme);
        Assert.Equal("github.com", r.Url.Host);
        Assert.Contains($"/releases/download/{r.Version}/", r.Url.AbsolutePath, StringComparison.Ordinal);
        Assert.DoesNotContain("latest", r.Url.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDefaultModelIsInTheCatalogAndFirst()
    {
        var id = new BrainSettings().BuiltInModel;
        Assert.NotNull(LocalBrainCatalog.Find(id));
        Assert.Equal(id, LocalBrainCatalog.All[0].Id);
    }

    [Theory]
    [InlineData("gemma-4-e2b", "gemma-4-e2b")]
    [InlineData(" GEMMA-4-E4B ", "gemma-4-e4b")]
    [InlineData("qwen3-4b", "qwen3-4b")]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("llama", null)]
    public void Find(string? id, string? expected) => Assert.Equal(expected, LocalBrainCatalog.Find(id)?.Id);

    [Fact]
    public void LocationsFollowTheLayout()
    {
        var root = Path.Combine(Path.GetTempPath(), "ml-brain-layout");
        var m = LocalBrainCatalog.All[0];
        Assert.Equal(Path.Combine(root, "runtime", "b13418", "llama-server.exe"), LocalBrainLocations.ServerExe(root));
        Assert.Equal(Path.Combine(root, "models", m.Id, m.File), LocalBrainLocations.ModelFile(m, root));
        Assert.EndsWith(Path.Combine("MoonLeap", "brain"), LocalBrainLocations.DefaultRoot, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void InstalledNeedsTheRuntimeAndAFileOfTheRightSize()
    {
        var root = Path.Combine(Path.GetTempPath(), "ml-brain-" + Guid.NewGuid().ToString("N"));
        var m = LocalBrainCatalog.All[0] with { Bytes = 10 };
        try
        {
            Assert.False(LocalBrainLocations.IsInstalled(m, root));
            Directory.CreateDirectory(LocalBrainLocations.ModelDir(m, root));
            File.WriteAllBytes(LocalBrainLocations.ModelFile(m, root), new byte[9]); // half a download
            Assert.False(LocalBrainLocations.IsModelInstalled(m, root));
            File.WriteAllBytes(LocalBrainLocations.ModelFile(m, root), new byte[10]);
            Assert.True(LocalBrainLocations.IsModelInstalled(m, root));
            Assert.False(LocalBrainLocations.IsInstalled(m, root)); // no runtime yet
            Directory.CreateDirectory(LocalBrainLocations.RuntimeDir(root));
            File.WriteAllBytes(LocalBrainLocations.ServerExe(root), [0]);
            Assert.True(LocalBrainLocations.IsInstalled(m, root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData("llama-server.exe", true)]
    [InlineData("sub/ggml.dll", true)]
    [InlineData("sub\\ggml.dll", true)]
    [InlineData("a/../b.dll", true)]
    [InlineData("../evil.dll", false)]
    [InlineData("..\\evil.dll", false)]
    [InlineData("sub/../../evil.dll", false)]
    [InlineData("/etc/evil", false)]
    [InlineData("\\evil.dll", false)]
    [InlineData("C:\\Windows\\evil.dll", false)]
    [InlineData("C:evil.dll", false)]
    [InlineData("..", false)]
    [InlineData(".", false)]
    [InlineData("", false)]
    public void ZipEntriesCannotEscape(string entry, bool allowed)
    {
        var dest = Path.Combine(Path.GetTempPath(), "ml-zip-dest");
        var path = LocalBrainLocations.SafeEntryPath(dest, entry);
        Assert.Equal(allowed, path is not null);
        if (path is not null) Assert.StartsWith(Path.GetFullPath(dest) + Path.DirectorySeparatorChar, path, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ZipEntryInASiblingFolderWithTheSamePrefixIsRefused() =>
        Assert.Null(LocalBrainLocations.SafeEntryPath(Path.Combine(Path.GetTempPath(), "ml-x"), "../ml-x-evil/a.dll"));

    [Fact]
    public void ServerArgumentsOnTheGpu()
    {
        var args = LocalBrainLaunch.Arguments(@"C:\m\g.gguf", 51234, "gemma-4-e2b", gpu: true);
        Assert.Equal(["-m", @"C:\m\g.gguf", "--host", "127.0.0.1", "--port", "51234", "-c", "4096", "-a", "gemma-4-e2b", "--no-webui", "--jinja", "--reasoning", "off", "-ngl", "99"], args);
    }

    [Fact]
    public void ServerArgumentsOnTheCpuUseNoGpuDevice()
    {
        var args = LocalBrainLaunch.Arguments(@"C:\m\g.gguf", 8080, "q", gpu: false);
        Assert.Equal(["-ngl", "0", "--device", "none"], args.Skip(args.Count - 4));
        Assert.DoesNotContain("--api-key", args); // the key goes in the environment, never on the command line
    }

    [Theory]
    [InlineData(0)]
    [InlineData(70000)]
    public void ServerArgumentsRejectABadPort(int port) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => LocalBrainLaunch.Arguments("m.gguf", port, "a", gpu: true));
}
