using System.Windows;

namespace Ymm4MaterialBrowser;

public partial class UsedIdsWindow : Window
{
    public UsedIdsWindow(string idsText)
    {
        InitializeComponent();
        IdsText.Text = idsText;
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(IdsText.Text))
        {
            Clipboard.SetText(IdsText.Text);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
