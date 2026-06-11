using ToolHub.App.Utils;

namespace ToolHub.App.Tests;

public sealed class PathUtilsTests
{
    [Fact]
    public void ResolveProjectRoot_ShouldPreferPublishedDirectoryWhenReleaseManifestExists()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"toolhub-pathutils-{Guid.NewGuid():N}");
        var repoRoot = Path.Combine(tempRoot, "repo");
        var publishRoot = Path.Combine(repoRoot, "publish", "win-x64");

        try
        {
            Directory.CreateDirectory(publishRoot);
            File.WriteAllText(Path.Combine(repoRoot, "ToolHub.sln"), string.Empty);
            File.WriteAllText(Path.Combine(repoRoot, "tools.json"), """{"tools":[]}""");
            File.WriteAllText(Path.Combine(publishRoot, "release-manifest.txt"), string.Empty);

            var resolved = PathUtils.ResolveProjectRoot(repoRoot, publishRoot);

            Assert.Equal(Path.GetFullPath(publishRoot), resolved);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
