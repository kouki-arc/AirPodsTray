using AirPodsTray;
using Xunit;

public class FlyoutTests
{
    private static readonly PodsState Worn = new(0x2024, new(90, false, true), new(80, false, true), 60, true, false, false);

    [Fact]
    public void HeaderDistinguishesOneEarFromCharging()
    {
        var charging = new Pod(10, true, false);
        Assert.Equal("使用中", FlyoutForm.Status(Worn));
        Assert.Equal("左耳使用中", FlyoutForm.Status(Worn with { Right = charging }));
        Assert.Equal("右耳使用中", FlyoutForm.Status(Worn with { Left = charging }));
        Assert.Equal("充電中", FlyoutForm.Status(Worn with { Left = charging, Right = charging }));
        Assert.Equal("盒內", FlyoutForm.Status(Worn with
        {
            Left = new(100, false, false), Right = new(100, false, false), BothInCase = true
        }));
    }

    [Theory]
    [InlineData(null, "使用中")]
    [InlineData(0, "低電量")]
    [InlineData(20, "低電量")]
    [InlineData(30, "使用中")]
    public void LowBatteryRequiresAKnownLevel(int? battery, string expected)
    {
        var state = Worn with { Left = Worn.Left with { Battery = battery } };
        Assert.Equal(expected, FlyoutForm.Status(state));
    }

    [Fact]
    public void TooltipDistinguishesMissingAndEmptyBatteries()
    {
        var state = Worn with { Left = new(0, false, false), Right = new(null, false, false) };
        Assert.Equal("左 0% · 右 -- · 盒 60%⚡", FlyoutForm.Describe(state));
    }

    [Fact]
    public void CachedCaseUsesLocalTimeAndDoesNotShowCharging()
    {
        var time = new DateTime(2026, 9, 10, 9, 5, 0, DateTimeKind.Local);
        var state = Worn with { CachedCaseAt = time.ToUniversalTime() };
        Assert.Equal("左 90% · 右 80% · 盒 60%（上次 09:05）", FlyoutForm.Describe(state));
    }

    [Fact]
    public void SingleEarShowsEachComponentsOwnLocalTimeWithoutStaleWarnings()
    {
        var time = new DateTime(2026, 12, 26, 14, 35, 0, DateTimeKind.Local).ToUniversalTime();
        var single = Worn with
        {
            Left = new(80, false, true),
            Right = new(10, false, false) { CachedAt = time.AddMinutes(2) },
            CachedCaseAt = time,
        };
        Assert.Equal("左 80% · 右 10%（上次 14:37） · 盒 60%（上次 14:35）", FlyoutForm.Describe(single));
        Assert.Equal("左耳使用中", FlyoutForm.Status(single));
        Assert.Equal("右耳使用中", FlyoutForm.Status(single with { Left = single.Right, Right = single.Left }));
    }

    [Theory]
    [InlineData(0x2002, "AirPods", "Classic")]
    [InlineData(0x200F, "AirPods 2", "Classic")]
    [InlineData(0x2013, "AirPods 3", "Third")]
    [InlineData(0x2019, "AirPods 4", "Fourth")]
    [InlineData(0x201B, "AirPods 4 (ANC)", "Fourth")]
    [InlineData(0x200E, "AirPods Pro", "Pro")]
    [InlineData(0x2014, "AirPods Pro 2", "Pods")]
    [InlineData(0x2024, "AirPods Pro 2 (USB-C)", "Pods")]
    [InlineData(0x2027, "AirPods Pro 3", "Pro3")]
    public void EachModelHasThreeEmbeddedTiles(ushort id, string name, string artwork)
    {
        Assert.True(PairedAirPods.IsSupported(id));
        Assert.Equal(name, PairedAirPods.ModelName(id));
        Assert.Equal(artwork, PairedAirPods.Lookup(id)?.Artwork);
        using var stream = typeof(FlyoutForm).Assembly.GetManifestResourceStream($"AirPodsTray.Assets.{artwork}.png");
        Assert.NotNull(stream);
        using var image = Image.FromStream(stream);
        Assert.Equal(new Size(624, 208), image.Size);
    }

