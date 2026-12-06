using System.Windows;
using System.Windows.Controls;

namespace Ymm4MaterialBrowser;

/// <summary>Renames and deletes categories. Renaming rewrites the manual
/// values and folder assignments that use the category; deleting clears
/// them from materials and assignments (materials themselves are never
/// touched).</summary>
public partial class CategoryManagerWindow : Window
{
    private readonly IndexData index;
    private bool changed;

    public CategoryManagerWindow(IndexData index)
    {
        InitializeComponent();
        this.index = index;
        RefreshList();
    }

    private void RefreshList()
    {
        CategoryList.ItemsSource = index.Categories
            .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void CategoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RenameBox.Text = CategoryList.SelectedItem as string ?? "";
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (CategoryList.SelectedItem is not string oldName)
        {
            return;
        }

        var newName = RenameBox.Text.Trim();
        if (newName.Length == 0 || string.Equals(newName, oldName, StringComparison.Ordinal))
        {
            return;
        }

        if (index.Categories.Contains(newName, StringComparer.OrdinalIgnoreCase))
        {
            MessageBox.Show("同じ名前の分類がすでにあります。", "分類の管理");
            return;
        }

        index.Categories.RemoveAll(c => string.Equals(c, oldName, StringComparison.OrdinalIgnoreCase));
        index.Categories.Add(newName);
        foreach (var manual in index.Overrides.Values)
        {
            if (string.Equals(manual.Category, oldName, StringComparison.OrdinalIgnoreCase))
            {
                manual.Category = newName;
            }
        }

        foreach (var assignment in index.FolderSettings.Values)
        {
            if (string.Equals(assignment.Category, oldName, StringComparison.OrdinalIgnoreCase))
            {
                assignment.Category = newName;
            }
        }

        changed = true;
        RefreshList();
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (CategoryList.SelectedItem is not string name)
        {
            return;
        }

        index.Categories.RemoveAll(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase));
        foreach (var manual in index.Overrides.Values)
        {
            if (string.Equals(manual.Category, name, StringComparison.OrdinalIgnoreCase))
            {
                manual.Category = null;
            }
        }

        foreach (var assignment in index.FolderSettings.Values)
        {
            if (string.Equals(assignment.Category, name, StringComparison.OrdinalIgnoreCase))
            {
                assignment.Category = null;
            }
        }

        changed = true;
        RefreshList();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => DialogResult = changed;
}
