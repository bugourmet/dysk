using Dysk.App.Services;
using Xunit;

namespace Dysk.App.Tests.Services;

public sealed class SingleInstanceTests
{
    [Fact]
    public void Lock_is_machine_wide_and_not_scoped_by_data_folder()
    {
        Assert.Equal(@"Global\Dysk.SingleInstance", SingleInstance.DefaultMutexName);
        Assert.Single(typeof(SingleInstance).GetConstructors());
        Assert.DoesNotContain(typeof(SingleInstance).GetConstructors()[0].GetParameters(), p => p.Name == "dataDir");
    }

    [Fact]
    public void Second_instance_is_never_first()
    {
        var name = "Dysk.Test." + Guid.NewGuid().ToString("N");
        using var a = new SingleInstance(name);
        using var b = new SingleInstance(name);
        Assert.True(a.IsFirst);
        Assert.False(b.IsFirst);
    }
}
