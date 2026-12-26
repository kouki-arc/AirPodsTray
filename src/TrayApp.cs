using Microsoft.Win32;
using Windows.Media.Devices;

namespace AirPodsTray;

public sealed partial class TrayApp : ApplicationContext
{
    internal const int LowBattery = 20;
    private const int TicksPerMinute = 12; // 每 5 秒一次

    private readonly SynchronizationContext _ui;
    private readonly SettingsStore _settingsStore = new();
    private readonly AppSettings _settings;
    private readonly PodsTracker _tracker = new();
    private readonly AdvertisementScanner _scanner;
    private readonly SystemMedia _media;
    private readonly EarPlayback _playback;
    private readonly KeepAwake _keepAwake;
    private readonly NotifyIcon _tray = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 5000 };
    private readonly System.Windows.Forms.Timer _popupTimer = new() { Interval = 5000 };
    private readonly ToolStripMenuItem _statusItem = new() { Enabled = false };

    private Dictionary<ushort, HashSet<string>> _paired = [];
    private bool _pairingUnavailable;
    private int _scanVersion;
    private bool _suspended, _exiting, _outputEvents;
    private readonly FlyoutForm _flyout;
    private DateTime _flyoutHiddenAt;
    private int _ticks;
    private (int? Battery, bool Light, int Size)? _drawnIcon;
    private bool _leftAlerted, _rightAlerted;

    public TrayApp()
    {
        _settings = _settingsStore.Load();
        _ui = SynchronizationContext.Current ?? throw new InvalidOperationException("需要 UI 執行緒");
        _media = new SystemMedia(MatchesTrackedModel);
        _keepAwake = new KeepAwake(_media, new SilentStream(MatchesTrackedModel));
        _playback = new EarPlayback(_media);
        _scanner = new AdvertisementScanner(CreateSource);

        _tracker.Changed += OnStateChanged;
        _tracker.LidOpened += () => { if (_settings.PopupOnLidOpen) ShowFlyout(activate: false); };
        _tracker.InEarChanged += OnInEarChanged;

        var options = CreateOptions();
        _flyout = new FlyoutForm(options, CaptureDiagnostics);
        _flyout.UpdateRequested += () => RequestUpdate();
        _flyout.SettingsOpened += () => _popupTimer.Stop();
        _tray.ContextMenuStrip = BuildMenu(options);
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ToggleFlyout(); };
        _timer.Tick += (_, _) => OnTimer();
        _popupTimer.Tick += (_, _) => _flyout.Hide();
        _flyout.VisibleChanged += (_, _) =>
        {
            if (_flyout.Visible) return;
            _popupTimer.Stop();
            _flyoutHiddenAt = DateTime.UtcNow;
        };
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        try
        {
            MediaDevice.DefaultAudioRenderDeviceChanged += OnRenderDeviceChanged;
            _outputEvents = true;
        }
        catch (Exception ex) { Log.Error("監聽輸出裝置變更", ex); } // 仍保留原有的定期檢查
        AutoStart.RepairIfMoved();

        OnTimer();
        _tray.Visible = true;
        _timer.Start();
        if (_settingsStore.TryShowWelcome(AutoStart.Enabled))
            _tray.ShowBalloonTip(8000, "AirPodsTray 已在系統匣執行",
                "點一下圖示查看電量，按右鍵開啟選單。找不到圖示時，請展開工作列的隱藏圖示。", ToolTipIcon.Info);
    }

    private DiagnosticSnapshot CaptureDiagnostics() => new(_tracker.State, Waiting,
        _pairingUnavailable ? null : _tracker.Models.Count, _settings, _keepAwake.Running,
        _settingsStore.UsesPersonalFolder);

    private bool MatchesTrackedModel(string name) =>
        _tracker.State is { } s && PairedAirPods.MatchesOutput(_paired, s.Model, name);

    private void OnTimer()
    {
        if (_suspended || _exiting) return;
        // 每分鐘重讀一次配對資料，新配對的耳機不必重開程式。
        var everyMinute = _ticks++ % TicksPerMinute == 0;
        if (everyMinute)
        {
            LoadPairedDevices();
            if (_settings.CheckForUpdates && DateTime.UtcNow >= _nextUpdateCheck) CheckForUpdates(background: true);
        }
        UpdateScanner();
        _tracker.Tick(DateTime.UtcNow);
        _playback.Tick(DateTime.UtcNow);
        RefreshTray();
        UpdateKeepAwake();

        // 每個藍牙事件都帶著系統端的物件，要等 .NET 回收才會釋放；
        // 這支程式配置量太小，不主動回收就會慢慢累積。
        if (everyMinute) GC.Collect();
    }

    private void LoadPairedDevices()
    {
        var previous = _paired;
        try
        {
            _paired = PairedAirPods.Read();
            _pairingUnavailable = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // 無法確認配對時也要停止先前的自動控制，下一輪重新讀取。
            Log.Error("讀取配對資料", ex);
            _pairingUnavailable = true;
            _paired = [];
        }
        _tracker.Models.Clear();
        // 保留完整名稱清單來排除同名輸出，僅追蹤支援左右耳封包格式的機型。
        _tracker.Models.UnionWith(_paired.Keys.Where(PairedAirPods.IsSupported));
        // 同型號還有另一副時，若移除了其中一副也應重新判斷配戴狀態。
        if (_tracker.State is { } s && (!_paired.TryGetValue(s.Model, out var names) ||
            !previous[s.Model].IsSubsetOf(names))) _tracker.Reset();
    }

    private IAdvertisementSource CreateSource()
    {
        var version = ++_scanVersion;
        // 廣播在背景執行緒抵達，切回 UI 後丟棄已停止掃描器的排隊封包。
        return new BluetoothAdvertisementSource((state, rssi, sender) => _ui.Post(_ =>
        {
            if (!_suspended && !_exiting && version == _scanVersion && !_scanner.Unavailable)
                _tracker.Feed(state, rssi, DateTime.UtcNow, sender);
        }, null));
    }

    private void UpdateScanner(bool restart = false)
    {
        var version = _scanVersion;
        if (restart) _scanner.Restart(DateTime.UtcNow);
        else _scanner.EnsureRunning(DateTime.UtcNow);
        if (_scanner.Unavailable || version != _scanVersion) _tracker.Reset();
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode is not (PowerModes.Suspend or PowerModes.Resume)) return;
        _ui.Post(_ =>
        {
            if (_exiting) return;
            _suspended = e.Mode == PowerModes.Suspend;
            _keepAwake.SetSuspended(_suspended);
            _tracker.Reset();
            if (_suspended) return;
            UpdateScanner(restart: true);
            RefreshTray();
        }, null);
    }

    private void OnRenderDeviceChanged(object sender, DefaultAudioRenderDeviceChangedEventArgs args)
    {
        if (args.Role == AudioDeviceRole.Default)
            _ui.Post(_ => { if (!_exiting && !_suspended) UpdateKeepAwake(); }, null);
    }

    private void OnStateChanged()
    {
        if (_tracker.State == null)
        {
            _playback.Reset();
            _keepAwake.Reset();
            _leftAlerted = _rightAlerted = false;
        }
        RefreshTray();
        CheckLowBattery();
    }

    private async void OnInEarChanged(int before, int after)
    {
        UpdateKeepAwake();
        if (!_settings.AutoPause) return;
        // 媒體程式可能剛好關閉，失敗就略過這一次。
        try { await _playback.OnInEarChangedAsync(before, after, DateTime.UtcNow); }
        catch (Exception ex) { Log.Error("自動暫停", ex); }
    }

    // 只在戴著耳機、且聲音真的送往 AirPods 時維持串流；
    // 否則 Windows 會因為「正在播放音訊」而不自動睡眠。
    private async void UpdateKeepAwake()
    {
        try { await _keepAwake.UpdateAsync(_settings.KeepAwake, _tracker.WornCount > 0); }
        catch (Exception ex) { Log.Error("防止喚醒延遲", ex); }
    }

    /// <summary>圖示只計入即時電量，優先取未充電耳機中較低的讀值。</summary>
    public static int? IconBattery(PodsState? s)
    {
        if (s == null) return null;
        Pod[] pods = [s.Left, s.Right];
        return pods.Where(p => !p.Charging).Min(p => p.LiveBattery) ?? pods.Min(p => p.LiveBattery);
    }

    private WaitingReason Waiting => _scanner.Unavailable ? WaitingReason.BluetoothUnavailable
        : _pairingUnavailable ? WaitingReason.PairingUnavailable
        : _tracker.Models.Count == 0 ? WaitingReason.NoPairing : WaitingReason.NoSignal;

    private void RefreshTray()
    {
        var text = FlyoutForm.Describe(_tracker.State, Waiting);
        if (_tray.Text != text) _tray.Text = _statusItem.Text = text;
        if (_flyout.Visible) _flyout.SetState(_tracker.State, Waiting);

        var wanted = (IconBattery(_tracker.State), Theme.TaskbarIsLight, SystemInformation.SmallIconSize.Width);
        if (_drawnIcon == wanted) return;
        using var bitmap = TrayIconRenderer.Draw(wanted.Item1, wanted.Item2, wanted.Item3);
        TrayIconRenderer.Apply(_tray, bitmap);
        _drawnIcon = wanted;
    }

    internal static bool IsLow(Pod pod) => !pod.Charging && pod.LiveBattery <= LowBattery;

    internal static bool UpdateLowAlert(Pod pod, ref bool alerted)
    {
        // 電量偶爾缺一包時不通知，也不讓相同的低電量在恢復後重複通知。
        if (pod.CachedAt != null) return false;
        var wasAlerted = alerted;
        alerted = IsLow(pod);
        return alerted && !wasAlerted;
    }

    private void CheckLowBattery()
    {
        if (_tracker.State is not { } s) return;
        var left = UpdateLowAlert(s.Left, ref _leftAlerted);
        var right = UpdateLowAlert(s.Right, ref _rightAlerted);
        if ((left || right) && _settings.LowBatteryAlert)
            _tray.ShowBalloonTip(5000, "AirPods 電量不足", FlyoutForm.Describe(s), ToolTipIcon.Warning);
    }

    /// <summary>使用者正在看，藍牙又不可用時，不等間隔直接再試一次。</summary>
    private void RetryIfUnavailable()
    {
        if (!_scanner.Unavailable && _tracker.Models.Count != 0) return;
        if (_tracker.Models.Count == 0) LoadPairedDevices();
        if (_scanner.Unavailable) UpdateScanner(restart: true);
        RefreshTray();
    }

    private void ToggleFlyout()
    {
        RetryIfUnavailable();
        // 點圖示時小卡會先因失去焦點而收起，避免馬上又被打開。
        if (_flyout.Visible) _flyout.Hide();
        else if (DateTime.UtcNow - _flyoutHiddenAt > TimeSpan.FromMilliseconds(300)) ShowFlyout(activate: true);
    }

    /// <summary>程式執行中又被點開時顯示小卡。可從任何執行緒呼叫。</summary>
    public void RequestFlyout() => _ui.Post(_ =>
    {
        RetryIfUnavailable();
        // 開始功能表關閉時會搶走焦點，所以不靠焦點，固定顯示幾秒；已經開著就重新計時。
        _flyout.Hide();
        ShowFlyout(activate: false);
    }, null);

    private void ShowFlyout(bool activate)
    {
        if (_flyout.Visible) return;
        _flyout.Popup(_tracker.State, activate, Waiting);
        // 沒拿到焦點就不會有「失去焦點」可以觸發收起，改用計時。
        if (Form.ActiveForm != _flyout) _popupTimer.Start();
    }

    // 小卡和右鍵選單共用同一組操作，包括關閉時取消待續播、立即停止靜音串流。
    private TrayOption[] CreateOptions() =>
    [
        Option(OptionIcon.Pause, "拿下耳機自動暫停", () => _settings.AutoPause, v =>
        {
            _settings.AutoPause = v;
            if (!v) _playback.Reset();
        }),
        Option(OptionIcon.Case, "打開充電盒時顯示電量", () => _settings.PopupOnLidOpen, v => _settings.PopupOnLidOpen = v),
        Option(OptionIcon.Bell, "低電量通知", () => _settings.LowBatteryAlert, v => _settings.LowBatteryAlert = v),
        Option(OptionIcon.Sound, "防止喚醒延遲", () => _settings.KeepAwake, v =>
        {
            _settings.KeepAwake = v;
            UpdateKeepAwake();
        }, "戴著耳機時持續播放無聲音訊。播放期間電腦不會自動睡眠，耳機也會稍微耗電。"),
        Option(OptionIcon.Updates, "自動檢查更新", () => _settings.CheckForUpdates, enabled =>
        {
            _settings.CheckForUpdates = enabled;
            if (enabled) _nextUpdateCheck = DateTime.UtcNow;
            else if (_backgroundCheck) _updateCancellation?.Cancel();
        }, "啟動約一分鐘後向 GitHub 查詢正式版，之後每天檢查。按下更新才會下載。"),
        new(OptionIcon.Power, "開機自動啟動", () => AutoStart.Enabled, () =>
        {
            try { AutoStart.Enabled = !AutoStart.Enabled; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                _tray.ShowBalloonTip(5000, "無法變更開機設定", ex.Message, ToolTipIcon.Warning);
            }
        })
    ];

    private ContextMenuStrip BuildMenu(TrayOption[] options)
    {
        var menu = new ContextMenuStrip();
        menu.Opening += (_, _) => RetryIfUnavailable();
        menu.Items.Add(_statusItem);
        menu.Items.Add(new ToolStripSeparator());
        foreach (var option in options)
        {
            var item = new ToolStripMenuItem(option.Label) { ToolTipText = option.Hint };
            item.Click += (_, _) => option.Toggle();
            menu.Opening += (_, _) =>
            {
                item.Checked = option.Read();
                if (option.Icon == OptionIcon.Sound)
                    item.Text = option.Label + (!item.Checked ? "" : _keepAwake.Running ? " － 執行中" : " － 等待戴上耳機");
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new ToolStripSeparator());
        _updateItem.Click += (_, _) => _ui.Post(_ => RequestUpdate(), null);
        menu.Items.Add(_updateItem);
        menu.Items.Add("關於與診斷", null, (_, _) => _ui.Post(_ =>
        {
            if (!_exiting) _flyout.ShowAbout(_tracker.State, Waiting);
        }, null));
        var quit = menu.Items.Add("結束", null, (_, _) => ExitThread());
        menu.Opening += (_, _) => quit.Enabled = !_installing;
        return menu;
    }

    private TrayOption Option(OptionIcon icon, string text, Func<bool> get, Action<bool> set, string hint = "") =>
        new(icon, text, get, () =>
        {
            set(!get());
            try
            {
                if (_settingsStore.Save(_settings))
                    _tray.ShowBalloonTip(5000, "已儲存至個人資料夾",
                        "程式資料夾無法寫入，這份設定會在下次啟動時自動載入。", ToolTipIcon.Info);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _tray.ShowBalloonTip(5000, "設定無法儲存", "變更只在本次執行期間生效。" + ex.Message, ToolTipIcon.Warning);
            }
        }, hint);

    protected override void ExitThreadCore()
    {
        _exiting = true;
        _updateCancellation?.Cancel();
        _scanVersion++;
        _playback.Reset();
        _keepAwake.Dispose();
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        if (_outputEvents)
        {
            try { MediaDevice.DefaultAudioRenderDeviceChanged -= OnRenderDeviceChanged; }
            catch (Exception ex) { Log.Error("取消監聽輸出裝置變更", ex); }
        }
        _timer.Dispose();
        _popupTimer.Dispose();
        _scanner.Dispose();
        _flyout.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        base.ExitThreadCore();
    }
}
