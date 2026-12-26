using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace AirPodsTray;

public enum WaitingReason { NoSignal, NoPairing, BluetoothUnavailable, PairingUnavailable }

/// <summary>
/// 重複使用同一張小卡，切換電量、設定與診斷。
/// </summary>
public sealed class FlyoutForm : Form
{
    private const int CornerDiameter = 42;
    private enum Page { Battery, Settings, About }
    private readonly NavigationButton _nav = new();
    private readonly CardAction _update = new("檢查更新");
    internal event Action? UpdateRequested;
    internal void ShowUpdateAction(string label) => _update.Text = label;
    private readonly CardAction _about = new("關於與診斷");
    private readonly CardAction _refresh = new("重新整理");
    private readonly CardAction _copy = new("複製診斷資訊", primary: true);
    private readonly Func<DiagnosticSnapshot> _capture;
    private readonly Action<string> _copyText;
    private DiagnosticSnapshot? _snapshot;
    private readonly List<OptionRow> _rows = [];
    private readonly ToolTip _tips = new();
    private Bitmap? _art;
    private string? _artName;
    private WaitingReason _waiting;
    private bool _activate;
    private PodsState? _state;
    private Page _page;
    internal CardColors Colors { get; private set; } = CardColors.Light;
    internal event Action? SettingsOpened;

