using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Daxon.Settings.ViewModels;

namespace Daxon.Settings;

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
    }

    public SettingsViewModel ViewModel { get; }

    private void OnResetClicked(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this, "Set every Daxon option back to its default?", "Restore defaults", MessageBoxButton.OKCancel, MessageBoxImage.Question);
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
            MessageBox.Show(this, "Another model is being installed. Wait for it to finish or cancel it first.", "Daxon");
            return;
        }
        if (!item.Installed) { await ViewModel.InstallModelAsync(item); return; }

        var answer = MessageBox.Show(this, $"Remove {item.Title} from this PC?\n\n{item.Location}\n\nYou can install it again later.", "Uninstall model", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.OK) ViewModel.UninstallModel(item);
    }

    private void OnOpenModelsClicked(object sender, RoutedEventArgs e) => ViewModel.OpenModelsFolder();

    private void OnOpenRoamingClicked(object sender, RoutedEventArgs e) => ViewModel.OpenFolder(SettingsViewModel.RoamingFolder);
    private void OnOpenLocalClicked(object sender, RoutedEventArgs e) => ViewModel.OpenFolder(SettingsViewModel.LocalFolder);
    private void OnEditContactsClicked(object sender, RoutedEventArgs e) => ViewModel.EditContacts();

    private void OnImportContactsClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Contacts (*.vcf)|*.vcf|All files|*.*", Title = "Import contacts" };
        if (dialog.ShowDialog(this) != true) return;
        try { MessageBox.Show(this, ViewModel.ImportContacts(dialog.FileName), "Daxon"); }
        catch (Exception ex) { MessageBox.Show(this, "Could not import: " + ex.Message, "Daxon"); }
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

    /// <summary>Developer aid: <c>Daxon.Settings.exe --screenshots &lt;dir&gt;</c> saves one PNG per page (in light and dark) and exits.</summary>
    public void CaptureAllPages(string folder)
    {
        Directory.CreateDirectory(folder);
        Width = 1020; Height = 740;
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