    [Theory]
    [InlineData(0x200A)]
    [InlineData(0x201F)]
    [InlineData(0xFFFF)]
    public void MaxAndUnknownDevicesAreNotTreatedAsEarbuds(ushort id)
    {
        Assert.False(PairedAirPods.IsSupported(id));
        Assert.Null(PairedAirPods.Lookup(id));
    }

    [Fact]
    public async Task BothThemesRenderTheEmbeddedArtworkAndKeepTheSettingsInBounds()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ui = new Thread(() =>
        {
            try
            {
                var options = Enum.GetValues<OptionIcon>().Select(icon =>
                    new TrayOption(icon, icon.ToString(), () => false, () => { })).ToArray();
                using var form = new FlyoutForm(options);
                form.SwitchPage(false);
                form.Arrange(1);
                foreach (var reason in Enum.GetValues<WaitingReason>())
                {
                    form.SetState(null, reason);
                    Assert.Equal(FlyoutForm.WaitingText(reason).Title, form.AccessibleName);
                    Assert.False(string.IsNullOrWhiteSpace(FlyoutForm.WaitingText(reason).Hint));
                }
                var frames = new HashSet<string>();
                foreach (ushort id in new ushort[] { 0x200F, 0x2013, 0x2019, 0x200E, 0x2014, 0x2027 })
                {
                    form.SetState(Worn with { Model = id });
                    using var card = new Bitmap(320, 176);
                    form.DrawToBitmap(card, form.ClientRectangle);
                    // 只截左耳圖示，不含名稱或其他文字，避免僅換標題也通過。
                    using var tile = card.Clone(new Rectangle(41, 61, 42, 42), card.PixelFormat);
                    using var bytes = new MemoryStream();
                    tile.Save(bytes, System.Drawing.Imaging.ImageFormat.Png);
                    Assert.True(frames.Add(Convert.ToBase64String(bytes.ToArray())));
                }
                form.SetState(Worn);
                foreach (bool light in new[] { true, false })
                {
                    form.ApplyTheme(light);
                    form.SwitchPage(false);
                    form.Arrange(1);
                    Assert.Equal(new Size(320, 176), form.ClientSize);
                    using var bitmap = new Bitmap(320, 176);
                    form.DrawToBitmap(bitmap, form.ClientRectangle);
                    foreach (int x in new[] { 62, 160, 258 })
                    {
                        // 每格環心均有硬體圖像，環底應有綠色電量弧線。
                        Assert.NotEqual(form.BackColor.ToArgb(), bitmap.GetPixel(x, 82).ToArgb());
                        var arc = bitmap.GetPixel(x, 112);
                        Assert.True(arc.G > arc.R && arc.G > arc.B);
                    }
                    var cached = Worn with
                    {
                        Right = new(100, false, false) { CachedAt = DateTime.UtcNow },
                        CachedCaseAt = DateTime.UtcNow,
                    };
                    form.SetState(cached);
                    form.DrawToBitmap(bitmap, form.ClientRectangle);
                    foreach (int x in new[] { 160, 258 })
                    {
                        // 虛線環最上方是缺口，右側 90 度是灰色的實心段。
                        Assert.Equal(form.BackColor.ToArgb(), bitmap.GetPixel(x, 52).ToArgb());
                        Assert.Equal(form.Colors.Muted.ToArgb(), bitmap.GetPixel(x + 30, 82).ToArgb());
                    }
                    Assert.Equal(FlyoutForm.Describe(cached), form.AccessibleName);
                    form.SetState(Worn);
                    form.SwitchPage(true);
                    foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f })
                    {
                        form.Arrange(scale);
                        Assert.All(form.Controls.Cast<Control>(), c => Assert.True(form.ClientRectangle.Contains(c.Bounds)));
                    }
                }
                done.SetResult();
            }
            catch (Exception ex) { done.TrySetException(ex); }
        }) { IsBackground = true };
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }
}
