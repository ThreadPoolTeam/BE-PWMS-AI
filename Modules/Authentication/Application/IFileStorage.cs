namespace Authentication.Application;

internal interface IFileStorage
{
    Task Write(string key, ReadOnlyMemory<byte> content, CancellationToken ct);
    Stream? Read(string key);
    void Delete(string key);
}
