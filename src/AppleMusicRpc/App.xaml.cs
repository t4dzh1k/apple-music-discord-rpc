using System.IO;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AppleMusicRpc.Services;

namespace AppleMusicRpc;

public partial class App : Application
{
    private Mutex? instance;
    private EventWaitHandle? activation;
    private RegisteredWaitHandle? activationWait;
    public static bool IsSmokeTest { get; private set; }
    private void ComboBoxPopup_Opened(object? sender, EventArgs e)
    {
        if (sender is System.Windows.Controls.Primitives.Popup { Child: FrameworkElement content })
            NativeWindowAppearance.UpdatePopupCorners(content);
    }

    private void ComboBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox { IsDropDownOpen: false } combo) return;
        e.Handled = true;
        // Continue scrolling the settings page without changing the closed combo's value.
        if (VisualTreeHelper.GetParent(combo) is UIElement parent)
            parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
                { RoutedEvent = UIElement.MouseWheelEvent });
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        // Cancel Tab before focus navigation or text controls can act on it, including popups.
        InputManager.Current.PreProcessInput += (_, input) =>
        {
            if (input.StagingItem.Input is System.Windows.Input.KeyEventArgs { Key: Key.Tab }) input.Cancel();
        };
        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Write("Application error: " + args.Exception);
            MessageBox.Show("An error occurred. Details were saved to %LOCALAPPDATA%\\AppleMusicRPC\\app.log", "Apple Music RPC");
            args.Handled = true;
            Shutdown(1);
        };
        if (e.Args.Contains("--diagnose"))
        {
            try
            {
                var media = new MediaService();
                var track = await media.ReadAsync();
                var manager = await global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                Directory.CreateDirectory("artifacts");
                await File.WriteAllTextAsync("artifacts/media-diagnostics.json", JsonSerializer.Serialize(new
                {
                    sessions = manager.GetSessions().Select(s => s.SourceAppUserModelId),
                    selectedSource = media.SourceId,
                    track = track is null ? null : new { track.Title, track.Artist, track.Album, track.IsPlaying, track.Position, track.Duration }
                }, new JsonSerializerOptions { WriteIndented = true }));
                Shutdown();
            }
            catch (Exception ex) { AppLog.Write(ex.ToString()); Shutdown(1); }
            return;
        }
        IsSmokeTest = e.Args.Contains("--smoke-test");
        if (!IsSmokeTest)
        {
            instance = new Mutex(true, @"Local\AppleMusicRPC.Instance", out var created);
            if (!created)
            {
                try { using var other = EventWaitHandle.OpenExisting(@"Local\AppleMusicRPC.Activate"); other.Set(); }
                catch (WaitHandleCannotBeOpenedException) { }
                Shutdown();
                return;
            }
            activation = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\AppleMusicRPC.Activate");
            activationWait = ThreadPool.RegisterWaitForSingleObject(activation, (_, _) => Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.RestoreWindow()), null, Timeout.Infinite, false);
        }
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        var page = e.Args.FirstOrDefault(arg => arg.StartsWith("--page="))?[7..];
        if (IsSmokeTest && page is not null) window.Navigate(page);
        if (e.Args.Contains("--minimized")) window.Hide();
        if (IsSmokeTest)
        {
            await Task.Delay(3500);
            try
            {
                var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(window);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                Directory.CreateDirectory("artifacts");
                var filename = page is "settings" or "diagnostics" or "appearance" or "overview" or "credits" ? $"app-screenshot-{page}.png" : "app-screenshot.png";
                using var output = File.Create(Path.Combine("artifacts", filename));
                encoder.Save(output);
            }
            finally { await window.ExitAsync(); }
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        activationWait?.Unregister(null);
        activation?.Dispose();
        instance?.Dispose();
        base.OnExit(e);
    }
}
