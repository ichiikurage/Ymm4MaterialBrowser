using System.Windows;

namespace Ymm4MaterialBrowser;

public partial class VirtualMaterialWindow : Window
{
    public VirtualMaterialWindow()
    {
        InitializeComponent();
        TitleBox.Focus();
    }

    public VirtualMaterialDef? Result { get; private set; }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var title = TitleBox.Text.Trim();
        if (title.Length == 0)
        {
            TitleBox.Focus();
            return;
        }

        Result = new VirtualMaterialDef
        {
            Title = title,
            ParentId = NullIfEmpty(ParentIdBox.Text),
            Author = NullIfEmpty(AuthorBox.Text),
            Category = NullIfEmpty(CategoryBox.Text),
            AlwaysUsed = AlwaysUsedBox.IsChecked == true,
        };
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private static string? NullIfEmpty(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }
}
