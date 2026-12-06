using System.Windows;

namespace Ymm4MaterialBrowser;

public partial class FolderAssignWindow : Window
{
    /// <summary>The assignment to store, or null to remove the folder's
    /// assignment. Only meaningful when DialogResult is true.</summary>
    public FolderAssignment? Result { get; private set; }

    public FolderAssignWindow(string folderPath, FolderAssignment? current, IEnumerable<string> categories)
    {
        InitializeComponent();
        FolderPathText.Text = folderPath;
        CategoryBox.ItemsSource = categories.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
        if (current is not null)
        {
            AuthorBox.Text = current.Author ?? "";
            ParentIdBox.Text = current.ParentId ?? "";
            CategoryBox.Text = current.Category ?? "";
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var author = AuthorBox.Text.Trim();
        var parentId = ParentIdBox.Text.Trim();
        var category = CategoryBox.Text.Trim();
        Result = author.Length == 0 && parentId.Length == 0 && category.Length == 0
            ? null
            : new FolderAssignment
            {
                Author = author.Length == 0 ? null : author,
                ParentId = parentId.Length == 0 ? null : parentId,
                Category = category.Length == 0 ? null : category,
            };
        DialogResult = true;
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        Result = null;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
