using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using ImmunoCare.Application.Storage;
using Microsoft.Extensions.Logging;

namespace ImmunoCare.Infrastructure.Storage;

/// <summary>
/// Attachments:Storage (docs/architecture/medical-request-draft.md, section 13.2). Provider LocalDisk (the default),
/// ObjectStorage (not available yet) or InMemory (tests only).
/// </summary>
public sealed class AttachmentStorageOptions
{
    public const string Section = "Attachments:Storage";
    public string Provider { get; set; } = Providers.LocalDisk;

    public LocalDiskOptions LocalDisk { get; set; } = new();

    public static class Providers
    {
        public const string LocalDisk = "LocalDisk";
        public const string ObjectStorage = "ObjectStorage";
        public const string InMemory = "InMemory";
    }

    public sealed class LocalDiskOptions
    {
        /// <summary>An absolute folder outside the repository and the web root. Environment variables are expanded.</summary>
        public string? RootPath { get; set; }

        /// <summary>
        /// Set to true only when <see cref="RootPath"/> is a mounted, encrypted volume that outlives the container and is
        /// shared by every instance. Outside Development and Testing the API refuses to start without it, because files on
        /// a container's own disk are lost at the next redeploy (docs/architecture/environments.md, G1).
        /// </summary>
        public bool PersistentVolume { get; set; }
    }
}

/// <summary>The shape of every key <see cref="StorageKeys"/> generates; anything else is refused, so a key can't leave the root.</summary>
internal static partial class StorageKeyFormat
{
    [GeneratedRegex("^[0-9]{1,10}/[0-9]{4}/[0-9]{2}/[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    public static string Check(string key) =>
        Pattern().IsMatch(key) ? key : throw new ArgumentException("Not a storage key.", nameof(key));
}

/// <summary>
/// Files under a folder on a disk: <c>{root}/{clientId}/{yyyy}/{MM}/{id}</c>, no extension, no file name. For
/// Development, and for production only on a mounted, encrypted volume (section 13.2). Logs keys, never names.
/// </summary>
internal sealed partial class LocalDiskFileStorage(string rootPath, ILogger<LocalDiskFileStorage> logger) : IFileStorage
{
    /// <summary>The configured root, expanded; start-up fails with a clear message when it is missing or relative.</summary>
    public static string RootPathFrom(AttachmentStorageOptions options)
    {
        var configured = options.LocalDisk.RootPath;
        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new InvalidOperationException(
                $"{AttachmentStorageOptions.Section}:LocalDisk:RootPath is not configured. Set it to an absolute folder outside the repository "
                + "and the web root (Development sets %LOCALAPPDATA%/ImmunoCare/attachments in appsettings.Development.json).");
        }

        var expanded = Environment.ExpandEnvironmentVariables(configured.Trim());
        if (!Path.IsPathFullyQualified(expanded))
        {
            throw new InvalidOperationException(
                $"{AttachmentStorageOptions.Section}:LocalDisk:RootPath must be an absolute path once environment variables are expanded.");
        }

        return Path.GetFullPath(expanded);
    }

    public async Task SaveAsync(string key, Stream content, CancellationToken cancellationToken)
    {
        var path = PathOf(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Written next to its place and moved in when complete, so a reader never sees half a file.
        var partial = $"{path}.{Guid.NewGuid():N}.partial";
        try
        {
            await using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81_920, useAsync: true))
            {
                await content.CopyToAsync(file, cancellationToken);
            }

            File.Move(partial, path, overwrite: false);
        }
        catch
        {
            TryDeleteFile(partial);
            throw;
        }
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            Stream stream = new FileStream(PathOf(key), FileMode.Open, FileAccess.Read, FileShare.Read, 81_920, useAsync: true);
            return Task.FromResult<Stream?>(stream);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return Task.FromResult<Stream?>(null);
        }
    }

    public Task<bool> TryDeleteAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            File.Delete(PathOf(key));
            return Task.FromResult(true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // TODO(orphan-sweep): a later clean-up removes stored files that no row refers to.
            LogDeleteFailed(logger, key, e);
            return Task.FromResult(false);
        }
    }

    private string PathOf(string key) => Path.Combine(rootPath, StorageKeyFormat.Check(key).Replace('/', Path.DirectorySeparatorChar));

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A leftover ".partial" file is never served; the orphan sweep removes it.
        }
    }

    [LoggerMessage(EventId = 4201, Level = LogLevel.Warning, Message = "Stored file {StorageKey} could not be deleted; left for the orphan sweep")]
    private static partial void LogDeleteFailed(ILogger logger, string storageKey, Exception exception);
}

/// <summary>Files in memory, for tests only (section 13.2): nothing touches a disk.</summary>
public sealed class InMemoryFileStorage : IFileStorage
{
    private readonly ConcurrentDictionary<string, byte[]> files = new(StringComparer.Ordinal);

    /// <summary>The keys stored now, for tests.</summary>
    public IReadOnlyCollection<string> Keys => files.Keys.ToList();

    public async Task SaveAsync(string key, Stream content, CancellationToken cancellationToken)
    {
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, cancellationToken);
        if (!files.TryAdd(StorageKeyFormat.Check(key), copy.ToArray()))
        {
            throw new IOException("A file is already stored under this key.");
        }
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult<Stream?>(files.TryGetValue(key, out var bytes) ? new MemoryStream(bytes, writable: false) : null);

    public Task<bool> TryDeleteAsync(string key, CancellationToken cancellationToken)
    {
        files.TryRemove(key, out _);
        return Task.FromResult(true);
    }
}
