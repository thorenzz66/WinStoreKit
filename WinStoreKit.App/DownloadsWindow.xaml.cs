using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace WinStoreKit.App;

public partial class DownloadsWindow : Window
{
    private readonly DownloadWorkflow _workflow = new();
    private readonly ObservableCollection<StoreApp> _searchResults = [];
    private readonly ObservableCollection<StoreApp> _queuedApps = [];
    private CancellationTokenSource? _operationCancellation;
    private bool? _isCompactLayout;

    public DownloadsWindow(bool isDarkTheme)
    {
        InitializeComponent();
        WindowThemeHelper.SetTitleBarTheme(this, isDarkTheme);
        OutputFolderTextBox.Text = GetDefaultDownloadsDirectory();
        SearchResultsList.ItemsSource = _searchResults;
        QueueList.ItemsSource = _queuedApps;
        _queuedApps.CollectionChanged += QueueApps_CollectionChanged;
        Closed += (_, _) => _operationCancellation?.Cancel();
        Loaded += (_, _) => UpdateResponsiveLayout();
        ApplyTheme(isDarkTheme);
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateResponsiveLayout();

    private void SearchSource_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox comboBox && comboBox.IsDropDownOpen)
        {
            comboBox.IsDropDownOpen = false;
        }
    }

    private void UpdateResponsiveLayout()
    {
        var isCompact = ActualWidth < 1020;
        if (_isCompactLayout == isCompact)
        {
            return;
        }

        _isCompactLayout = isCompact;
        RootLayoutGrid.Margin = isCompact ? new Thickness(16) : new Thickness(28);

        if (isCompact)
        {
            MainContentGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            MainContentGrid.ColumnDefinitions[1].Width = new GridLength(0);
            MainContentGrid.RowDefinitions[0].Height = GridLength.Auto;
            MainContentGrid.RowDefinitions[1].Height = GridLength.Auto;
            DownloadPanelsGrid.Height = 540;
            DownloadPanelsGrid.Margin = new Thickness(0);
            Grid.SetRow(OfflineCollectionPanel, 1);
            Grid.SetColumn(OfflineCollectionPanel, 0);
            OfflineCollectionPanel.Margin = new Thickness(0, 12, 0, 0);
            return;
        }

        MainContentGrid.ColumnDefinitions[0].Width = new GridLength(2, GridUnitType.Star);
        MainContentGrid.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
        MainContentGrid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
        MainContentGrid.RowDefinitions[1].Height = new GridLength(0);
        DownloadPanelsGrid.ClearValue(HeightProperty);
        DownloadPanelsGrid.Margin = new Thickness(0, 0, 12, 0);
        Grid.SetRow(OfflineCollectionPanel, 0);
        Grid.SetColumn(OfflineCollectionPanel, 1);
        OfflineCollectionPanel.Margin = new Thickness(12, 0, 0, 0);
    }

    private async void Search_Click(object sender, RoutedEventArgs e) => await SearchAsync();

    private async void SearchQuery_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await SearchAsync();
        }
    }

    private async Task SearchAsync()
    {
        var query = SearchQueryTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            SearchStatusText.Text = "Enter an app name or Microsoft Store product ID.";
            SearchStatusText.Visibility = Visibility.Visible;
            return;
        }

        _searchResults.Clear();
        SearchStatusText.Text = "Searching Microsoft Store…";
        SearchStatusText.Visibility = _searchResults.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SetBusy(true);
        _operationCancellation = new CancellationTokenSource();

        try
        {
            var source = SearchSourceComboBox.SelectedIndex switch
            {
                1 => StoreSearchSource.StoreApi,
                2 => StoreSearchSource.Winget,
                _ => StoreSearchSource.Both
            };
            var results = await _workflow.SearchAsync(query, source, _operationCancellation.Token);
            foreach (var result in results)
            {
                _searchResults.Add(result);
            }

            SearchStatusText.Text = results.Count == 0
                ? "No Store apps found for that search."
                : $"{results.Count} result(s) found. Select apps to add them to the queue.";
            SearchStatusText.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            WorkflowStatusText.Text = results.Count == 0 ? "No apps added to the queue." : WorkflowStatusText.Text;
        }
        catch (OperationCanceledException) when (_operationCancellation?.IsCancellationRequested == true)
        {
            SearchStatusText.Text = "Search cancelled.";
        }
        catch (Exception exception)
        {
            SearchStatusText.Text = $"Search failed: {exception.Message}";
        }
        finally
        {
            SearchStatusText.Visibility = _searchResults.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            SetBusy(false);
            _operationCancellation?.Dispose();
            _operationCancellation = null;
        }
    }

    private void AddToQueue_Click(object sender, RoutedEventArgs e)
    {
        var selectedApps = SearchResultsList.SelectedItems.Cast<StoreApp>().ToArray();
        if (selectedApps.Length == 0)
        {
            WorkflowStatusText.Text = _searchResults.Count == 0
                ? "Search for an app before adding it to the queue."
                : "Select one or more search results to add to the queue.";
            return;
        }

        var addedCount = 0;
        foreach (var app in selectedApps)
        {
            if (_queuedApps.All(queued => !queued.Id.Equals(app.Id, StringComparison.OrdinalIgnoreCase)))
            {
                _queuedApps.Add(app);
                addedCount++;
            }
        }

        WorkflowStatusText.Text = addedCount == 0
            ? "The selected app(s) are already in the queue."
            : $"{addedCount} app(s) added to the queue.";
    }

    private void RemoveFromQueue_Click(object sender, RoutedEventArgs e)
    {
        var selectedApps = QueueList.SelectedItems.Cast<StoreApp>().ToArray();
        if (selectedApps.Length == 0)
        {
            WorkflowStatusText.Text = _queuedApps.Count == 0
                ? "The queue is empty; there is nothing to remove."
                : "Select one or more queued apps to remove.";
            return;
        }

        foreach (var app in selectedApps)
        {
            _queuedApps.Remove(app);
        }

        WorkflowStatusText.Text = $"{selectedApps.Length} app(s) removed from the queue.";
    }

    private void BrowseOutputFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose where to save the offline package set",
            InitialDirectory = Directory.Exists(OutputFolderTextBox.Text)
                ? OutputFolderTextBox.Text
                : GetDefaultDownloadsDirectory()
        };

        if (dialog.ShowDialog(this) == true)
        {
            OutputFolderTextBox.Text = dialog.FolderName;
        }
    }

    private async void CreateOfflinePackage_Click(object sender, RoutedEventArgs e)
    {
        if (_queuedApps.Count == 0)
        {
            WorkflowStatusText.Text = "Add at least one app to the queue first.";
            return;
        }

        var parentDirectory = OutputFolderTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(parentDirectory) || !Directory.Exists(parentDirectory))
        {
            WorkflowStatusText.Text = "Choose an existing save location before creating the offline package.";
            return;
        }

        SetBusy(true);
        PackageOutputText.Text = string.Empty;
        DownloadProgressBar.Visibility = Visibility.Visible;
        DownloadProgressBar.Value = 0;
        DownloadProgressBar.IsIndeterminate = true;
        DownloadSpeedText.Visibility = Visibility.Visible;
        DownloadSpeedText.Text = "Download speed: Calculating…";
        WorkflowStatusText.Text = "Resolving Store package links…";
        _operationCancellation = new CancellationTokenSource();
        var speedStopwatch = Stopwatch.StartNew();
        var currentFileName = string.Empty;
        var lastSampleBytes = 0L;
        var lastSampleTime = TimeSpan.Zero;
        var currentBytesPerSecond = 0d;
        var progress = new Progress<PackageProgress>(update =>
        {
            var elapsed = speedStopwatch.Elapsed;
            if (!string.Equals(update.FileName, currentFileName, StringComparison.Ordinal) ||
                update.BytesRead < lastSampleBytes)
            {
                currentFileName = update.FileName;
                lastSampleBytes = update.BytesRead;
                lastSampleTime = elapsed;
                currentBytesPerSecond = 0;
            }
            else
            {
                var sampleDuration = (elapsed - lastSampleTime).TotalSeconds;
                var fileCompleted = update.TotalBytes is > 0 && update.BytesRead >= update.TotalBytes.Value;
                if (sampleDuration > 0 && (sampleDuration >= 0.5 || fileCompleted))
                {
                    currentBytesPerSecond = (update.BytesRead - lastSampleBytes) / sampleDuration;
                    lastSampleBytes = update.BytesRead;
                    lastSampleTime = elapsed;
                }
            }

            DownloadProgressBar.IsIndeterminate = update.TotalBytes is null or 0;
            if (update.TotalBytes is > 0)
            {
                DownloadProgressBar.Value = Math.Clamp(update.BytesRead * 100d / update.TotalBytes.Value, 0, 100);
            }

            DownloadSpeedText.Text = $"Download speed: {FormatDownloadSpeed(currentBytesPerSecond)}";
            var size = update.TotalBytes is > 0
                ? $"{update.BytesRead / 1048576d:N1} / {update.TotalBytes.Value / 1048576d:N1} MB"
                : $"{update.BytesRead / 1048576d:N1} MB";
            WorkflowStatusText.Text = $"Downloading {update.FileName} — {size}";
        });

        try
        {
            var result = await _workflow.CreatePackageSetAsync(
                _queuedApps.ToArray(),
                parentDirectory,
                StoreUpdatePolicyCheckBox.IsChecked == true,
                progress,
                _operationCancellation.Token);
            DownloadedCountText.Text = result.DownloadedFiles.Count.ToString();
            TotalSizeText.Text = result.TotalBytes >= 1024L * 1024
                ? $"{result.TotalBytes / 1048576d:N1} MB"
                : $"{result.TotalBytes / 1024d:N0} KB";
            PackageOutputText.Text = result.OutputDirectory;
            WorkflowStatusText.Text = result.Errors.Count == 0
                ? $"Offline package created with {result.DownloadedFiles.Count} package(s)."
                : $"Package set is partial. {result.Errors.Count} issue(s): {string.Join(" | ", result.Errors)}";
            if (result.Warnings.Count > 0)
            {
                WorkflowStatusText.Text += $" Metadata note(s): {string.Join(" | ", result.Warnings)}";
            }

            DownloadProgressBar.Value = 100;
            DownloadProgressBar.IsIndeterminate = false;
        }
        catch (OperationCanceledException) when (_operationCancellation?.IsCancellationRequested == true)
        {
            WorkflowStatusText.Text = "Package creation cancelled.";
        }
        catch (Exception exception)
        {
            WorkflowStatusText.Text = $"Could not create the offline package: {exception.Message}";
        }
        finally
        {
            SetBusy(false);
            _operationCancellation?.Dispose();
            _operationCancellation = null;
        }
    }

    private static string FormatDownloadSpeed(double bytesPerSecond) =>
        bytesPerSecond >= 1024d * 1024
            ? $"{bytesPerSecond / (1024d * 1024):N2} MB/s"
            : $"{bytesPerSecond / 1024d:N0} KB/s";

    private void QueueApps_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        QueuedCountText.Text = _queuedApps.Count.ToString();
        if (_queuedApps.Count == 0)
        {
            WorkflowStatusText.Text = "Queue is empty.";
        }
    }

    private void SetBusy(bool busy)
    {
        SearchQueryTextBox.IsEnabled = !busy;
        SearchSourceComboBox.IsEnabled = !busy;
        SearchResultsList.IsEnabled = !busy;
        QueueList.IsEnabled = !busy;
        SearchButton.IsEnabled = !busy;
        AddToQueueButton.IsEnabled = !busy;
        RemoveFromQueueButton.IsEnabled = !busy;
        BrowseOutputFolderButton.IsEnabled = !busy;
        CreateOfflinePackageButton.IsEnabled = !busy;
        StoreUpdatePolicyCheckBox.IsEnabled = !busy;
    }

    private void ApplyTheme(bool dark)
    {
        SetBrush("WindowBackground", dark ? "#17191D" : "#F5F6F8");
        SetBrush("SurfaceBackground", dark ? "#24282E" : "#FFFFFF");
        SetBrush("PrimaryText", dark ? "#F3F4F6" : "#20242A");
        SetBrush("SecondaryText", dark ? "#A7AFBA" : "#68717D");
        SetBrush("BodyText", dark ? "#C3CAD3" : "#4F5864");
        SetBrush("WarningText", dark ? "#F2B84B" : "#A45B00");
        SetBrush("AccentBrush", "#3978D5");
        SetBrush("AccentText", dark ? "#78ADFF" : "#3978D5");
        SetBrush("HeroBackground", dark ? "#2D3239" : "#EEF3FA");
        SetBrush("MutedBackground", dark ? "#30353D" : "#F5F6F8");
        SetBrush("ControlBackground", dark ? "#2B3037" : "#F3F4F6");
        SetBrush("ControlBorder", dark ? "#4A515B" : "#C4C9D0");
        SetBrush("InputBackground", dark ? "#1D2025" : "#FFFFFF");
        SetBrush("SelectionBackground", dark ? "#394C64" : "#DCEBFF");
        SetSystemBrush(SystemColors.ControlBrushKey, dark ? "#2B3037" : "#F3F4F6");
        SetSystemBrush(SystemColors.ControlTextBrushKey, dark ? "#F3F4F6" : "#20242A");
        SetSystemBrush(SystemColors.GrayTextBrushKey, dark ? "#A7AFBA" : "#68717D");
        SetSystemBrush(SystemColors.HighlightBrushKey, dark ? "#394C64" : "#DCEBFF");
        SetSystemBrush(SystemColors.HighlightTextBrushKey, dark ? "#F3F4F6" : "#20242A");
        SetSystemBrush(SystemColors.MenuBrushKey, dark ? "#1D2025" : "#FFFFFF");
        SetSystemBrush(SystemColors.MenuTextBrushKey, dark ? "#F3F4F6" : "#20242A");
        SetSystemBrush(SystemColors.MenuHighlightBrushKey, dark ? "#394C64" : "#DCEBFF");
        SetSystemBrush(SystemColors.WindowBrushKey, dark ? "#1D2025" : "#FFFFFF");
        SetSystemBrush(SystemColors.WindowTextBrushKey, dark ? "#F3F4F6" : "#20242A");
    }

    private void SetBrush(string key, string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        Resources[key] = new SolidColorBrush(color);
    }

    private void SetSystemBrush(object key, string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        Resources[key] = new SolidColorBrush(color);
    }

    private static string GetDefaultDownloadsDirectory()
    {
        var result = SHGetKnownFolderPath(
            new Guid("374DE290-123F-4565-9164-39C4925E467B"),
            0,
            IntPtr.Zero,
            out var pathPointer);
        Marshal.ThrowExceptionForHR(result);
        try
        {
            return Marshal.PtrToStringUni(pathPointer)
                ?? throw new InvalidOperationException("Windows did not return the current user's Downloads folder.");
        }
        finally
        {
            Marshal.FreeCoTaskMem(pathPointer);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath(
        [MarshalAs(UnmanagedType.LPStruct)] Guid folderId,
        uint flags,
        IntPtr token,
        out IntPtr path);
}
