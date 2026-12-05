
using System.Windows;
using System.Windows.Media;

namespace WinStoreKit.App;

public partial class MainWindow : Window
{
    private bool _isDarkTheme;

    public MainWindow()
    {
        InitializeComponent();
        WindowThemeHelper.SetTitleBarTheme(this, _isDarkTheme);
    }

    private void Discover_Click(object sender, RoutedEventArgs e) =>
        SetPage("Discover", "Explore software for Windows");

    private void Categories_Click(object sender, RoutedEventArgs e) =>
        SetPage("Categories", "Browse software by category");

    private void Library_Click(object sender, RoutedEventArgs e) =>
        SetPage("My Library", "Your installed and saved applications");

    private void Downloads_Click(object sender, RoutedEventArgs e)
    {
        var downloadsWindow = new DownloadsWindow(_isDarkTheme)
        {
            Owner = this
        };

        downloadsWindow.Show();
    }

    private void Updates_Click(object sender, RoutedEventArgs e) =>
        SetPage("Updates", "Keep your applications up to date");

    private void Settings_Click(object sender, RoutedEventArgs e) =>
        SetPage("Settings", "Configure WinStoreKit");

    private void SetPage(string title, string subtitle)
    {
        Title = $"WinStoreKit — {title}";
    }

    private void ThemeButton_Click(object sender, RoutedEventArgs e)
    {
        _isDarkTheme = !_isDarkTheme;

        SetBrush("WindowBackground", _isDarkTheme ? "#17191D" : "#F5F6F8");
        SetBrush("SidebarBackground", _isDarkTheme ? "#202329" : "#FFFFFF");
        SetBrush("SurfaceBackground", _isDarkTheme ? "#282C33" : "#FFFFFF");
        SetBrush("PrimaryText", _isDarkTheme ? "#F3F4F6" : "#20242A");
        SetBrush("SecondaryText", _isDarkTheme ? "#A7AFBA" : "#68717D");
        SetBrush("BorderBrush", _isDarkTheme ? "#3A404A" : "#E4E7EC");
        SetBrush("AccentBrush", "#3978D5");
        SetBrush("HeroBackground", _isDarkTheme ? "#29394F" : "#E8F0FC");
        SetApplicationBrush("ScrollBarTrackBrush", _isDarkTheme ? "#2B3037" : "#F3F4F6");
        SetApplicationBrush("ScrollBarThumbBrush", _isDarkTheme ? "#4A515B" : "#C4C9D0");
        SetApplicationBrush("ScrollBarHoverBrush", _isDarkTheme ? "#78ADFF" : "#3978D5");
        WindowThemeHelper.SetTitleBarTheme(this, _isDarkTheme);
    }

    private void SetBrush(string key, string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        Resources[key] = new SolidColorBrush(color);
    }

    private static void SetApplicationBrush(string key, string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        Application.Current.Resources[key] = new SolidColorBrush(color);
    }
}
