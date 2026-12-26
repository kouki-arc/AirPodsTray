namespace AirPodsTray;

public sealed partial class TrayApp
{
    private readonly ToolStripMenuItem _updateItem = new("檢查更新");
    private DateTime _nextUpdateCheck = DateTime.UtcNow.AddMinutes(1);
    private CancellationTokenSource? _updateCancellation;
    private bool _backgroundCheck, _downloading, _installing;
    private UpdateRelease? _available;

    private void UpdateLabel(string menu, string card)
    {
        _updateItem.Text = menu;
        _flyout.ShowUpdateAction(card);
    }

    private void RequestUpdate()
    {
        if (_exiting) return;
        if (_downloading)
        {
            _updateCancellation?.Cancel();
            return;
        }
        if (_updateCancellation == null) CheckForUpdates(background: false);
    }

    private async void CheckForUpdates(bool background)
    {
        if (_updateCancellation != null || _exiting) return;
        _nextUpdateCheck = DateTime.UtcNow.AddDays(1);
        _backgroundCheck = background;
        using var cancel = _updateCancellation = new CancellationTokenSource();
        using var client = new UpdateClient();
        UpdateLabel("正在檢查更新…", "檢查中");
        try
        {
            var release = await client.CheckAsync(DiagnosticSnapshot.Version, cancel.Token);
            if (_exiting || cancel.IsCancellationRequested) return;
            _available = release;
            if (release == null)
            {
                if (!background) ShowUpdateMessage("沒有可用的更新", $"目前版本為 v{DiagnosticSnapshot.Version}。");
                return;
            }

            if (background)
            {
                _tray.ShowBalloonTip(10000, $"AirPodsTray v{release.Version} 可供更新",
                    "在系統匣圖示按右鍵，選擇更新版本。確認前不會下載或重開。", ToolTipIcon.Info);
                return;
            }

            if (!ConfirmUpdate(release) || _exiting) return;
            if (!string.Equals(Environment.ProcessPath, Path.Combine(AppContext.BaseDirectory, "AirPodsTray.exe"),
                    StringComparison.OrdinalIgnoreCase))
                throw new IOException("請從免安裝版的 AirPodsTray.exe 啟動。");

            _downloading = true;
            UpdateLabel("正在下載更新，點此取消", "取消下載");
            var progress = new Progress<int>(n =>
            {
                if (_exiting || _updateCancellation != cancel || !_downloading) return;
                UpdateLabel(n < 100 ? $"下載更新 {n}%（點此取消）" : "正在驗證更新…", "取消下載");
            });
            using var package = await client.DownloadAsync(release, AppContext.BaseDirectory, progress, cancel.Token);
            if (_exiting || cancel.IsCancellationRequested) return;
            _downloading = false;
            _installing = true;
            UpdateLabel("正在啟動更新…", "安裝中");
            await Task.Run(package.StartInstaller);
            ExitThread();
        }
        catch (Exception ex)
        {
            if (_exiting || cancel.IsCancellationRequested) return;
            if (background)
            {
                _nextUpdateCheck = DateTime.UtcNow.AddHours(3);
                return;
            }
            string reason = ex switch
            {
                InvalidDataException => "無法確認正式版或更新檔不符，請稍後重試。",
                UnauthorizedAccessException or IOException when _downloading =>
                    "請檢查下載是否完整、可用空間和程式資料夾的寫入權限。",
                _ => "無法連線到 GitHub 或請求逾時，請稍後重試。"
            };
            ShowUpdateMessage(_downloading ? "更新未完成，保留原版" : "無法檢查更新", reason);
        }
        finally
        {
            _backgroundCheck = _downloading = _installing = false;
            _updateCancellation = null;
            if (!_exiting)
            {
                if (_available != null) UpdateLabel($"更新至 v{_available.Version}…", "有新版");
                else UpdateLabel("檢查更新", "檢查更新");
            }
        }
    }

    private void ShowUpdateMessage(string title, string message)
    {
        _flyout.Hide();
        MessageBox.Show(message, $"AirPodsTray · {title}", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private bool ConfirmUpdate(UpdateRelease release)
    {
        _flyout.Hide();
        var install = new TaskDialogButton("更新");
        var later = new TaskDialogButton("稍後");
        return TaskDialog.ShowDialog(new TaskDialogPage
        {
            Caption = "AirPodsTray",
            Heading = $"要更新至 v{release.Version} 嗎？",
            Text = $"目前版本為 v{DiagnosticSnapshot.Version}。按下「更新」後會從 GitHub 下載約 " +
                $"{release.Size / 1048576.0:F1} MiB，驗證檔案後安裝並重新啟動 AirPodsTray。現有設定會保留。",
            Buttons = { later, install }, DefaultButton = later, AllowCancel = true,
        }) == install;
    }
}
