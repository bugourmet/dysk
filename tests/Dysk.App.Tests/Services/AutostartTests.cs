using Dysk.App.Services;
using Xunit;

namespace Dysk.App.Tests.Services;

public sealed class AutostartTests
{
    [Fact]
    public void BuildCreateArgs_quotes_path_with_spaces()
    {
        var args = Autostart.BuildCreateArgs(@"C:\My Apps\Dysk\Dysk.exe");
        Assert.Equal(["/Create", "/TN", "Dysk", "/TR", "\"C:\\My Apps\\Dysk\\Dysk.exe\" --tray", "/SC", "ONLOGON", "/RL", "HIGHEST", "/F"], args);
    }

    [Fact]
    public void BuildDeleteArgs_targets_task()
    {
        Assert.Equal(["/Delete", "/TN", "Dysk", "/F"], Autostart.BuildDeleteArgs());
    }
}
