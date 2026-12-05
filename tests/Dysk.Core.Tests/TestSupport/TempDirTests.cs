using Dysk.Tests.Support;
using Xunit;

namespace Dysk.Core.Tests.TestSupport;

public sealed class TempDirTests
{
    private static string NewDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "dysk-tmp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    [Fact]
    public void Delete_waits_out_a_briefly_held_file()
    {
        var dir = NewDir();
        var file = Path.Combine(dir, "dysk.db");
        var held = new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        _ = Task.Delay(150).ContinueWith(_ => held.Dispose());

        TempDir.Delete(dir);

        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    public void Delete_never_throws_when_file_stays_locked()
    {
        var dir = NewDir();
        using (new FileStream(Path.Combine(dir, "x"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            TempDir.Delete(dir, TimeSpan.FromMilliseconds(100));
        TempDir.Delete(dir);
        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    public void Delete_ignores_missing_dir() => TempDir.Delete(Path.Combine(Path.GetTempPath(), "dysk-none-" + Guid.NewGuid().ToString("N")));
}
