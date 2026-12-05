namespace VailITNotes.Core.Tests;

public class SettingsTests
{
    [Fact]
    public void Round_trips_and_survives_a_broken_file()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        var s = new AppSettings { Theme = ThemeMode.Dark, ShowLineNumbers = false, AutoLockMinutes = 9 };
        s.LastSession.Add(new WindowSession { NoteIds = [Guid.NewGuid()], Bounds = [1, 2, 3, 4] });
        s.Save(path);

        var loaded = AppSettings.Load(path);
        Assert.Equal(ThemeMode.Dark, loaded.Theme);
        Assert.False(loaded.ShowLineNumbers);
        Assert.Equal(9, loaded.AutoLockMinutes);
        Assert.Single(loaded.LastSession);

        File.WriteAllText(path, "{ not json");
        Assert.Equal(ThemeMode.System, AppSettings.Load(path).Theme);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }
}
