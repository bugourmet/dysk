using Dysk.App.Services;
using Xunit;

namespace Dysk.App.Tests.Services;

public sealed class SingleInstanceTests
{
    [Fact]
    public void Default_data_folder_uses_plain_name()
    {
        Assert.Equal("Dysk", SingleInstance.ScopeName(null));
        Assert.Equal("Dysk", SingleInstance.ScopeName(""));
    }

    [Fact]
    public void Custom_data_folder_gets_its_own_stable_case_insensitive_name()
    {
        var a = SingleInstance.ScopeName(@"C:\Temp\DyskA");
        Assert.StartsWith("Dysk.", a);
        Assert.Equal(a, SingleInstance.ScopeName(@"c:\temp\dyska"));
        Assert.NotEqual(a, SingleInstance.ScopeName(@"C:\Temp\DyskB"));
        Assert.DoesNotContain(Path.DirectorySeparatorChar, a);
    }
}
