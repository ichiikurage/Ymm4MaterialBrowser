using System.Windows;
using System.Windows.Controls;

namespace Ymm4MaterialBrowser;

/// <summary>Tag rename, merge (notation-variant unification) and delete.
/// Assignments are updated for every material; the tag definitions and
/// assignments live only in the plugin index, never in material files.</summary>
public partial class TagManagerWindow : Window
{
    private readonly IndexData index;
    private readonly Action onChanged;

    public TagManagerWindow(IndexData index, Action onChanged)
    {
        InitializeComponent();
        this.index = index;
        this.onChanged = onChanged;
        RefreshLists();
    }

    private void RefreshLists()
    {
        TagList.ItemsSource = null;
        TagList.ItemsSource = index.Tags.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
        MergeTargetBox.ItemsSource = index.Tags.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .Select(t => t.Name).ToList();
    }

    private void TagList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TagList.SelectedItem is TagDef tag)
        {
            RenameBox.Text = tag.Name;
        }
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (TagList.SelectedItem is not TagDef tag)
        {
            return;
        }

        var newName = RenameBox.Text.Trim();
        if (newName.Length == 0 || string.Equals(newName, tag.Name, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (index.Tags.Any(t => t != tag && string.Equals(t.Name, newName, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show("その名前のタグがすでにあります。統合を使う場合はそちらを選んでください。", "タグ管理");
            return;
        }

        tag.Name = newName;
        IndexStore.Save(index);
        RefreshLists();
        onChanged();
    }

    private void Merge_Click(object sender, RoutedEventArgs e)
    {
        if (TagList.SelectedItem is not TagDef source)
        {
            return;
        }

        var targetName = MergeTargetBox.Text.Trim();
        var target = index.Tags.FirstOrDefault(t => string.Equals(t.Name, targetName, StringComparison.OrdinalIgnoreCase));
        if (target is null || target == source)
        {
            return;
        }

        foreach (var assignments in index.TagAssignments.Values)
        {
            if (assignments.Remove(source.Id) && !assignments.Contains(target.Id))
            {
                assignments.Add(target.Id);
            }
        }

        index.Tags.Remove(source);
        IndexStore.Save(index);
        RefreshLists();
        onChanged();
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (TagList.SelectedItem is not TagDef tag)
        {
            return;
        }

        foreach (var assignments in index.TagAssignments.Values)
        {
            assignments.Remove(tag.Id);
        }

        index.Tags.Remove(tag);
        IndexStore.Save(index);
        RefreshLists();
        onChanged();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
