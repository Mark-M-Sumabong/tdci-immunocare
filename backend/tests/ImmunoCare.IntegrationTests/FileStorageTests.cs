using System.Text;
using ImmunoCare.Application.Storage;
using ImmunoCare.Infrastructure;
using ImmunoCare.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>Step 4's file storage providers as AddInfrastructure wires them (section 13.2).</summary>
public sealed class FileStorageTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "immunocare-storage-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static ServiceProvider Services(params (string Key, string Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(s => s.Key, s => (string?)s.Value))
            .Build();
        return new ServiceCollection().AddLogging().AddInfrastructure(configuration).BuildServiceProvider();
    }

    private ServiceProvider LocalDisk(string? rootPath = null) =>
        Services(("Attachments:Storage:Provider", "LocalDisk"), ("Attachments:Storage:LocalDisk:RootPath", rootPath ?? root));

    private static string Key() => StorageKeys.New(7, new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero));

    private static async Task<byte[]?> ReadAsync(IFileStorage storage, string key)
    {
        await using var stream = await storage.OpenReadAsync(key, CancellationToken.None);
        if (stream is null)
        {
            return null;
        }

        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        return copy.ToArray();
    }

    [Fact]
    public async Task LocalDisk_StoresReadsAndDeletes_UnderTheKeyOnly()
    {
        using var services = LocalDisk();
        var storage = services.GetRequiredService<IFileStorage>();
        var key = Key();
        var content = Encoding.ASCII.GetBytes("%PDF-1.7 test %%EOF");

        await storage.SaveAsync(key, new MemoryStream(content), CancellationToken.None);

        // {root}/7/2026/12/{id}: no extension, no file name, nothing left over from writing.
        var file = Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
        Assert.Equal(Path.Combine(root, "7", "2026", "12", key.Split('/')[^1]), file);
        Assert.Equal(content, await ReadAsync(storage, key));

        Assert.True(await storage.TryDeleteAsync(key, CancellationToken.None));
        Assert.Null(await ReadAsync(storage, key));
        Assert.True(await storage.TryDeleteAsync(key, CancellationToken.None));
    }

    [Fact]
    public async Task LocalDisk_NeverOverwritesAStoredFile()
    {
        using var services = LocalDisk();
        var storage = services.GetRequiredService<IFileStorage>();
        var key = Key();
        await storage.SaveAsync(key, new MemoryStream([1, 2, 3]), CancellationToken.None);

        await Assert.ThrowsAnyAsync<IOException>(() => storage.SaveAsync(key, new MemoryStream([4, 5, 6]), CancellationToken.None));

        Assert.Equal([1, 2, 3], await ReadAsync(storage, key));
        Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("../../outside")]
    [InlineData("7/2026/12/../../../../outside")]
    [InlineData("7/2026/12/NOT-HEX-0000000000000000000000000")]
    [InlineData("C:/Windows/win.ini")]
    public async Task LocalDisk_RefusesAnythingThatIsntAGeneratedKey(string key)
    {
        using var services = LocalDisk();
        var storage = services.GetRequiredService<IFileStorage>();

        await Assert.ThrowsAsync<ArgumentException>(() => storage.SaveAsync(key, new MemoryStream([1]), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => storage.OpenReadAsync(key, CancellationToken.None));
        Assert.False(await storage.TryDeleteAsync(key, CancellationToken.None));
    }

    [Fact]
    public void LocalDisk_ExpandsEnvironmentVariables()
    {
        Environment.SetEnvironmentVariable("IMMUNOCARE_STORAGE_TEST_ROOT", root);
        using var services = LocalDisk("%IMMUNOCARE_STORAGE_TEST_ROOT%/attachments");
        Assert.NotNull(services.GetRequiredService<IFileStorage>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative/attachments")]
    [InlineData("%IMMUNOCARE_STORAGE_TEST_UNSET%/attachments")]
    public void LocalDisk_WithoutAnAbsoluteFolder_FailsWhenFirstUsed(string rootPath)
    {
        using var services = LocalDisk(rootPath);
        var error = Assert.Throws<InvalidOperationException>(() => services.GetRequiredService<IFileStorage>());
        Assert.Contains("Attachments:Storage:LocalDisk:RootPath", error.Message);
    }

    [Fact]
    public void LocalDisk_IsTheDefault_AndNeedsItsFolder()
    {
        using var services = Services();
        Assert.Throws<InvalidOperationException>(() => services.GetRequiredService<IFileStorage>());
    }

    [Fact]
    public void InMemory_IsAvailableForTests()
    {
        using var services = Services(("Attachments:Storage:Provider", "InMemory"));
        Assert.IsType<InMemoryFileStorage>(services.GetRequiredService<IFileStorage>());
    }

    [Theory]
    [InlineData("ObjectStorage", "not available yet")]
    [InlineData("S3", "must be LocalDisk")]
    public void AProviderThatIsntBuilt_FailsAtStartUp(string provider, string message)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Services(("Attachments:Storage:Provider", provider)));
        Assert.Contains(message, error.Message);
    }
}
