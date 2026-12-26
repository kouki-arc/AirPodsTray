using AirPodsTray;
using Xunit;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("AirPodsTray-Settings-");
    private string FilePath => Path.Combine(_root.FullName, "settings.ini");
    private string UserData => Path.Combine(_root.FullName, "Local");
    private SettingsStore Open() => new(_root.FullName, UserData);

    [Fact]
    public void WelcomeAppearsOnceAcrossRestartsWithoutCreatingSettings()
    {
        Assert.True(Open().TryShowWelcome(false));
        Assert.False(Open().TryShowWelcome(false));
        Assert.False(new SettingsStore(Path.Combine(_root.FullName, "Copy"), UserData).TryShowWelcome(false));
        Assert.False(File.Exists(FilePath));
        Assert.Empty(Directory.GetFiles(UserData, "settings.ini", SearchOption.AllDirectories));
    }

    [Fact]
    public void AutoStartAndExistingPortableSettingsSkipWelcome()
    {
        Assert.False(Open().TryShowWelcome(true));
        new AppSettings().SaveTo(FilePath);
        Assert.False(Open().TryShowWelcome(false));
        Assert.False(Directory.Exists(UserData));
    }

    [Fact]
    public void PersonalSettingsSuppressWelcomeEvenWhenOriginalIsGone()
    {
        new AppSettings().SaveTo(FilePath);
        File.SetAttributes(FilePath, FileAttributes.ReadOnly);
        Assert.True(Open().Save(new AppSettings { AutoPause = false }));
        File.SetAttributes(FilePath, FileAttributes.Normal);
        File.Delete(FilePath);
        Assert.False(Open().TryShowWelcome(false));
        var store = Open();
        Assert.False(store.Load().AutoPause);
        Assert.True(store.UsesPersonalFolder);
    }

    [Fact]
    public void NoMarkerAccessNeverBlocksStartupOrRepeatsTheTip()
    {
        File.WriteAllText(UserData, "not a directory");
        Assert.False(Open().TryShowWelcome(false));
        Assert.False(new SettingsStore(_root.FullName, "").TryShowWelcome(false));
        Assert.Equal("not a directory", File.ReadAllText(UserData));
    }

    [Fact]
    public void PortableRemainsPortableAndSurvivesRestart()
    {
        var store = Open();
        var settings = store.Load();
        settings.AutoPause = false;
        Assert.False(store.Save(settings));
        Assert.False(Open().Load().AutoPause);
        Assert.False(Directory.Exists(UserData));
    }

    [Fact]
    public void ReadOnlyPortableSettingsAreKeptAndFallbackSurvivesRestart()
    {
        var original = new AppSettings { AutoPause = false, KeepAwake = true };
        original.SaveTo(FilePath);
        var bytes = File.ReadAllBytes(FilePath);
        File.SetAttributes(FilePath, FileAttributes.ReadOnly);
        var store = Open();
        var settings = store.Load();
        Assert.Equal(original.Format(), settings.Format());
        settings.PopupOnLidOpen = false;
        Assert.True(store.Save(settings));
        settings.LowBatteryAlert = false;
        Assert.False(store.Save(settings));
        Assert.Equal(bytes, File.ReadAllBytes(FilePath));
        Assert.Equal(settings.Format(), Open().Load().Format());
        Assert.Single(Directory.GetFiles(UserData, "settings.ini", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(_root.FullName, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void OtherPortableCopyDoesNotPickUpPersonalSettings()
    {
        new AppSettings().SaveTo(FilePath);
        File.SetAttributes(FilePath, FileAttributes.ReadOnly);
        var store = Open();
        Assert.True(store.Save(new AppSettings { KeepAwake = true }));
        Assert.True(new SettingsStore(_root.FullName + Path.DirectorySeparatorChar, UserData).Load().KeepAwake);
        Assert.False(new SettingsStore(Path.Combine(_root.FullName, "Other"), UserData).Load().KeepAwake);
    }

    [Fact]
    public void TwoFailedDestinationsReportFailureWithoutTruncatingOrPinningFailedPath()
    {
        File.WriteAllText(FilePath, "AutoPause=False");
        File.SetAttributes(FilePath, FileAttributes.ReadOnly);
        File.WriteAllText(UserData, "occupied");
        var store = Open();
        var settings = store.Load();
        settings.AutoPause = true;
        var error = Record.Exception(() => store.Save(settings));
        Assert.True(error is IOException or UnauthorizedAccessException);
        Assert.False(Open().Load().AutoPause);
        Assert.Equal("occupied", File.ReadAllText(UserData));
        File.SetAttributes(FilePath, FileAttributes.Normal);
        Assert.False(store.Save(settings));
        Assert.True(Open().Load().AutoPause);
    }

    [Fact]
    public void TemporarySharingViolationDoesNotPermanentlySwitchStorage()
    {
        new AppSettings().SaveTo(FilePath);
        var store = Open();
        var settings = store.Load();
        settings.KeepAwake = true;
        using (File.Open(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var failure = Record.Exception(() => store.Save(settings));
            Assert.True(failure is IOException or UnauthorizedAccessException);
            Assert.False(Directory.Exists(UserData));
        }
        Assert.False(Open().Load().KeepAwake);
        Assert.False(store.Save(settings));
        Assert.True(Open().Load().KeepAwake);
    }

    [Fact]
    public void NoLocalFolderDoesNotWriteToTheWorkingDirectory()
    {
        new AppSettings().SaveTo(FilePath);
        File.SetAttributes(FilePath, FileAttributes.ReadOnly);
        Assert.Throws<UnauthorizedAccessException>(() =>
            new SettingsStore(_root.FullName, "").Save(new AppSettings { KeepAwake = true }));
        Assert.False(Open().Load().KeepAwake);
    }

    public void Dispose()
    {
        if (File.Exists(FilePath)) File.SetAttributes(FilePath, FileAttributes.Normal);
        _root.Delete(recursive: true);
    }
}

