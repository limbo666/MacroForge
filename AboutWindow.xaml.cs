using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Navigation;

namespace HidForgePro;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        if (ver != null)
            VersionText.Text = $"v{ver.Major}.{ver.Minor}.{ver.Build}.{ver.Revision}";
    }

    private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            e.Handled = true;
        }
        catch
        {
            // Ignore shell open failure
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
