using ToolHub.App;

namespace ToolHub.App.Tests;

public sealed class PythonPackageManagerTests
{
    [Fact]
    public async Task GetInstalledPackagesAsync_ShouldThrowFileNotFoundException_WhenInterpreterNotFound()
    {
        var originalPath = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", null);

        try
        {
            var manager = new PythonPackageManager(AppContext.BaseDirectory);
            await Assert.ThrowsAsync<FileNotFoundException>(async () =>
            {
                await manager.GetInstalledPackagesAsync("non-existent-python-interpreter.exe");
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
        }
    }

    [Fact]
    public async Task InstallPackageAsync_ShouldThrowFileNotFoundException_WhenInterpreterNotFound()
    {
        var originalPath = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", null);

        try
        {
            var manager = new PythonPackageManager(AppContext.BaseDirectory);
            await Assert.ThrowsAsync<FileNotFoundException>(async () =>
            {
                await manager.InstallPackageAsync("non-existent-python-interpreter.exe", "some-package");
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
        }
    }

    [Fact]
    public async Task UninstallPackageAsync_ShouldThrowFileNotFoundException_WhenInterpreterNotFound()
    {
        var originalPath = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", null);

        try
        {
            var manager = new PythonPackageManager(AppContext.BaseDirectory);
            await Assert.ThrowsAsync<FileNotFoundException>(async () =>
            {
                await manager.UninstallPackageAsync("non-existent-python-interpreter.exe", "some-package");
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
        }
    }
}
