using System.Windows;

namespace HidForgePro;

public partial class WelcomeWindow : Window
{
    public bool DontShowAgain => DontShowAgainCheck.IsChecked == true;

    public WelcomeWindow(bool dontShowAgain = false)
    {
        InitializeComponent();
        DontShowAgainCheck.IsChecked = dontShowAgain;
    }

    private void GetStarted_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }
}
