namespace Haraka.Tests;

/// <summary>The Start menu shortcut that makes Haraka show up in Windows Search.</summary>
public sealed class StartMenuTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), $"haraka-startmenu-{Guid.NewGuid():N}");
    string Lnk => Path.Combine(_dir, "Programs", "Haraka.lnk");
    string Exe(string name) => Path.Combine(_dir, name, "Haraka.exe");

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }

    [Fact]
    public void A_shortcut_is_made_pointing_at_the_exe()
    {
        StartMenu.Ensure(Exe("installed"), installed: true, Lnk);
        Assert.Equal(Exe("installed"), StartMenu.Target(Lnk), ignoreCase: true);
    }

    [Fact]
    public void The_installed_copy_takes_the_shortcut_over()
    {
        StartMenu.Ensure(Exe("downloads"), installed: false, Lnk);
        StartMenu.Ensure(Exe("installed"), installed: true, Lnk);
        Assert.Equal(Exe("installed"), StartMenu.Target(Lnk), ignoreCase: true);
    }

    [Fact]
    public void Another_copy_leaves_an_existing_shortcut_alone()
    {
        StartMenu.Ensure(Exe("installed"), installed: true, Lnk);
        StartMenu.Ensure(Exe("downloads"), installed: false, Lnk);
        Assert.Equal(Exe("installed"), StartMenu.Target(Lnk), ignoreCase: true);
    }
}
