using System.Diagnostics;

namespace LogseqSync.Core;

public interface ISyncLock
{
    Task<IDisposable> AcquireAsync(CancellationToken ct = default);
}

public sealed class FileSyncLock : ISyncLock
{
    private readonly string _lockFilePath;
    private readonly TimeSpan _waitTimeout;

    public FileSyncLock(string? lockFilePath = null, TimeSpan? waitTimeout = null)
    {
        _lockFilePath = lockFilePath ?? DefaultLockFilePath;
        _waitTimeout = waitTimeout ?? TimeSpan.FromSeconds(10);
    }

    private static string DefaultLockFilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LogseqSync", "sync.lock");

    public async Task<IDisposable> AcquireAsync(CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(_lockFilePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var stream = new FileStream(_lockFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                return new Handle(stream);
            }
            catch (IOException) when (elapsed.Elapsed < _waitTimeout)
            {
                await Task.Delay(100, ct);
            }
            catch (IOException ex)
            {
                throw new SyncException("另一个同步操作正在进行", ex);
            }
        }
    }

    private sealed class Handle(FileStream stream) : IDisposable
    {
        public void Dispose() => stream.Dispose();
    }
}
