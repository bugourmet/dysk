using System.Windows.Input;
using Dysk.App.Pages;
using Xunit;

namespace Dysk.App.Tests.Pages;

public sealed class GridActivationTests
{
    [Fact]
    public void Enter_opens_the_selected_row_and_other_keys_do_not()
    {
        var opened = new List<string>();
        Assert.True(GridActivation.Handle(Key.Enter, "row", (string s) => opened.Add(s)));
        Assert.False(GridActivation.Handle(Key.Down, "row", (string s) => opened.Add(s)));
        Assert.False(GridActivation.Handle(Key.Enter, null, (string s) => opened.Add(s)));
        Assert.Equal(["row"], opened);
    }
}
