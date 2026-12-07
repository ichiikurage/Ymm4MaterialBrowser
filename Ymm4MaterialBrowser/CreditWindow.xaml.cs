using System.Windows;
using System.Windows.Controls;

namespace Ymm4MaterialBrowser;

public partial class CreditWindow: Window
{
private readonly List<CreditEntry> allEntries;

public CreditWindow(List<CreditEntry> usedEntries)
{
InitializeComponent();
allEntries = usedEntries;
Regenerate();
}

private void Option_Changed(object sender, RoutedEventArgs e) => Regenerate();

private void Option_Changed(object sender, SelectionChangedEventArgs e) => Regenerate();

private void Regenerate()
{
if (CreditTextBox is null)
{
return;
}

var entries = PatternBox.SelectedIndex == 1
? allEntries.Where(entry => entry.ParentId is null).ToList()
: allEntries;

var layout = LayoutBox.SelectedIndex switch
{
1 => CreditLayout.ByAuthor,
2 => CreditLayout.ByCategoryAuthorsOnly,
_ => CreditLayout.ByCategory,
};
var text = CreditText.Build(entries, layout, IncludeIdsBox.IsChecked == true);

var summary = LicenseCode.StrictestSummary(entries.Select(entry => entry.LicenseNotation));
if (summary is not null)
{
text += $"{Environment.NewLine}{Environment.NewLine}{Environment.NewLine}{summary}";
}

CreditTextBox.Text = text;
}

private void Copy_Click(object sender, RoutedEventArgs e)
{
if (!string.IsNullOrWhiteSpace(CreditTextBox.Text))
{
Clipboard.SetText(CreditTextBox.Text);
}
}

private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
