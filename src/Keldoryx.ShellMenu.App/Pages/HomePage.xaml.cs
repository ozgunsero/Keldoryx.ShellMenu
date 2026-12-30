using System.Windows;

namespace Keldoryx.ShellMenu.App.Pages;

/// <summary>Ana sayfa: kenar çubuğundaki tüm sayfalar, aynı gruplarla küçük kutucuklar olarak.</summary>
public partial class HomePage : PageBase
{
    public const string PageKey = "home";

    public HomePage(IEnumerable<NavItem> items)
    {
        InitializeComponent();
        Groups.ItemsSource = items.Where(i => i.Key != PageKey).GroupBy(i => i.Group).ToList();
    }

    private void OnTile(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: NavItem item }) Main.Navigate(item.Key);
    }
}
