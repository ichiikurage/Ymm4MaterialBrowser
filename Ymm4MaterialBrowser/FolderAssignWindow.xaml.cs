using System.Windows;
using System.Windows.Controls;

namespace Ymm4MaterialBrowser;

public partial class FolderAssignWindow : Window
{
    /// <summary>The assignment to store, or null to remove the folder's
    /// assignment. Only meaningful when DialogResult is true.</summary>
    public FolderAssignment? Result { get; private set; }

    // Same readable labels and codes as the detail pane's license
    // editors: pick from labels, never type the notation itself.
    private static readonly string[] RangeLabels = ["どこでも", "インターネット全般", "ニコニコ関連サービスのみ"];
    private static readonly string[] RangeCodes = ["A", "I", "N"];
    private static readonly string[] RequiredLabels = ["任意", "必須"];
    private static readonly string[] RequiredCodes = ["O", "R"];
    private static readonly string[] AllowanceLabels = ["OK", "要連絡", "NG"];
    private static readonly char[] AllowanceCodes = ['O', 'R', 'N'];

    private ComboBox[] LicenseEditorBoxes => [RangeBox, OyakoBox, KenriBox, MonetIndBox, MonetCorpBox, CommIndBox, CommCorpBox];

    public FolderAssignWindow(string folderPath, FolderAssignment? current, IEnumerable<string> categories)
    {
        InitializeComponent();
        FolderPathText.Text = folderPath;
        CategoryBox.ItemsSource = categories.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
        InitLicenseEditors();
        if (current is not null)
        {
            AuthorBox.Text = current.Author ?? "";
            ParentIdBox.Text = current.ParentId ?? "";
            CategoryBox.Text = current.Category ?? "";
            FillLicenseEditors(current.LicenseNotation);
        }
    }

    private void InitLicenseEditors()
    {
        foreach (var label in RangeLabels)
        {
            RangeBox.Items.Add(label);
        }

        foreach (var box in new[] { OyakoBox, KenriBox })
        {
            foreach (var label in RequiredLabels)
            {
                box.Items.Add(label);
            }
        }

        foreach (var box in new[] { MonetIndBox, MonetCorpBox, CommIndBox, CommCorpBox })
        {
            foreach (var label in AllowanceLabels)
            {
                box.Items.Add(label);
            }
        }
    }

    private void FillLicenseEditors(string? notation)
    {
        var parts = LicenseCode.Split(notation);
        if (parts is { } p)
        {
            RangeBox.SelectedIndex = Array.IndexOf(RangeCodes, p.Range);
            OyakoBox.SelectedIndex = Array.IndexOf(RequiredCodes, p.Oyako);
            KenriBox.SelectedIndex = Array.IndexOf(RequiredCodes, p.Kenri);
            MonetIndBox.SelectedIndex = Array.IndexOf(AllowanceCodes, p.MonetInd);
            MonetCorpBox.SelectedIndex = Array.IndexOf(AllowanceCodes, p.MonetCorp);
            CommIndBox.SelectedIndex = Array.IndexOf(AllowanceCodes, p.CommInd);
            CommCorpBox.SelectedIndex = Array.IndexOf(AllowanceCodes, p.CommCorp);
            LicenseNoteText.Text = $"表記: {notation}";
        }
        else if (!string.IsNullOrWhiteSpace(notation))
        {
            LicenseNoteText.Text = $"表記: {notation} / 解釈できない形式です。項目を選ぶと上書きされます";
        }
    }

    /// <summary>Composes the assigned notation. Returns false when only
    /// some editors are selected; notation is null when every editor is
    /// unselected (no license assignment).</summary>
    private bool TryComposeLicense(out string? notation)
    {
        notation = null;
        var selected = LicenseEditorBoxes.Count(b => b.SelectedIndex >= 0);
        if (selected == 0)
        {
            return true;
        }

        if (selected < LicenseEditorBoxes.Length)
        {
            return false;
        }

        notation = LicenseCode.Compose(
            RangeCodes[RangeBox.SelectedIndex],
            RequiredCodes[OyakoBox.SelectedIndex],
            RequiredCodes[KenriBox.SelectedIndex],
            AllowanceCodes[MonetIndBox.SelectedIndex],
            AllowanceCodes[MonetCorpBox.SelectedIndex],
            AllowanceCodes[CommIndBox.SelectedIndex],
            AllowanceCodes[CommCorpBox.SelectedIndex]);
        return true;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!TryComposeLicense(out var license))
        {
            LicenseNoteText.Text = "ライセンスは未選択の項目があります。全項目を選ぶか、全て未選択にしてください。";
            return;
        }

        var author = AuthorBox.Text.Trim();
        var parentId = ParentIdBox.Text.Trim();
        var category = CategoryBox.Text.Trim();
        Result = author.Length == 0 && parentId.Length == 0 && category.Length == 0 && license is null
            ? null
            : new FolderAssignment
            {
                Author = author.Length == 0 ? null : author,
                ParentId = parentId.Length == 0 ? null : parentId,
                Category = category.Length == 0 ? null : category,
                LicenseNotation = license,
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
