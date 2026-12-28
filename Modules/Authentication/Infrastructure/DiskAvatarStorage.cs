using Authentication.Application;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Authentication.Infrastructure;

internal sealed class DiskAvatarStorage(IConfiguration config, IHostEnvironment environment) : IFileStorage
{
    private readonly string _root = ResolveRoot(config, environment);

    public async Task Write(string key, ReadOnlyMemory<byte> content, CancellationToken ct)
    {
        Directory.CreateDirectory(_root);
        await using var stream = new FileStream(Path.Combine(_root, key), FileMode.CreateNew, FileAccess.Write,
            FileShare.None, bufferSize: 8192, useAsync: true);
        await stream.WriteAsync(content, ct);
    }

    public Stream? Read(string key)
    {
        try
        {
            return new FileStream(Path.Combine(_root, key), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public void Delete(string key) => File.Delete(Path.Combine(_root, key));

    private static string ResolveRoot(IConfiguration config, IHostEnvironment environment)
    {
        var root = Path.GetFullPath(config["AvatarStorage:Path"] ?? Path.Combine("App_Data", "avatars"),
            environment.ContentRootPath);
        var webroot = Path.GetFullPath(Path.Combine(environment.ContentRootPath, "wwwroot"));
        if (Path.GetRelativePath(webroot, root) is var path && (path == "." ||
            (!Path.IsPathRooted(path) && path != ".." && !path.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal))))
            throw new InvalidOperationException("Avatar storage must be outside the webroot.");
        return root;
    }
}