    internal FlyoutForm(IReadOnlyList<TrayOption> options, Func<DiagnosticSnapshot>? capture = null,
        Action<string>? copyText = null)
    {
        _capture = capture ?? (() => new DiagnosticSnapshot(_state, _waiting, null, new AppSettings(), false, false));
        _copyText = copyText ?? Clipboard.SetText;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        StartPosition = FormStartPosition.Manual;
        Text = "AirPods 電量";
        _nav.Click += (_, _) => SwitchPage(_page != Page.Settings);
        _update.Click += (_, _) => UpdateRequested?.Invoke();
        _about.Click += (_, _) => Navigate(Page.About);
        _refresh.Click += (_, _) => RefreshSnapshot();
        _copy.Click += (_, _) => CopySnapshot();
        Controls.Add(_nav);
        foreach (var option in options)
        {
            var row = new OptionRow(option) { Visible = false };
            if (option.Hint.Length > 0) _tips.SetToolTip(row, option.Hint);
            _rows.Add(row);
            Controls.Add(row);
        }
        Controls.AddRange([_about, _refresh, _copy, _update]);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _art?.Dispose();
            _tips.Dispose();
        }
        base.Dispose(disposing);
    }

    public void Popup(PodsState? state, bool activate, WaitingReason waiting = WaitingReason.NoSignal)
    {
        _activate = activate;
        ApplyTheme(Theme.AppsAreLight);
        SetState(state, waiting);
        SwitchPage(false);
        Show();
        if (activate) Activate();
    }

    internal void ShowAbout(PodsState? state, WaitingReason waiting)
    {
        _activate = true;
        ApplyTheme(Theme.AppsAreLight);
        SetState(state, waiting);
        Navigate(Page.About);
        Show();
        Activate();
    }

    protected override bool ShowWithoutActivation => !_activate;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x80; // WS_EX_TOOLWINDOW：不出現在 Alt+Tab
            p.ExStyle |= 0x08; // WS_EX_TOPMOST：用 TopMost 屬性的話，自動跳出時會搶走鍵盤焦點
            return p;
        }
    }

    public void SetState(PodsState? state, WaitingReason waiting = WaitingReason.NoSignal)
    {
        if (_state == state && _waiting == waiting && AccessibleName != null) return;
        var art = state == null ? null : PairedAirPods.Lookup(state.Model)?.Artwork;
        if (art != _artName)
        {
            var next = art == null ? null : LoadArtwork(art);
            _art?.Dispose();
            _art = next;
            _artName = art;
        }
        _state = state;
        _waiting = waiting;
        if (_page == Page.Battery) AccessibleName = Describe(state, waiting);
        Invalidate();
    }

    private static Bitmap LoadArtwork(string name)
    {
        using var stream = typeof(FlyoutForm).Assembly.GetManifestResourceStream($"AirPodsTray.Assets.{name}.png")
            ?? throw new InvalidOperationException($"找不到電量圖示 {name}");
        using var image = Image.FromStream(stream);
        return new Bitmap(image);
    }

    internal static (string Title, string Hint) WaitingText(WaitingReason reason) => reason switch
    {
        WaitingReason.NoPairing => ("尚未配對支援的 AirPods", "請先在 Windows 藍牙設定中配對耳機"),
        WaitingReason.PairingUnavailable => ("無法讀取配對資料", "請確認 Windows 存取權限，稍後會自動重試"),
        WaitingReason.BluetoothUnavailable => ("無法使用藍牙", "請確認藍牙已開啟，並允許裝置掃描"),
        _ => ("沒有收到 AirPods 訊號", "打開充電盒或戴上耳機後會自動更新"),
    };

    public static string Describe(PodsState? s, WaitingReason waiting = WaitingReason.NoSignal)
    {
        if (s == null) return WaitingText(waiting).Title;
        var left = Reading(s.Left.Battery, s.Left.Charging, s.Left.CachedAt);
        var right = Reading(s.Right.Battery, s.Right.Charging, s.Right.CachedAt);
        var box = Reading(s.CaseBattery, s.CaseCharging, s.CachedCaseAt);
        return $"左 {left} · 右 {right} · 盒 {box}";

        static string Reading(int? value, bool charging, DateTime? cachedAt) =>
            Percent(value) + (cachedAt is { } at ? $"（{LastSeen(at)}）" : charging ? "⚡" : "");
    }

    private static string Percent(int? battery) => battery is { } b ? $"{b}%" : "--";
    private static string LastSeen(DateTime at) => $"上次 {at.ToLocalTime():HH:mm}";

    internal void ApplyTheme(bool light)
    {
        Colors = light ? CardColors.Light : CardColors.Dark;
        BackColor = Colors.Surface;
        Invalidate(true);
    }

    internal void SwitchPage(bool settings) => Navigate(settings ? Page.Settings : Page.Battery);

    private void Navigate(Page page)
    {
        if (page != Page.Battery)
        {
            SettingsOpened?.Invoke();
            Activate();
        }
        _page = page;
        _nav.SetPage(page switch { Page.About => "設定", Page.Settings => "電量", _ => null });
        var settings = page == Page.Settings;
        _snapshot = null;
        AccessibleDescription = null;
        if (page == Page.About) RefreshSnapshot();
        else AccessibleName = settings ? "AirPodsTray 設定" : Describe(_state, _waiting);
        _update.Visible = _about.Visible = settings;
        _refresh.Visible = _copy.Visible = page == Page.About;
        foreach (var row in _rows)
        {
            if (settings) row.RefreshValue();
            row.Visible = settings;
        }
        // 確認建立視窗後再讀 DPI，切換頁面時始終貼齊右下角。
        _ = Handle;
        Arrange(DeviceDpi / 96f);
    }

    private void RefreshSnapshot()
    {
        _snapshot = _capture();
        AccessibleName = "關於與診斷";
        AccessibleDescription = _snapshot.Text;
        _copy.Text = "複製診斷資訊";
        Invalidate();
    }

    private void CopySnapshot()
    {
        if (_snapshot == null) return;
        try
        {
            // 明確按下複製才使用剪貼簿，內容就是目前預覽，不重新查詢狀態。
            _copyText(_snapshot.Text);
            _copy.Text = "已複製診斷資訊";
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or ThreadStateException)
        {
            _copy.Text = "無法複製，點此重試";
        }
    }

    internal void Arrange(float scale)
    {
        int Px(int n) => (int)Math.Round(n * scale);
        SuspendLayout();
        int height = _page switch { Page.About => 358, Page.Settings => 50 + _rows.Count * 32, _ => 176 };
        ClientSize = new Size(Px(320), Px(height));
        bool back = _page != Page.Battery;
        _nav.SetBounds(Px(back ? 11 : 276), Px(back ? 8 : 10), Px(30), Px(30));
        _update.SetBounds(Px(162), Px(7), Px(62), Px(28));
        _about.SetBounds(Px(224), Px(7), Px(84), Px(28));
        _refresh.SetBounds(Px(236), Px(72), Px(74), Px(28));
        _copy.SetBounds(Px(16), Px(_page == Page.About ? 288 : 0), Px(288), Px(36));
        for (var i = 0; i < _rows.Count; i++)
            _rows[i].SetBounds(Px(6), Px(44 + i * 32), Px(308), Px(32));

        using var outline = new GraphicsPath();
        outline.AddRoundedRectangle(ClientRectangle, new Size(Px(CornerDiameter), Px(CornerDiameter)));
        Region = new Region(outline);
        var area = (Screen.PrimaryScreen ?? Screen.AllScreens[0]).WorkingArea;
        var margin = Px(12);
        Location = new Point(area.Right - Width - margin, area.Bottom - Height - margin);
        ResumeLayout();
        Invalidate(true);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        Hide();
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        if (_page == Page.Battery) Hide();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.CloseReason != CloseReason.UserClosing) return;
        e.Cancel = true; // Alt+F4 只收起，不銷毀
        Hide();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != Keys.Escape) return base.ProcessCmdKey(ref msg, keyData);
        if (_page == Page.About) SwitchPage(true);
        else if (_page == Page.Settings) SwitchPage(false);
        else Hide();
        return true;
    }

    internal static string Status(PodsState state)
    {
        if (TrayApp.IsLow(state.Left) || TrayApp.IsLow(state.Right)) return "低電量";
        if (state.InEarCount == 2) return "使用中";
        if (state.Left.InEar) return "左耳使用中";
        if (state.Right.InEar) return "右耳使用中";
        if (state.Left.Charging || state.Right.Charging) return "充電中";
        return state.BothInCase ? "盒內" : "未配戴";
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float scale = ClientSize.Width / 320f;
        g.ScaleTransform(scale, scale);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var line = new Pen(Colors.Border, 1 / scale);
        g.DrawRoundedRectangle(line, new RectangleF(.5f, .5f, 319, ClientSize.Height / scale - 1), new SizeF(CornerDiameter, CornerDiameter));
        using var ink = new SolidBrush(Colors.Ink);
        using var muted = new SolidBrush(Colors.Muted);
        using var good = new SolidBrush(Colors.Good);
        using var low = new SolidBrush(Colors.Low);
        using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var smallFont = new Font("Microsoft JhengHei UI", 12, GraphicsUnit.Pixel);
        if (_page != Page.Battery)
        {
            using var heading = new Font("Microsoft JhengHei UI", 13, FontStyle.Bold, GraphicsUnit.Pixel);
            g.DrawString(_page == Page.Settings ? "AirPodsTray 設定" : "關於 AirPodsTray", heading, ink, 46, 13);
            g.DrawLine(line, 10, 40, 310, 40);
            if (_snapshot != null)
            {
                using var right = new StringFormat
                {
                    Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center,
                    FormatFlags = StringFormatFlags.NoWrap,
                };
                g.DrawString($"v{DiagnosticSnapshot.Version}", smallFont, muted, new RectangleF(165, 9, 137, 26), right);
                g.DrawString("點一下系統匣圖示看電量，按右鍵開啟選單。", smallFont, muted, 16, 51);
                g.DrawString("診斷資訊", heading, ink, 16, 77);
                using var surface = new SolidBrush(Colors.Hover);
                g.FillRoundedRectangle(surface, new Rectangle(16, 103, 288, 173), new Size(22, 22));
                var y = 109;
                foreach (var (label, value) in _snapshot.Rows)
                {
                    g.DrawString(label, smallFont, muted, 26, y + 3);
                    float start = 34 + g.MeasureString(label, smallFont).Width;
                    g.DrawString(value, smallFont, ink, new RectangleF(start, y, 294 - start, 23), right);
                    y += 23;
                }
                g.DrawString("只複製版本與上方診斷資訊，不會自動上傳。", smallFont, muted,
                    new RectangleF(5, 328, 310, 22), center);
            }
            return;
        }

        using var title = new Font("Segoe UI", 16, FontStyle.Bold, GraphicsUnit.Pixel);
        if (_state is not { } s)
        {
            g.DrawString("AirPods", title, ink, 16, 13);
            using var headline = new Font("Microsoft JhengHei UI", 14, FontStyle.Bold, GraphicsUnit.Pixel);
            var message = WaitingText(_waiting);
            g.DrawString(message.Title, headline, ink, new RectangleF(0, 70, 320, 26), center);
            g.DrawString(message.Hint, smallFont, muted, new RectangleF(0, 99, 320, 22), center);
            return;
        }

        var model = PairedAirPods.Lookup(s.Model);
        g.DrawString(model?.ShortName ?? model?.Name ?? "AirPods", title, ink, 16, 13);
        var status = Status(s);
        var statusX = 271 - g.MeasureString(status, smallFont).Width;
        g.DrawString(status, smallFont, status == "低電量" ? low : muted, statusX, 16);
        if (s.InEarCount > 0 && status != "低電量")
        {
            ReadOnlySpan<int> heights = [3, 8, 13, 7, 4];
            for (var i = 0; i < heights.Length; i++)
                g.FillRectangle(good, statusX - 17 + i * 3, 25 - heights[i] / 2f, 1.6f, heights[i]);
        }

        using var number = new Font("Segoe UI Semibold", 17, GraphicsUnit.Pixel);
        using var track = new Pen(Colors.Track, 5.3f);
        bool hasHistory = s.Left.CachedAt != null || s.Right.CachedAt != null || s.CachedCaseAt != null;
        int offset = hasHistory ? -4 : 0;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        DrawGauge(0, "左耳", s.Left.Battery, s.Left.Charging, s.Left.CachedAt);
        DrawGauge(1, "右耳", s.Right.Battery, s.Right.Charging, s.Right.CachedAt);
        DrawGauge(2, "充電盒", s.CaseBattery, s.CaseCharging, s.CachedCaseAt);

        void DrawGauge(int index, string label, int? battery, bool charging, DateTime? cachedAt)
        {
            float x = 62 + index * 98;
            bool stale = cachedAt != null;
            bool warn = !charging && battery <= TrayApp.LowBattery;
            var circle = new RectangleF(x - 30.5f, 51.5f, 61, 61);
            if (stale)
            {
                // 每段代表 10%。零電量與滿電也能從斷開的環看出是上次讀值。
                using var segment = new Pen(Colors.Muted, 3.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                for (int i = 0; i < 10; i++)
                {
                    segment.Color = i * 10 < battery ? Colors.Muted : Colors.Track;
                    g.DrawArc(segment, circle, -83 + 36 * i, 22);
                }
            }
            else
            {
                g.DrawEllipse(track, circle);
                if (battery is > 0 and var level)
                {
                    using var arc = new Pen(warn ? low : good, 5.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                    if (level == 100) g.DrawEllipse(arc, circle);
                    else g.DrawArc(arc, circle, -90, level * 3.6f);
                }
            }

            // 圖集依左、右、盒排列，每格 52 邏輯像素，內含透明陰影。
            if (_art != null)
            {
                int tile = _art.Height;
                g.DrawImage(_art, new RectangleF(x - 26, 56, 52, 52), new RectangleF(index * tile, 0, tile, tile), GraphicsUnit.Pixel);
            }
            g.DrawString(label, smallFont, muted, new RectangleF(x - 48, 120 + offset, 96, 18), center);
            var text = Percent(battery);
            g.DrawString(text, number, stale ? muted : warn ? low : ink, new RectangleF(x - 48, 136 + offset, 96, 26), center);
            if (cachedAt is { } at)
            {
                using var time = new Font("Microsoft JhengHei UI", 11, GraphicsUnit.Pixel);
                g.DrawString(LastSeen(at), time, muted, new RectangleF(x - 48, 154, 96, 17), center);
                return;
            }
            if (!charging) return;
            float bx = x + g.MeasureString(text, number, PointF.Empty, StringFormat.GenericTypographic).Width / 2 + 3;
            g.FillPolygon(good, new PointF[]
            {
                new(bx + 5, 142 + offset), new(bx, 150 + offset), new(bx + 3.5f, 150 + offset), new(bx + 3, 156 + offset),
                new(bx + 9, 147 + offset), new(bx + 5.5f, 147 + offset), new(bx + 7, 142 + offset)
            });
        }
    }
}
