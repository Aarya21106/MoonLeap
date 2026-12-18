using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MoonLeap.Settings.Controls;
using MoonLeap.Settings.ViewModels;

namespace MoonLeap.Settings;

public partial class MainWindow : Window
{
    public MainWindow(string? page)
    {
        ViewModel = new SettingsViewModel();
        InitializeComponent();
        DataContext = ViewModel;
        ViewModel.ThemeChanged += ThemeManager.Apply;
        if (page is not null)
        {
            var index = SettingsViewModel.Pages.ToList().FindIndex(p => p.Title.StartsWith(page, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) ViewModel.PageIndex = index;
        }
        Closed += (_, _) => ViewModel.Dispose();
        SizeChanged += (_, _) => ApplyResponsiveLayout();
        FitToScreen();
    }

    // Below this window width the sidebar shrinks to an icon rail and pages use tighter margins.
    private const double CompactBelowWidth = 880;
    private const double NavWidth = 236, NavRailWidth = 64;

    /// <summary>Opens at a size that suits the screen: roomy on a large display, never larger than a small one.</summary>
    private void FitToScreen()
    {
        var area = SystemParameters.WorkArea;
        Width = Math.Min(Math.Clamp(area.Width * 0.62, 960, 1280), area.Width - 32);
        Height = Math.Min(Math.Clamp(area.Height * 0.8, 620, 860), area.Height - 32);
        MinWidth = Math.Min(MinWidth, Width);
        MinHeight = Math.Min(MinHeight, Height);
    }

    private void ApplyResponsiveLayout()
    {
        var compact = ActualWidth < CompactBelowWidth;
        if (Responsive.GetIsCompact(this) == compact && NavColumn.Width.Value == (compact ? NavRailWidth : NavWidth)) return;
        Responsive.SetIsCompact(this, compact);
        NavColumn.Width = new GridLength(compact ? NavRailWidth : NavWidth);
        NavContent.Margin = compact ? new Thickness(8, 16, 8, 12) : new Thickness(12, 18, 12, 14);
        NavBrand.Margin = compact ? new Thickness(0, 0, 0, 18) : new Thickness(8, 0, 0, 22);
        NavBrand.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
    }

    private void OnOpenGuideClicked(object sender, RoutedEventArgs e) =>
        ViewModel.PageIndex = SettingsViewModel.Pages.ToList().FindIndex(p => p.Title == "Command guide");

    public SettingsViewModel ViewModel { get; }

    private void OnResetClicked(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this, "Set every MoonLeap option back to its default?", "Restore defaults", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.OK) ViewModel.ResetToDefaults();
    }

