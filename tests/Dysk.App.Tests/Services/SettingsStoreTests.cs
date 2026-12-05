using Dysk.App.Services;
using Xunit;

namespace Dysk.App.Tests.Services;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "dysk-settings-" + Guid.NewGuid().ToString("N") + ".json");
    public void Dispose() { if (File.Exists(_path)) File.Delete(_path); }

    [Fact]
    public void Load_missing_returns_defaults()
    {
        var s = new SettingsStore(_path).Load();
        Assert.False(s.OnboardingDone);
        Assert.False(s.Autostart);
        Assert.Equal(90, s.RetentionDays);
        Assert.Equal("System", s.Theme);
        Assert.Empty(s.RatedTbwByDrive);
        Assert.Equal(1, s.RefreshSeconds);
        Assert.Equal(10, s.ChartMinutes);
        Assert.False(s.ActivityLog);
    }

    [Fact]
    public void Save_then_Load_roundtrips()
    {
        var store = new SettingsStore(_path);
        var s = new AppSettings { OnboardingDone = true, Autostart = true, RetentionDays = 30, Theme = "Dark", RatedTbwByDrive = new() { ["disk0"] = 600 } };
        store.Save(s);
        var back = store.Load();
        Assert.True(back.OnboardingDone);
        Assert.Equal(30, back.RetentionDays);
        Assert.Equal("Dark", back.Theme);
        Assert.Equal(600, back.RatedTbwByDrive["disk0"]);
    }

    [Fact]
    public void Load_corrupt_file_returns_defaults_without_throwing()
    {
        File.WriteAllText(_path, "{oops");
        Assert.Equal(90, new SettingsStore(_path).Load().RetentionDays);
    }

    [Fact]
    public void RetentionDays_is_clamped_to_7_365()
    {
        var store = new SettingsStore(_path);
        store.Save(new AppSettings { RetentionDays = 2 });
        Assert.Equal(7, store.Load().RetentionDays);
        store.Save(new AppSettings { RetentionDays = 9999 });
        Assert.Equal(365, store.Load().RetentionDays);
    }

    [Fact]
    public void New_display_and_log_settings_roundtrip()
    {
        var store = new SettingsStore(_path);
        store.Save(new AppSettings { RefreshSeconds = 5, ChartMinutes = 30, ActivityLog = true });
        var back = store.Load();
        Assert.Equal(5, back.RefreshSeconds);
        Assert.Equal(30, back.ChartMinutes);
        Assert.True(back.ActivityLog);
    }

    [Fact]
    public void Unsupported_refresh_and_chart_values_fall_back_to_defaults()
    {
        var store = new SettingsStore(_path);
        store.Save(new AppSettings { RefreshSeconds = 0, ChartMinutes = 7 });
        var back = store.Load();
        Assert.Equal(1, back.RefreshSeconds);
        Assert.Equal(10, back.ChartMinutes);
    }
}
