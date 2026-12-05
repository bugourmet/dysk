using System.Windows.Input;

namespace Dysk.App.Pages;

/// <summary>Enter on a grid row does what double-click does (keyboard access).</summary>
public static class GridActivation
{
    /// <returns>True if handled (set KeyEventArgs.Handled so the grid doesn't move down a row).</returns>
    public static bool Handle<T>(Key key, T? selected, Action<T> open) where T : class
    {
        if (key != Key.Enter || selected is null) return false;
        open(selected);
        return true;
    }
}