    // Escape clears the search box.
    private void OnGuideSearchKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Escape || ViewModel.Guide.Query.Length == 0) return;
        ViewModel.Guide.Query = "";
        e.Handled = true;
    }

    private async void OnModelActionClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not ModelItem item) return;
        if (item.Busy) { ViewModel.CancelInstall(); return; }
        if (ViewModel.IsInstalling)
        {
            MessageBox.Show(this, "Another model is being installed. Wait for it to finish or cancel it first.", "MoonLeap");
            return;
        }
        if (!item.Installed) { await ViewModel.InstallModelAsync(item); return; }

        var answer = MessageBox.Show(this, $"Remove {item.Title} from this PC?\n\n{item.Location}\n\nYou can install it again later.", "Uninstall model", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.OK) ViewModel.UninstallModel(item);
    }

    private void OnOpenModelsClicked(object sender, RoutedEventArgs e) => ViewModel.OpenModelsFolder();

    private async void OnWakeModelActionClicked(object sender, RoutedEventArgs e)
    {
        var item = ViewModel.WakeModel;
        if (item.Busy) { ViewModel.CancelWakeInstall(); return; }
        if (!item.Installed) { await ViewModel.InstallWakeModelAsync(); return; }
        var answer = MessageBox.Show(this, $"Remove the Hey Moon listener from this PC? Hey Moon is turned off.\n\n{item.Location}\n\nYou can install it again later.",
            "Remove Hey Moon model", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.OK) ViewModel.UninstallWakeModel(); // a failure is shown on the card
    }

    private async void OnSaveKeyClicked(object sender, RoutedEventArgs e)
    {
        var key = ApiKeyBox.Password;
        ApiKeyBox.Clear(); // the key is not kept in the window once it is saved
        await ViewModel.SaveApiKeyAsync(key);
    }

    private void OnRemoveKeyClicked(object sender, RoutedEventArgs e) => ViewModel.RemoveApiKey();

    private void OnGetKeyClicked(object sender, RoutedEventArgs e) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://console.groq.com/keys") { UseShellExecute = true })?.Dispose();

    // ---- Dictation lists ----

    private void OnAddDictationAppClicked(object sender, RoutedEventArgs e) => ViewModel.AddDictationApp();
    private void OnAddDictationSnippetClicked(object sender, RoutedEventArgs e) => ViewModel.AddDictationSnippet();
    private void OnAddDictationWordClicked(object sender, RoutedEventArgs e) => ViewModel.AddDictationWord();

    private void OnSuggestDictationAppClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is string app) ViewModel.SuggestDictationApp(app);
    }

    private void OnRemoveDictationRowClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is DictationRow row) ViewModel.RemoveDictationRow(row);
    }

    // ---- Brains ----

    private async void OnTestLocalBrainClicked(object sender, RoutedEventArgs e) => await ViewModel.LocalBrain.TestAsync();
    private async void OnTestCloudBrainClicked(object sender, RoutedEventArgs e) => await ViewModel.CloudBrain.TestAsync();

    private async void OnInstallBrainModelClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not BrainModelItem item) return;
        if (ViewModel.IsInstallingBrain)
        {
            MessageBox.Show(this, "Another brain model is being installed. Wait for it to finish or cancel it first.", "MoonLeap");
            return;
        }
        await ViewModel.InstallBuiltInBrainAsync(item);
    }

    private void OnCancelBrainModelClicked(object sender, RoutedEventArgs e) => ViewModel.CancelBuiltInBrainInstall();

    private void OnUseBrainModelClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is BrainModelItem item) ViewModel.UseBuiltInBrain(item);
    }

    private void OnRemoveBrainModelClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not BrainModelItem item) return;
        var answer = MessageBox.Show(this, $"Remove {item.Title} from this PC?\n\nIt frees {item.DownloadText}. You can install it again later.", "Remove brain model",
            MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.OK) ViewModel.RemoveBuiltInBrain(item);
    }
    private void OnAddBrainPrivacyAppClicked(object sender, RoutedEventArgs e) => ViewModel.AddBrainPrivacyApp();
    private void OnRemoveBrainKeyClicked(object sender, RoutedEventArgs e) => ViewModel.CloudBrain.RemoveKey();

    private async void OnSaveBrainKeyClicked(object sender, RoutedEventArgs e)
    {
        var key = BrainKeyBox.Password;
        BrainKeyBox.Clear(); // the key is not kept in the window once it is saved
        await ViewModel.CloudBrain.SaveKeyAsync(key);
    }

    private void OnOpenRoamingClicked(object sender, RoutedEventArgs e) => ViewModel.OpenFolder(SettingsViewModel.RoamingFolder);
    private void OnOpenLocalClicked(object sender, RoutedEventArgs e) => ViewModel.OpenFolder(SettingsViewModel.LocalFolder);
    private void OnEditContactsClicked(object sender, RoutedEventArgs e) => ViewModel.EditContacts();

    private void OnImportContactsClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Contacts (*.vcf)|*.vcf|All files|*.*", Title = "Import contacts" };
        if (dialog.ShowDialog(this) != true) return;
        try { MessageBox.Show(this, ViewModel.ImportContacts(dialog.FileName), "MoonLeap"); }
        catch (Exception ex) { MessageBox.Show(this, "Could not import: " + ex.Message, "MoonLeap"); }
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);

    /// <summary>Called when a second launch is attempted.</summary>
    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
        SetForegroundWindow(new WindowInteropHelper(this).Handle);
    }

    /// <summary>
    /// Developer aid: <c>MoonLeap.Settings.exe --screenshots &lt;dir&gt; [--size 1100x760]</c> saves one PNG per page (in light and dark) and exits.
    /// Pass a small or large size to check the responsive layout.
    /// </summary>
    public void CaptureAllPages(string folder, double width = 1100, double height = 760)
    {
        Directory.CreateDirectory(folder);
        MinWidth = Math.Min(MinWidth, width); MinHeight = Math.Min(MinHeight, height);
        Width = width; Height = height;
        Left = 40; Top = 40;
        ShowActivated = false;
        Show();
        var steps = new Queue<(Core.Settings.ThemeChoice Theme, int Page)>();
        foreach (var theme in new[] { Core.Settings.ThemeChoice.Light, Core.Settings.ThemeChoice.Dark })
            for (var page = 0; page < SettingsViewModel.Pages.Count; page++) steps.Enqueue((theme, page));

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        timer.Tick += (_, _) =>
        {
            if (steps.Count == 0) { timer.Stop(); Application.Current.Shutdown(); return; }
            var (theme, page) = steps.Dequeue();
            ThemeManager.Apply(theme);
            ViewModel.PageIndex = page;
            UpdateLayout();
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                var content = (FrameworkElement)Content;
                var dpi = VisualTreeHelper.GetDpi(this);
                var bitmap = new RenderTargetBitmap((int)(content.ActualWidth * dpi.DpiScaleX), (int)(content.ActualHeight * dpi.DpiScaleY), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
                bitmap.Render(content);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(folder, $"{theme.ToString().ToLowerInvariant()}-{page}-{SettingsViewModel.Pages[page].Title.Split(' ')[0].ToLowerInvariant()}.png"));
                encoder.Save(file);
            });
        };
        timer.Start();
    }
}
