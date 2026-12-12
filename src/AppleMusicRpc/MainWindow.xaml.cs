using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AppleMusicRpc.Core;
using AppleMusicRpc.Services;
using AppleMusicRpc.Controls;
using ComboBoxItem = System.Windows.Controls.ComboBoxItem;
using Brush = System.Windows.Media.Brush;
using Forms = System.Windows.Forms;

namespace AppleMusicRpc;

public partial class MainWindow : Window
{
    private AppSettings settings = SettingsStore.Load();
    private readonly MediaService media = new();
    private readonly DiscordRpcClient rpc = new();
    private readonly CatalogService catalog = new();
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? catalogRequest;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Forms.NotifyIcon? tray;
    private TrackInfo? track;
    private TrackInfo? lastSentTrack;
    private CatalogMatch? match;
    private bool appearanceReady;
    private string? catalogKey;
    private DateTimeOffset nextCatalogAttempt;
    private string? sentSignature;
    private DateTimeOffset lastSent;
    private DateTimeOffset nextConnect;
    private bool enabled;
    private bool busy;
    private bool exiting;
    private bool published;
    private bool hasSent;
    private readonly SemaphoreSlim connectionCommand = new(1, 1);
    private string? error;
    private string? loggedError;

    public MainWindow()
    {
        InitializeComponent();
        CreditsVersionText.Text = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "";
        ShowArtworkCheck.IsChecked = settings.ShowArtwork;
        ShowTimeCheck.IsChecked = settings.ShowTime;
        ShowButtonCheck.IsChecked = settings.ShowButton;
        HidePausedCheck.IsChecked = settings.HideWhenPaused;
        HideSingleAlbumCheck.IsChecked = settings.HideSingleAlbum;
        AutoConnectCheck.IsChecked = settings.AutoConnect;
        CloseToTrayCheck.IsChecked = settings.CloseToTray;
        StartupCheck.IsChecked = settings.RunAtStartup;
        LoadAppearance();
        Navigate("appearance");
        enabled = !App.IsSmokeTest && settings.AutoConnect;
        AppLog.Message += OnLog;
        timer.Tick += async (_, _) => await TickAsync();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (!App.IsSmokeTest) CreateTray();
        AppLog.Write("Application started. Waiting for the Apple Music media session.");
        timer.Start();
        await TickAsync();
    }

