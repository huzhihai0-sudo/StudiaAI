using System.Windows;
namespace StudiaAI.Desktop;
public partial class App : Application
{
    public static void SetTheme(bool dark)
    {
        var d = Current.Resources.MergedDictionaries; d.Clear();
        d.Add(new ResourceDictionary { Source = new Uri(dark ? "Themes/Dark.xaml" : "Themes/Light.xaml", UriKind.Relative) });
    }
}
