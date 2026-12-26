using System.Reflection;
using System.Runtime.InteropServices;
using AirPodsTray;
using Xunit;

public sealed class DiagnosticTests
{
    private static readonly PodsState Solo = new(0x2024, new(80, false, true),
        new Pod(40, false, false) { CachedAt = DateTime.UtcNow }, 60, false, false, false)
    { CachedCaseAt = DateTime.UtcNow };

    private static DiagnosticSnapshot Capture(PodsState? state) =>
        new(state, WaitingReason.NoSignal, 1, new AppSettings(), false, false);

    [Fact]
    public void VersionUsesTheApplicationAssemblyIncludingItsPrereleaseSuffix()
    {
        var version = typeof(TrayApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
        Assert.NotNull(version);
        Assert.Equal(version.InformationalVersion.Split('+')[0], DiagnosticSnapshot.Version);
        Assert.StartsWith($"AirPodsTray v{DiagnosticSnapshot.Version}{Environment.NewLine}", Capture(Solo).Text);
    }

    [Fact]
    public void PreviewContainsOnlyThePublicFieldsAndLiveBatteryValues()
    {
        var capture = Capture(Solo);
        Assert.Equal(["系統", "藍牙掃描", "耳機", "即時電量", "自動暫停", "無聲串流", "設定位置"],
            capture.Rows.Select(r => r.Label).ToArray());
        Assert.Equal("AirPods Pro 2 (USB-C) · 左耳使用中", capture.Rows[2].Value);
        Assert.Equal("左 80%   右 --   盒 --", capture.Rows[3].Value);
        Assert.Equal(8, capture.Text.Split(Environment.NewLine).Length);
        Assert.DoesNotContain(@"\", capture.Text);
        Assert.DoesNotContain("http", capture.Text);
        Assert.DoesNotContain("40%", capture.Text);
        Assert.DoesNotContain("60%", capture.Text);
        Assert.DoesNotContain(".ini", capture.Text);
        Assert.DoesNotContain(".log", capture.Text);
        Assert.DoesNotContain("0x2024", capture.Text);
        Assert.All(capture.Rows, row => Assert.Contains($"{row.Label}  {row.Value}", capture.Text));
    }

    [Theory]
    [InlineData(WaitingReason.BluetoothUnavailable, "無法使用藍牙")]
    [InlineData(WaitingReason.NoSignal, "沒有收到 AirPods 訊號")]
    [InlineData(WaitingReason.NoPairing, "尚未配對支援的 AirPods")]
    [InlineData(WaitingReason.PairingUnavailable, "無法讀取配對資料")]
    public void ReportExplainsWhyNoBatteryIsVisible(WaitingReason reason, string expected)
    {
        var report = new DiagnosticSnapshot(null, reason, reason == WaitingReason.PairingUnavailable ? null : 0,
            new AppSettings(), false, true);
        Assert.Equal(expected, report.Rows[2].Value);
        Assert.Contains("左 --   右 --   盒 --", report.Text);
        Assert.Contains("個人資料夾", report.Text);
        if (reason == WaitingReason.PairingUnavailable) Assert.DoesNotContain("已配對 0", report.Text);
        if (reason == WaitingReason.BluetoothUnavailable) Assert.DoesNotContain("掃描  執行中", report.Text);
    }

    [Fact]
    public void ChangingSettingsDoesNotChangeAnExistingPreview()
    {
        var settings = new AppSettings { KeepAwake = true };
        var first = new DiagnosticSnapshot(Solo, WaitingReason.NoSignal, 1, settings, false, false);
        settings.AutoPause = false;
        var second = new DiagnosticSnapshot(Solo, WaitingReason.NoSignal, 1, settings, true, false);
        Assert.Contains("自動暫停  已開啟", first.Text);
        Assert.Contains("等待耳機輸出", first.Text);
        Assert.Contains("自動暫停  已關閉", second.Text);
        Assert.Contains("無聲串流  執行中", second.Text);
    }

    [Fact]
    public async Task AboutOnlyCopiesWhatWasPreviewedAndSupportsRetryAndBack()
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                PodsState? current = Solo;
                string? clipboard = null;
                bool busy = true;
                int reads = 0;
                var options = Enum.GetValues<OptionIcon>()
                    .Select(icon => new TrayOption(icon, icon.ToString(), () => false, () => { })).ToArray();
                using var f = new FlyoutForm(options,
                    () => { reads++; return Capture(current); },
                    text => { if (busy) throw new ExternalException(); clipboard = text; })
                    { Opacity = 0 };
                f.Popup(current, false);
                var nav = f.Controls.OfType<NavigationButton>().Single();
                CardAction Button(string text) => f.Controls.OfType<CardAction>().Single(b => b.Text == text);
                var copy = Button("複製診斷資訊");
                var refresh = Button("重新整理");
                var about = Button("關於與診斷");
                var update = Button("檢查更新");
                int updateClicks = 0;
                f.UpdateRequested += () => updateClicks++;
                Assert.False(update.Visible);
                Assert.False(about.Visible);
                Assert.Equal(0, reads);
                nav.PerformClick();
                Assert.True(about.Visible && update.Visible);
                update.PerformClick();
                Assert.Equal(1, updateClicks);
                Assert.Equal(0, reads);
                f.ShowUpdateAction("取消下載");
                foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f })
                {
                    f.Arrange(scale);
                    Assert.True(f.ClientRectangle.Contains(update.Bounds));
                    Assert.True(update.Left >= 160 * scale);
                    Assert.True(update.Right <= about.Left);
                }
                about.PerformClick();
                Assert.False(update.Visible);
                Assert.True(refresh.Visible && copy.Visible);
                Assert.Equal(1, reads);
                Assert.Null(clipboard);
                var expected = Capture(Solo).Text;
                Assert.Equal(expected, f.AccessibleDescription);
                current = null;
                f.SetState(null);
                copy.PerformClick();
                Assert.Null(clipboard);
                Assert.Contains("重試", copy.Text);
                busy = false;
                copy.PerformClick();
                Assert.Equal(expected, clipboard);
                Assert.Equal(1, reads);
                refresh.PerformClick();
                Assert.Equal(2, reads);
                Assert.Equal(expected, clipboard);
                Assert.Equal(Capture(null).Text, f.AccessibleDescription);
                foreach (var light in new[] { true, false })
                foreach (var scale in new[] { 1f, 1.25f, 1.5f, 2f })
                {
                    f.ApplyTheme(light);
                    f.Arrange(scale);
                    Assert.All(f.Controls.Cast<Control>().Where(c => c.Visible),
                        c => Assert.True(f.ClientRectangle.Contains(c.Bounds)));
                    using var bitmap = new Bitmap(f.Width, f.Height);
                    f.DrawToBitmap(bitmap, f.ClientRectangle);
                }
                nav.PerformClick();
                Assert.True(about.Visible);
                Assert.Null(f.AccessibleDescription);
                nav.PerformClick();
                Assert.Equal(FlyoutForm.Describe(null), f.AccessibleName);
                f.Hide();
                f.ShowAbout(null, WaitingReason.NoSignal);
                Assert.True(copy.Visible);
                Assert.Equal(3, reads);
                f.Hide();
                finished.SetResult();
            }
            catch (Exception ex) { finished.TrySetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }
}
