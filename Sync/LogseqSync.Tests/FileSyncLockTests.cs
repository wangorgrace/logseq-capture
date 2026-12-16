using LogseqSync.Core;

namespace LogseqSync.Tests;

public class FileSyncLockTests
{
    [Fact]
    public async Task Second_acquire_times_out_while_first_is_held()
    {
        var dir = Path.Combine(Path.GetTempPath(), "LogseqSyncTests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "sub", "sync.lock");
        try
        {
            var syncLock = new FileSyncLock(path, TimeSpan.FromMilliseconds(250));

            using var first = await syncLock.AcquireAsync();
            var ex = await Assert.ThrowsAsync<SyncException>(() => syncLock.AcquireAsync());
            Assert.Equal("另一个同步操作正在进行", ex.Message);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Acquire_succeeds_again_after_dispose()
    {
        var dir = Path.Combine(Path.GetTempPath(), "LogseqSyncTests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "sync.lock");
        try
        {
            var syncLock = new FileSyncLock(path, TimeSpan.FromMilliseconds(250));

            var first = await syncLock.AcquireAsync();
            first.Dispose();

            using var second = await syncLock.AcquireAsync();
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