    private void CreateTray()
    {
        using var iconStream = System.Windows.Application.GetResourceStream(new Uri("/Assets/app.ico", UriKind.Relative))!.Stream;
        using var appIcon = new System.Drawing.Icon(iconStream);
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Apple Music RPC", null, (_, _) => Dispatcher.Invoke(RestoreWindow));
        menu.Items.Add("Pause / resume broadcasting", null, (_, _) => Dispatcher.InvokeAsync(async () => await ToggleConnectionAsync()));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Dispatcher.InvokeAsync(async () => await ExitAsync()));
        tray = new Forms.NotifyIcon
        {
            Icon = (System.Drawing.Icon)appIcon.Clone(),
            Text = "Apple Music RPC",
            ContextMenuStrip = menu,
            Visible = true
        };
        tray.DoubleClick += (_, _) => Dispatcher.Invoke(RestoreWindow);
    }

    private async Task TickAsync()
    {
        if (busy || exiting) return;
        busy = true;
        try
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                track = await media.ReadAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                track = null;
                SetError("Could not read Apple Music: " + ex.Message);
            }
            if (exiting) return;
            RefreshCatalog();
            RenderMediaStatus();
            if (enabled && !rpc.IsConnected && DateTimeOffset.UtcNow >= nextConnect)
            {
                nextConnect = DateTimeOffset.UtcNow.AddSeconds(10);
                try
                {
                    await rpc.ConnectAsync(settings.ApplicationId, lifetime.Token);
                    hasSent = false;
                    error = null;
                    loggedError = null;
                }
                catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException)
                {
                    if (!exiting) SetError(ex.Message);
                }
            }
            if (enabled && rpc.IsConnected)
            {
                var now = DateTimeOffset.UtcNow;
                var activity = PresenceBuilder.Build(track, settings, match, now);
                // Timestamps change slightly each poll. Update for actual seeks, track changes and every 20 s.
                var signature = JsonSerializer.Serialize(new { track?.Key, track?.IsPlaying, settings, match });
                var seeked = track is not null && lastSentTrack is not null && track.Key == lastSentTrack.Key &&
                    Math.Abs((track.CurrentPosition(now) - lastSentTrack.CurrentPosition(now)).TotalSeconds) > 3;
                if (!hasSent || signature != sentSignature || seeked || (activity is not null && now - lastSent > TimeSpan.FromSeconds(20)))
                {
                    try
                    {
                        await rpc.SetActivityAsync(activity, lifetime.Token);
                        // The button may be pressed while awaiting Discord's acknowledgment.
                        if (!enabled) return;
                        published = activity is not null;
                        hasSent = true;
                        sentSignature = signature;
                        lastSent = now;
                        lastSentTrack = track;
                        error = null;
                        loggedError = null;
                    }
                    catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException)
                    {
                        published = false;
                        if (!exiting) SetError(ex.Message);
                        await rpc.DisconnectAsync();
                        nextConnect = DateTimeOffset.UtcNow.AddSeconds(10);
                    }
                }
            }
            if (!rpc.IsConnected) published = false;
            RenderConnection();
        }
        finally { busy = false; }
    }

    private void RefreshCatalog()
    {
        var key = track is not null && PresenceText.NeedsCatalog(settings)
            ? $"{track.Key}\u001f{settings.CatalogCountry}\u001f{settings.ArtworkMode}" : null;
        if (catalogKey == key && (key is null || match is not null || DateTimeOffset.UtcNow < nextCatalogAttempt)) return;
        catalogRequest?.Cancel();
        catalogRequest?.Dispose();
        catalogRequest = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        catalogKey = key;
        nextCatalogAttempt = DateTimeOffset.UtcNow.AddMinutes(2);
        match = null;
        if (key is not null && track is not null)
            _ = ResolveCatalogAsync(track, catalogRequest.Token);
    }

    private async Task ResolveCatalogAsync(TrackInfo value, CancellationToken token)
    {
        try
        {
            var result = await catalog.FindAsync(value, token, settings.CatalogCountry, settings.ArtworkMode);
            if (!token.IsCancellationRequested && track?.Key == value.Key)
            {
                match = result;
                RenderMediaStatus();

            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { AppLog.Write("Catalog lookup error: " + ex.Message); }
    }

    private void RenderMediaStatus()
    {
        UpdateLayoutLabels(GetAppearanceDraft().ActivityType);
        SourceText.Text = media.SourceId == "—" ? "Apple Music not detected. Start playback." : media.SourceId;
        MusicStatusText.Text = track is null ? "Not detected" : track.IsPlaying ? "Playing" : "Paused";
    }

    private void RenderConnection()
    {
        ConnectButton.Content = enabled ? "Stop broadcasting" : "Start broadcasting";
        ConnectButton.Background = (Brush)FindResource(enabled ? "BroadcastRunningBackground" : "Accent");
        var status = !enabled ? "Broadcast stopped" : !rpc.IsConnected ? "Waiting for Discord" : published ? "Presence published" : "Waiting for music";
        var color = published ? Color.FromRgb(88, 207, 151) : enabled ? Color.FromRgb(240, 181, 91) : Color.FromRgb(119, 119, 132);
        var brush = new SolidColorBrush(color);
        ConnectionStateText.Text = !enabled ? "Stopped" : rpc.IsConnected ? "Connected" : "Waiting for Discord";
        SidebarDot.Fill = brush;
        SidebarStatus.Text = status;
        RpcDiagnostic.Text = rpc.IsConnected ? "Connected" + (rpc.Username is null ? "" : " · " + rpc.Username) : error ?? "Disconnected";
        RpcNameDiagnostic.Text = rpc.LastAcknowledgedActivity is { ValueKind: JsonValueKind.Object } acknowledged &&
            acknowledged.TryGetProperty("name", out var acknowledgedName) ? "Confirmed name: " + acknowledgedName.GetString() : "";
        RpcButtonsDiagnostic.Text = !settings.ShowButton ? "Buttons are disabled in settings." : !published ? "Waiting to publish presence." :
            $"Discord confirmed presence with {rpc.ConfirmedButtonCount} button(s). They are hidden in your own profile and visible to other users.";
        ConnectionHint.Text = error ?? (enabled ? rpc.IsConnected ? "Connected. Track updates are automatic." : "Looking for Discord… Retrying every 10 seconds." : "Discord desktop is required. No token needed.");
        ConnectionHint.Foreground = error is null ? (SolidColorBrush)FindResource("Muted") : (SolidColorBrush)FindResource("Accent");
        if (tray is not null) tray.Text = "Apple Music RPC · " + status;
    }

    private void SetError(string message)
    {
        error = message;
        if (message != loggedError) { loggedError = message; AppLog.Write(message); }
    }

    private async void Connect_Click(object sender, RoutedEventArgs e) => await ToggleConnectionAsync();
    private async Task ToggleConnectionAsync()
    {
        if (exiting) return;
        if (!await connectionCommand.WaitAsync(0)) return;
        ConnectButton.IsEnabled = false;
        try
        {
        if (enabled)
        {
            enabled = false;
            published = false;
            try
            {
                if (rpc.IsConnected)
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    await rpc.SetActivityAsync(null, timeout.Token);
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or TimeoutException) { }
            await rpc.DisconnectAsync();
            AppLog.Write("Broadcast stopped.");
        }
        else
        {
            enabled = true;
            hasSent = false;
            error = null;
            nextConnect = DateTimeOffset.MinValue;
        }
        RenderConnection();
        await TickAsync();
        }
        finally
        {
            ConnectButton.IsEnabled = true;
            connectionCommand.Release();
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var updated = settings with
        {
            ShowArtwork = ShowArtworkCheck.IsChecked == true,
            ShowTime = ShowTimeCheck.IsChecked == true,
            ShowButton = ShowButtonCheck.IsChecked == true,
            HideWhenPaused = HidePausedCheck.IsChecked == true,
            HideSingleAlbum = HideSingleAlbumCheck.IsChecked == true,
            AutoConnect = AutoConnectCheck.IsChecked == true,
            CloseToTray = CloseToTrayCheck.IsChecked == true,
            RunAtStartup = StartupCheck.IsChecked == true
        };
        try
        {
            if (settings.RunAtStartup != updated.RunAtStartup) StartupService.SetEnabled(updated.RunAtStartup);
            SettingsStore.Save(updated);
            settings = updated;
            catalogKey = null;
            hasSent = false;
            SettingsFeedback.Text = "Settings saved.";
            AppLog.Write("Settings saved.");
            RenderMediaStatus();
            await TickAsync();
        }
        catch (Exception ex) { SettingsFeedback.Text = "Could not save settings: " + ex.Message; }
    }

    private PresenceFieldEditor[] FieldEditors => [NameEditor, DetailsEditor, StateEditor, LargeTextEditor, SmallTextEditor, ButtonEditor, SecondButtonEditor];

    private void LoadAppearance()
    {
        NameEditor.AllowHide = false;
        NameEditor.SetTemplate(string.IsNullOrWhiteSpace(settings.NameTemplate) ? "Apple Music" : settings.NameTemplate);
        ActivityTypeBox.SelectedIndex = PresenceBuilder.NormalizeType(settings.ActivityType) switch { 0 => 0, 3 => 2, 5 => 3, _ => 1 };
        DetailsEditor.SetTemplate(settings.DetailsTemplate);
        StateEditor.SetTemplate(settings.StateTemplate);
        LargeTextEditor.SetTemplate(settings.LargeTextTemplate);
        SmallTextEditor.SetTemplate(settings.SmallTextTemplate);
        ButtonEditor.SetTemplate(settings.ButtonTemplate);
        SecondButtonEditor.SetTemplate(settings.SecondButtonTemplate);
        ButtonUrlBox.Text = settings.ButtonUrl;
        SecondButtonUrlBox.Text = settings.SecondButtonUrl;
        SmallImageUrlBox.Text = settings.SmallImageUrl;
        CatalogCountryBox.Text = settings.CatalogCountry;
        ArtworkModeBox.SelectedIndex = settings.ArtworkMode == "CurrentRelease" ? 1 : 0;
        StatusDisplayBox.SelectedIndex = Math.Clamp(settings.StatusDisplayType, 0, 2);
        foreach (var editor in FieldEditors) editor.ValueChanged += (_, _) => AppearanceChanged();
        appearanceReady = true;
        UpdateLayoutLabels(settings.ActivityType);
    }

    private AppSettings GetAppearanceDraft() => !appearanceReady ? settings : settings with
    {
        ActivityType = int.TryParse((ActivityTypeBox.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var type) ? type : 2,
        NameTemplate = NameEditor.TemplateValue,
        DetailsTemplate = DetailsEditor.TemplateValue,
        StateTemplate = StateEditor.TemplateValue,
        LargeTextTemplate = LargeTextEditor.TemplateValue,
        SmallTextTemplate = SmallTextEditor.TemplateValue,
        ButtonTemplate = ButtonEditor.TemplateValue,
        SecondButtonTemplate = SecondButtonEditor.TemplateValue,
        ButtonUrl = ButtonUrlBox.Text.Trim(),
        SecondButtonUrl = SecondButtonUrlBox.Text.Trim(),
        SmallImageUrl = SmallImageUrlBox.Text.Trim(),
        CatalogCountry = CatalogCountryBox.Text.Trim().ToUpperInvariant(),
        ArtworkMode = (ArtworkModeBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Track",
        StatusDisplayType = Math.Clamp(StatusDisplayBox.SelectedIndex, 0, 2)
    };

    private void UpdateLayoutLabels(int type)
    {
        var independent = PresenceLayout.HasIndependentTooltip(type);
        NameEditor.Label = independent ? "Name after Playing · first bold line" : $"Text after {PresenceLayout.TypeName(type)}";
        DetailsEditor.Label = independent ? "Second line · regular text" : "First line · bold text";
        StateEditor.Label = independent ? "Third line · regular text" : "Second line · regular text";
        LargeTextEditor.Label = independent ? "Artwork hover text · independent of the lines" : "Third line and artwork hover text · linked by Discord";
        LayoutHint.Text = independent
            ? "Playing has three separate lines: name, details and state. Artwork hover text is independent. The name is the first bold line."
            : $"{PresenceLayout.TypeName(type)}: the first two lines are independent. Discord links the third line to artwork hover text. Choose Playing to separate them.";
        NameStatusOption.Content = $"Name after {PresenceLayout.TypeName(type)}";
        StateStatusOption.Content = independent ? "Third line text" : "Second line text";
        DetailsStatusOption.Content = independent ? "Second line text" : "First line text";
    }

    private void AppearanceInput_Changed(object sender, RoutedEventArgs e) => AppearanceChanged();
    private void AppearanceChanged()
    {
        if (!appearanceReady || exiting) return;
        AppearanceFeedback.Text = "Unsaved changes. Click Apply appearance to save.";
        UpdateLayoutLabels(GetAppearanceDraft().ActivityType);
    }

    private async void SaveAppearance_Click(object sender, RoutedEventArgs e)
    {
        var updated = GetAppearanceDraft();
        if (string.IsNullOrWhiteSpace(updated.NameTemplate))
        { AppearanceFeedback.Text = "Enter an activity name or select Apple Music."; return; }
        foreach (var editor in FieldEditors)
        {
            if (PresenceText.UnknownToken(editor.TemplateValue) is { } unknown)
            {
                AppearanceFeedback.Text = $"Unknown placeholder {{{unknown}}} in {editor.Label}.";
                return;
            }
        }
        foreach (var url in new[] { updated.SmallImageUrl, updated.ButtonUrl, updated.SecondButtonUrl })
        {
            if (url.Length > 0 && !PresenceText.IsWebUrl(url))
            { AppearanceFeedback.Text = "Enter a complete URL starting with https:// or http://."; return; }
        }
        if (updated.CatalogCountry.Length != 2 || !updated.CatalogCountry.All(char.IsAsciiLetter))
        { AppearanceFeedback.Text = "Catalog region must be two letters, such as US, PL or UA."; return; }
        try
        {
            SettingsStore.Save(updated);
            var reloadCatalog = updated.CatalogCountry != settings.CatalogCountry || updated.ArtworkMode != settings.ArtworkMode ||
                PresenceText.NeedsCatalog(updated) != PresenceText.NeedsCatalog(settings);
            settings = updated;
            if (reloadCatalog)
            {
                catalogRequest?.Cancel();
                catalogKey = null;
                match = null;
            }
            hasSent = false;
            AppearanceFeedback.Text = "Appearance saved. Your presence will update automatically.";
            AppLog.Write("Presence appearance saved.");
            RenderMediaStatus();
            await TickAsync();
        }
        catch (Exception ex) { AppearanceFeedback.Text = "Could not save appearance: " + ex.Message; }
    }

    private void Navigate_Click(object sender, RoutedEventArgs e) => Navigate(((Button)sender).Tag?.ToString() ?? "overview");
    internal void Navigate(string page)
    {
        if (page is not ("overview" or "appearance" or "settings" or "diagnostics" or "credits")) page = "appearance";
        ContentScroll.ScrollToTop();
        ContentScroll.Visibility = page == "credits" ? Visibility.Collapsed : Visibility.Visible;
        OverviewPanel.Visibility = page == "overview" ? Visibility.Visible : Visibility.Collapsed;
        AppearancePanel.Visibility = page == "appearance" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = page == "settings" ? Visibility.Visible : Visibility.Collapsed;
        DiagnosticsPanel.Visibility = page == "diagnostics" ? Visibility.Visible : Visibility.Collapsed;
        CreditsPanel.Visibility = page == "credits" ? Visibility.Visible : Visibility.Collapsed;
        PageTitle.Text = page switch { "overview" => "Broadcast", "settings" => "Settings", "diagnostics" => "Diagnostics", "credits" => "Credits", _ => "Appearance" };
        foreach (var button in new[] { OverviewNav, AppearanceNav, SettingsNav, DiagnosticsNav, CreditsNav })
        {
            var selected = button.Tag?.ToString() == page;
            button.Background = selected ? (Brush)FindResource("NavSelected") : Brushes.Transparent;
            button.Foreground = selected ? Brushes.White : (Brush)FindResource("NavInactive");
        }
    }

    private void CreditsRepository_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        OpenUrl(e.Uri.AbsoluteUri);
        e.Handled = true;
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        NativeWindowAppearance.UpdateCorners(this);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        NativeWindowAppearance.UpdateCorners(this);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Dispatcher.BeginInvoke(() => NativeWindowAppearance.UpdateCorners(this));
    }

    private void OnLog(string line) => Dispatcher.BeginInvoke(() =>
    {
        if (exiting) return;
        if (LogBox.LineCount > 150) LogBox.Clear();
        LogBox.AppendText(line + Environment.NewLine);
        LogBox.ScrollToEnd();
    });

    private void Help_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show("1. Open desktop Apple Music and Discord.\n2. Play a track. The app connects automatically.\n3. If broadcasting is stopped, click Start broadcasting.\n\nIn Discord, enable sharing your current activity in Activity Privacy.\n\nPresence is hidden while paused by default. Change this in Settings if needed.\n\nThe shared application is already configured. No application ID, token or account sign-in is required.", "Connecting to Discord", MessageBoxButton.OK, MessageBoxImage.Information);
    }
    private void OpenData_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(SettingsStore.DirectoryPath);
        OpenUrl(SettingsStore.DirectoryPath);
    }
    private static void OpenUrl(string value)
    {
        try { Process.Start(new ProcessStartInfo(value) { UseShellExecute = true }); }
        catch (Exception ex) { AppLog.Write("Could not open the link or folder: " + ex.Message); }
    }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    public void RestoreWindow()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }
    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (exiting) return;
        e.Cancel = true;
        if (settings.CloseToTray && tray is not null)
        {
            Hide();
            if (!hasShownTrayTip)
            {
                hasShownTrayTip = true;
                tray.ShowBalloonTip(2500, "Apple Music RPC", "The app is still running in the system tray. Choose Exit to quit.", Forms.ToolTipIcon.Info);
            }
        }
        else await ExitAsync();
    }
    private bool hasShownTrayTip;
    public async Task ExitAsync()
    {
        if (exiting) return;
        exiting = true;
        timer.Stop();
        lifetime.Cancel();
        catalogRequest?.Cancel();
        AppLog.Message -= OnLog;
        if (rpc.IsConnected)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await rpc.SetActivityAsync(null, timeout.Token);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or TimeoutException) { }
        }
        await rpc.DisposeAsync();
        var trayIcon = tray?.Icon;
        tray?.Dispose();
        trayIcon?.Dispose();
        catalog.Dispose();
        AppLog.Write("Application closed.");
        Application.Current.Shutdown();
    }
}
