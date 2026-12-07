using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Ymm4MaterialBrowser;

public partial class MainView : UserControl
{
    private readonly IndexData index;
    private readonly List<MaterialItem> allItems = [];
    private readonly CollectionViewSource viewSource = new();
    private Point dragStartPoint;
    private MaterialItem? pendingSingleSelect;
    private bool dragPerformed;
    private readonly System.Windows.Media.MediaPlayer player = new();
    private MaterialItem? selectedItem;
    private string? filterFolderPath;
    private readonly System.Collections.ObjectModel.ObservableCollection<FolderNode> folderTreeRoots = [];

    private const string AllCategoriesLabel = "すべての分類";
    private const string UncategorizedLabel = "分類なし";

    public MainView()
    {
        InitializeComponent();
        DataContext = new MainViewModel();

        index = IndexStore.Load();
        if (!index.AlwaysUsedParentIds.Contains("nc236011", StringComparer.OrdinalIgnoreCase))
        {
            index.AlwaysUsedParentIds.Add("nc236011");
            IndexStore.Save(index);
        }

        // The default categories are always present in the dropdowns,
        // even when the user already has categories of their own.
        var defaultCategories = new[] { "画像", "音声", "動画", "その他", "立ち絵" };
        var categoriesChanged = false;
        foreach (var category in defaultCategories)
        {
            if (!index.Categories.Contains(category, StringComparer.OrdinalIgnoreCase))
            {
                index.Categories.Add(category);
                categoriesChanged = true;
            }
        }

        if (categoriesChanged)
        {
            IndexStore.Save(index);
        }

        viewSource.Source = allItems;
        viewSource.Filter += (_, e) =>
        {
            if (e.Item is not MaterialItem item)
            {
                e.Accepted = false;
                return;
            }

            if (UntaggedOnlyCheckBox?.IsChecked == true && GetTagIds(item).Count > 0)
            {
                e.Accepted = false;
                return;
            }

            if (FavoritesOnlyCheckBox?.IsChecked == true && !item.IsFavorite)
            {
                e.Accepted = false;
                return;
            }

            if (CategoryFilterBox?.SelectedItem is string categoryFilter
                && categoryFilter != AllCategoriesLabel)
            {
                var matches = categoryFilter == UncategorizedLabel
                    ? !item.HasOwnCategory
                    : string.Equals(item.EffectiveCategory, categoryFilter, StringComparison.OrdinalIgnoreCase);
                if (!matches)
                {
                    e.Accepted = false;
                    return;
                }
            }

            if (UsedOnlyCheckBox?.IsChecked == true && !item.IsUsed)
            {
                e.Accepted = false;
                return;
            }

            if (filterFolderPath is not null)
            {
                var dir = Path.GetDirectoryName(item.FullPath) ?? "";
                var inFolder = string.Equals(dir, filterFolderPath, StringComparison.OrdinalIgnoreCase)
                               || dir.StartsWith(filterFolderPath.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                                   StringComparison.OrdinalIgnoreCase);
                if (!inFolder)
                {
                    e.Accepted = false;
                    return;
                }
            }

            var keyword = SearchBox?.Text?.Trim() ?? "";
            e.Accepted = keyword.Length == 0
                         || item.FileName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                         || item.DisplayName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                         || (item.EffectiveAuthor?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false)
                         || (item.EffectiveCategory?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false)
                         || GetTags(item).Any(t => t.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        };
        MaterialList.ItemsSource = viewSource.View;
        FolderTree.ItemsSource = folderTreeRoots;
        InitLicenseEditors();

        Rescan();

        var timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(3),
        };
        timer.Tick += (_, _) => RefreshUsedState();
        timer.Start();
    }

    private HashSet<string> lastUsedNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Polls the YMM4 timeline and updates the in-use highlight,
    /// the strictest-license summary and (if enabled) the in-use filter.</summary>
    private bool usedScanRunning;

    private async void RefreshUsedState()
    {
        if (usedScanRunning)
        {
            return;
        }

        // Capturing the item list touches WPF window objects, so it
        // happens here on the UI thread; only the heavy scan moves to
        // a background thread. (Reading Application.Current.Windows
        // from a background thread throws, and the scan's catch-all
        // would silently return an empty set every time.)
        var items = TimelineMonitor.CaptureTimelineItems();
        if (items is null)
        {
            return;
        }

        usedScanRunning = true;
        try
        {
            var used = await Task.Run(() => TimelineMonitor.ScanUsedFileNames(items));
            if (used.SetEquals(lastUsedNames))
            {
                return;
            }

            lastUsedNames = used;
            ApplyUsedState();
        }
        catch (Exception)
        {
            // Keep the previous state when a scan fails.
        }
        finally
        {
            usedScanRunning = false;
        }
    }

    private void ApplyUsedState()
    {
        foreach (var item in allItems)
        {
            item.IsUsed = item.ForceUsed
                          || lastUsedNames.Contains(item.FileName)
                          || (item.EffectiveParentId is not null
                              && index.AlwaysUsedParentIds.Contains(item.EffectiveParentId, StringComparer.OrdinalIgnoreCase));
        }

        var summary = LicenseCode.StrictestSummary(
            allItems.Where(i => i.IsUsed).Select(i => i.EffectiveLicenseNotation));
        StrictestText.Text = summary is null
            ? ""
            : $"使用中素材の最厳条件: {summary}";

        if (UsedOnlyCheckBox?.IsChecked == true)
        {
            viewSource.View.Refresh();
        }
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (!index.Folders.Contains(dialog.FolderName, StringComparer.OrdinalIgnoreCase))
        {
            index.Folders.Add(dialog.FolderName);
            IndexStore.Save(index);
        }

        Rescan();
    }

    private void Rescan_Click(object sender, RoutedEventArgs e) => Rescan();

    private void Rescan()
    {
        // Incremental: items whose file stamp is unchanged keep their
        // existing instance, so generated thumbnails survive a rescan.
        var previous = allItems.ToDictionary(i => i.FullPath, StringComparer.OrdinalIgnoreCase);
        allItems.Clear();

        foreach (var folder in index.Folders)
        {
            if (!Directory.Exists(folder))
            {
                continue;
            }

            foreach (var path in EnumerateFilesSafe(folder))
            {
                if (!FilenameParser.IsTargetExtension(Path.GetExtension(path)))
                {
                    continue;
                }

                var info = new FileInfo(path);
                if (previous.TryGetValue(path, out var old)
                    && old.FileLastWriteTicks == info.LastWriteTimeUtc.Ticks
                    && old.FileLength == info.Length)
                {
                    ApplyAssignment(old);
                    allItems.Add(old);
                    continue;
                }

                var item = FilenameParser.Parse(path);
                item.FileLastWriteTicks = info.LastWriteTimeUtc.Ticks;
                item.FileLength = info.Length;
                item.IsFavorite = index.Favorites.Contains(path);
                if (index.Overrides.TryGetValue(path, out var manual))
                {
                    item.ParentId = manual.ParentId;
                    item.ManualLicenseNotation = manual.LicenseNotation;
                    item.Title = manual.Title;
                    item.Author = manual.Author;
                    item.Memo = manual.Memo;
                    item.Category = manual.Category;
                }

                ApplyAssignment(item);
                allItems.Add(item);
            }
        }

        allItems.Sort((a, b) => string.Compare(a.FileName, b.FileName, StringComparison.OrdinalIgnoreCase));
        ApplyBuiltinMaterials();
        RefreshFolderTree();
        RefreshTagSuggestions();
        RefreshCategoryUi();
        viewSource.View.Refresh();
        StatusText.Text = index.Folders.Count == 0
            ? "フォルダを追加してください。"
            : $"{allItems.Count} 件の素材 / 登録フォルダ {index.Folders.Count} 件";
    }

    private static IEnumerable<string> EnumerateFilesSafe(string folder)
    {
        // Skip directories that cannot be read instead of failing the scan.
        var pending = new Stack<string>();
        pending.Push(folder);

        while (pending.Count > 0)
        {
            var current = pending.Pop();

            string[] files = [];
            string[] subDirs = [];
            try
            {
                files = Directory.GetFiles(current);
                subDirs = Directory.GetDirectories(current);
            }
            catch (UnauthorizedAccessException)
            {
            }
            catch (IOException)
            {
            }

            foreach (var file in files)
            {
                yield return file;
            }

            foreach (var dir in subDirs)
            {
                pending.Push(dir);
            }
        }
    }

    private void MaterialList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (selectedItem is not null)
        {
            selectedItem.PropertyChanged -= SelectedItem_PropertyChanged;
        }

        selectedItem = MaterialList.SelectedItem as MaterialItem;
        player.Stop();
        VideoPreview.Stop();
        VideoPreview.Source = null;
        VideoPreview.Visibility = Visibility.Collapsed;
        PreviewImage.Visibility = Visibility.Visible;

        if (selectedItem is null)
        {
            PreviewImage.Source = null;
            DetailName.Text = "";
            ParentIdBox.Text = "";
            TitleBox.Text = "";
            AuthorBox.Text = "";
            CategoryBox.Text = "";
            MemoBox.Text = "";
            FillLicenseEditors(null);
            TitleAutoText.Text = "";
            AuthorAutoText.Text = "";
            ParentIdAutoText.Text = "";
            CategoryAutoText.Text = "";
            DetailPath.Text = "";
            RefreshDetailTags();
            UpdateFavoriteButton();
            UpdateAlwaysUsedCheckBox();
            return;
        }

        PreviewImage.Source = selectedItem.Kind switch
        {
            MaterialKind.Image => LoadFullImage(selectedItem.FullPath),
            // Before playback, show the captured frame instead of a black box.
            MaterialKind.Video => selectedItem.Thumbnail,
            _ => null,
        };

        if (selectedItem.Kind == MaterialKind.Video)
        {
            selectedItem.PropertyChanged += SelectedItem_PropertyChanged;
            VideoPreview.Source = new Uri(selectedItem.FullPath);
        }
        DetailName.Text = selectedItem.FileName;
        ParentIdBox.Text = selectedItem.ParentId ?? "";
        TitleBox.Text = selectedItem.Title ?? selectedItem.ParsedTitle ?? "";
        AuthorBox.Text = selectedItem.EffectiveAuthor ?? "";
        CategoryBox.Text = selectedItem.EffectiveCategory;
        MemoBox.Text = selectedItem.Memo ?? "";
        FillLicenseEditors(selectedItem);
        UpdateTitleAuto(selectedItem);
        UpdateAuthorAuto(selectedItem);
        DetailPath.Text = selectedItem.IsBuiltin ? "固定素材" : selectedItem.FullPath;
        RefreshDetailTags();
        UpdateFavoriteButton();
        UpdateAlwaysUsedCheckBox();
    }

    // --- Manual override of parsed ID / license (index only, files untouched) ---

    private void SaveOverride_Click(object sender, RoutedEventArgs e)
    {
        if (selectedItem is null)
        {
            return;
        }

        var parentId = ParentIdBox.Text.Trim();
        var title = TitleBox.Text.Trim();
        var author = AuthorBox.Text.Trim();
        var category = CategoryBox.Text.Trim();
        var memo = MemoBox.Text.Trim();

        var licenseNote = "";
        if (TryComposeFromEditors(out var composed))
        {
            // A composed value identical to what the folder assignment
            // or the file name already provides is not frozen as a
            // manual value.
            var autoLicense = selectedItem.AssignedLicenseNotation ?? selectedItem.LicenseNotation;
            selectedItem.ManualLicenseNotation = string.Equals(
                composed, autoLicense, StringComparison.OrdinalIgnoreCase)
                ? null
                : composed;
        }
        else
        {
            licenseNote = " / ライセンスは未選択の項目があるため変更していません";
        }

        selectedItem.ParentId = parentId.Length == 0 ? null : parentId;
        selectedItem.Title = title.Length == 0
                             || string.Equals(title, selectedItem.ParsedTitle, StringComparison.Ordinal)
            ? null
            : title;
        var autoAuthor = !string.IsNullOrWhiteSpace(selectedItem.AssignedAuthor)
            ? selectedItem.AssignedAuthor
            : selectedItem.ParsedAuthor;
        selectedItem.Author = author.Length == 0
                              || string.Equals(author, autoAuthor, StringComparison.Ordinal)
            ? null
            : author;
        selectedItem.Category = category.Length == 0 ? null : category;
        selectedItem.Memo = memo.Length == 0 ? null : memo;
        index.Overrides[selectedItem.FullPath] = new MaterialOverride
        {
            ParentId = selectedItem.ParentId,
            LicenseNotation = selectedItem.ManualLicenseNotation,
            Title = selectedItem.Title,
            Author = selectedItem.Author,
            Memo = selectedItem.Memo,
            Category = selectedItem.Category,
        };
        if (selectedItem.Category is not null
            && !index.Categories.Contains(selectedItem.Category, StringComparer.OrdinalIgnoreCase))
        {
            index.Categories.Add(selectedItem.Category);
        }

        IndexStore.Save(index);
        FillLicenseEditors(selectedItem);
        UpdateTitleAuto(selectedItem);
        UpdateAuthorAuto(selectedItem);
        RefreshCategoryUi();
        viewSource.View.Refresh();
        StatusText.Text = $"詳細を保存しました: {selectedItem.FileName}{licenseNote}";
    }

    // --- License editors: pick from readable labels, never type the code ---

    private static readonly string[] RangeLabels = ["どこでも", "インターネット全般", "ニコニコ関連サービスのみ"];
    private static readonly string[] RangeCodes = ["A", "I", "N"];
    private static readonly string[] RequiredLabels = ["任意", "必須"];
    private static readonly string[] RequiredCodes = ["O", "R"];
    private static readonly string[] AllowanceLabels = ["OK", "要連絡", "NG"];
    private static readonly char[] AllowanceCodes = ['O', 'R', 'N'];

    private bool fillingLicenseEditors;

    private ComboBox[] LicenseEditorBoxes => [RangeBox, OyakoBox, KenriBox, MonetIndBox, MonetCorpBox, CommIndBox, CommCorpBox];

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

    private void FillLicenseEditors(MaterialItem? item)
    {
        fillingLicenseEditors = true;
        var parts = item is null ? null : LicenseCode.Split(item.EffectiveLicenseNotation);
        if (parts is { } p)
        {
            SelectByCode(RangeBox, RangeCodes, p.Range);
            SelectByCode(OyakoBox, RequiredCodes, p.Oyako);
            SelectByCode(KenriBox, RequiredCodes, p.Kenri);
            SelectByCode(MonetIndBox, AllowanceCodes, p.MonetInd);
            SelectByCode(MonetCorpBox, AllowanceCodes, p.MonetCorp);
            SelectByCode(CommIndBox, AllowanceCodes, p.CommInd);
            SelectByCode(CommCorpBox, AllowanceCodes, p.CommCorp);
        }
        else
        {
            foreach (var box in LicenseEditorBoxes)
            {
                box.SelectedIndex = -1;
            }
        }

        fillingLicenseEditors = false;
        UpdateLicenseRawText(item?.EffectiveLicenseNotation);
        if (item is not null
            && string.IsNullOrWhiteSpace(item.ManualLicenseNotation)
            && !string.IsNullOrWhiteSpace(item.AssignedLicenseNotation)
            && LicenseCode.Split(item.AssignedLicenseNotation) is not null)
        {
            LicenseRawText.Text = $"表記: {item.AssignedLicenseNotation} / フォルダの割り当て";
        }
    }

    private static void SelectByCode<T>(ComboBox box, T[] codes, T code)
    {
        var index = Array.IndexOf(codes, code);
        box.SelectedIndex = index;
    }

    /// <summary>Composes the notation from the editors. Returns false when
    /// some (but not all) editors are unselected; notation is then null only
    /// when every editor is unselected (meaning "no license").</summary>
    private bool TryComposeFromEditors(out string? notation)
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

    private void LicenseEditor_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (fillingLicenseEditors)
        {
            return;
        }

        var complete = TryComposeFromEditors(out var composed);
        UpdateLicenseRawText(complete ? composed : null, partial: !complete);
    }

    private void UpdateLicenseRawText(string? notation, bool partial = false)
    {
        if (partial)
        {
            LicenseRawText.Text = "表記: 未選択の項目があります";
        }
        else if (notation is null)
        {
            LicenseRawText.Text = selectedItem is not null
                                      && !string.IsNullOrWhiteSpace(selectedItem.EffectiveLicenseNotation)
                                      && LicenseCode.Split(selectedItem.EffectiveLicenseNotation) is null
                ? $"表記: {selectedItem.EffectiveLicenseNotation} / 解釈できない形式です。項目を選ぶと上書きされます"
                : "";
        }
        else
        {
            LicenseRawText.Text = $"表記: {notation}";
        }
    }

    /// <summary>Shows the work title auto-extracted from a Commons-style
    /// file name while no manual title is set.</summary>
    private void UpdateTitleAuto(MaterialItem item)
    {
        TitleAutoText.Text = string.IsNullOrWhiteSpace(item.Title)
                             && !string.IsNullOrWhiteSpace(item.ParsedTitle)
            ? $"ファイル名から自動取得: {item.ParsedTitle}"
            : "";
    }

    /// <summary>Shows where the effective author comes from while no
    /// manual author is set: the folder assignment wins over the file
    /// name's @ segment.</summary>
    private void UpdateAuthorAuto(MaterialItem item)
    {
        AuthorAutoText.Text = !string.IsNullOrWhiteSpace(item.Author)
            ? ""
            : !string.IsNullOrWhiteSpace(item.AssignedAuthor)
                ? $"フォルダの割り当て: {item.AssignedAuthor}"
                : !string.IsNullOrWhiteSpace(item.ParsedAuthor)
                    ? $"ファイル名から自動取得: {item.ParsedAuthor}"
                    : "";
        ParentIdAutoText.Text = item.ParentId is null && item.AssignedParentId is not null
            ? $"フォルダの割り当て: {item.AssignedParentId}"
            : "";
        CategoryAutoText.Text = !string.IsNullOrWhiteSpace(item.Category)
            ? ""
            : !string.IsNullOrWhiteSpace(item.AssignedCategory)
                ? $"フォルダの割り当て: {item.AssignedCategory}"
                : "";
    }

    private void ResetOverride_Click(object sender, RoutedEventArgs e)
    {
        if (selectedItem is null)
        {
            return;
        }

        index.Overrides.Remove(selectedItem.FullPath);
        IndexStore.Save(index);

        var parsed = FilenameParser.Parse(selectedItem.FullPath);
        selectedItem.ParentId = parsed.ParentId;
        selectedItem.LicenseNotation = parsed.LicenseNotation;
        selectedItem.ManualLicenseNotation = null;
        selectedItem.ParsedTitle = parsed.ParsedTitle;
        selectedItem.ParsedAuthor = parsed.ParsedAuthor;
        selectedItem.Title = null;
        selectedItem.Author = null;
        selectedItem.Category = null;
        selectedItem.Memo = null;
        ParentIdBox.Text = selectedItem.ParentId ?? "";
        TitleBox.Text = selectedItem.ParsedTitle ?? "";
        AuthorBox.Text = selectedItem.EffectiveAuthor ?? "";
        CategoryBox.Text = selectedItem.EffectiveCategory;
        MemoBox.Text = "";
        FillLicenseEditors(selectedItem);
        UpdateTitleAuto(selectedItem);
        UpdateAuthorAuto(selectedItem);
        StatusText.Text = $"ファイル名の解析値に戻しました: {selectedItem.FileName}";
    }

    // --- Manual tagging (stored only in the index, never in files) ---

    private List<string> GetTagIds(MaterialItem item)
        => index.TagAssignments.TryGetValue(item.FullPath, out var ids) ? ids : [];

    private List<TagDef> GetTags(MaterialItem item)
        => GetTagIds(item)
            .Select(id => index.Tags.FirstOrDefault(t => t.Id == id))
            .Where(t => t is not null)
            .Cast<TagDef>()
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private void RefreshDetailTags()
    {
        TagChips.ItemsSource = selectedItem is null ? null : GetTags(selectedItem);
    }

    private void RefreshTagSuggestions()
    {
        TagInput.ItemsSource = index.Tags
            .OrderByDescending(t => t.IsPinned)
            .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .Select(t => t.Name)
            .ToList();
    }

    /// <summary>Applies the registered folder's assignment to an item.</summary>
    private void ApplyAssignment(MaterialItem item)
    {
        var assignment = FolderAssignments.Resolve(index.FolderSettings, item.FullPath);
        item.AssignedParentId = assignment?.ParentId;
        item.AssignedAuthor = assignment?.Author;
        item.AssignedCategory = assignment?.Category;
        item.AssignedLicenseNotation = assignment?.LicenseNotation;
    }

    /// <summary>Rebuilds the category filter and the detail pane's
    /// category choices from the user's category list plus the categories
    /// actually in use.</summary>
    private void RefreshCategoryUi()
    {
        var knownCount = index.Categories.Count;
        var inUse = allItems
            .Select(item => item.EffectiveCategory)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c!)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var category in inUse)
        {
            if (!index.Categories.Contains(category, StringComparer.OrdinalIgnoreCase))
            {
                index.Categories.Add(category);
            }
        }

        if (index.Categories.Count != knownCount)
        {
            IndexStore.Save(index);
        }

        var selected = CategoryFilterBox?.SelectedItem as string ?? AllCategoriesLabel;
        if (CategoryFilterBox is not null)
        {
            CategoryFilterBox.ItemsSource = new[] { AllCategoriesLabel }
                .Concat(index.Categories.OrderBy(c => c, StringComparer.OrdinalIgnoreCase))
                .Concat([UncategorizedLabel])
                .ToList();
            CategoryFilterBox.SelectedItem = CategoryFilterBox.ItemsSource is System.Collections.IList list
                                             && list.Contains(selected)
                ? selected
                : AllCategoriesLabel;
        }

        if (CategoryBox is not null)
        {
            var current = CategoryBox.Text;
            CategoryBox.ItemsSource = index.Categories
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
                .ToList();
            CategoryBox.Text = current;
        }
    }

    private void CategoryFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        viewSource.View?.Refresh();
    }

    private void AddTag_Click(object sender, RoutedEventArgs e)
    {
        var name = TagInput.Text.Trim();
        if (name.Length == 0)
        {
            return;
        }

        var tag = index.Tags.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))
                  ?? new TagDef { Name = name };
        if (!index.Tags.Contains(tag))
        {
            index.Tags.Add(tag);
        }

        foreach (var item in MaterialList.SelectedItems.Cast<MaterialItem>())
        {
            if (!index.TagAssignments.TryGetValue(item.FullPath, out var ids))
            {
                ids = [];
                index.TagAssignments[item.FullPath] = ids;
            }

            if (!ids.Contains(tag.Id))
            {
                ids.Add(tag.Id);
            }
        }

        IndexStore.Save(index);
        TagInput.Text = "";
        RefreshTagSuggestions();
        RefreshDetailTags();
        viewSource.View.Refresh();
    }

    private void TagInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            AddTag_Click(sender, e);
            e.Handled = true;
        }
    }

    private void RemoveTag_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: TagDef tag })
        {
            return;
        }

        foreach (var item in MaterialList.SelectedItems.Cast<MaterialItem>())
        {
            if (index.TagAssignments.TryGetValue(item.FullPath, out var ids))
            {
                ids.Remove(tag.Id);
            }
        }

        IndexStore.Save(index);
        RefreshDetailTags();
        viewSource.View.Refresh();
    }

    private void OpenTagManager_Click(object sender, RoutedEventArgs e)
    {
        var window = new TagManagerWindow(index, () =>
        {
            RefreshTagSuggestions();
            RefreshDetailTags();
            viewSource.View.Refresh();
        });
        window.ShowDialog();
    }

    private void FilterCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
        {
            viewSource.View.Refresh();
        }
    }

    // --- Folder tree (mirrors the on-disk structure) ---

    private void RefreshFolderTree()
    {
        folderTreeRoots.Clear();
        folderTreeRoots.Add(new FolderNode
        {
            Name = "すべて",
            FullPath = null,
            Count = allItems.Count,
        });

        foreach (var rootPath in index.Folders)
        {
            if (!Directory.Exists(rootPath))
            {
                continue;
            }

            var rootNode = new FolderNode
            {
                Name = Path.GetFileName(rootPath.TrimEnd(Path.DirectorySeparatorChar)),
                FullPath = rootPath,
                IsRoot = true,
            };
            if (rootNode.Name.Length == 0)
            {
                rootNode.Name = rootPath;
            }

            var byPath = new Dictionary<string, FolderNode>(StringComparer.OrdinalIgnoreCase)
            {
                [rootPath] = rootNode,
            };

            foreach (var item in allItems)
            {
                var dir = Path.GetDirectoryName(item.FullPath);
                if (dir is null || !IsUnder(dir, rootPath))
                {
                    continue;
                }

                var node = EnsureNode(byPath, rootNode, rootPath, dir);
                node.DirectCount++;
            }

            ComputeCounts(rootNode);
            SortChildren(rootNode);
            folderTreeRoots.Add(rootNode);
        }

        if (filterFolderPath is not null && !Directory.Exists(filterFolderPath))
        {
            filterFolderPath = null;
        }
    }

    private static bool IsUnder(string dir, string root)
        => string.Equals(dir, root, StringComparison.OrdinalIgnoreCase)
           || dir.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
               StringComparison.OrdinalIgnoreCase);

    private static FolderNode EnsureNode(
        Dictionary<string, FolderNode> byPath, FolderNode rootNode, string rootPath, string dir)
    {
        if (byPath.TryGetValue(dir, out var existing))
        {
            return existing;
        }

        var parentDir = Path.GetDirectoryName(dir);
        var parent = parentDir is not null && IsUnder(parentDir, rootPath)
            ? EnsureNode(byPath, rootNode, rootPath, parentDir)
            : rootNode;

        var node = new FolderNode
        {
            Name = Path.GetFileName(dir),
            FullPath = dir,
        };
        parent.Children.Add(node);
        byPath[dir] = node;
        return node;
    }

    private static int ComputeCounts(FolderNode node)
    {
        var total = node.DirectCount;
        foreach (var child in node.Children)
        {
            total += ComputeCounts(child);
        }

        node.Count = total;
        return total;
    }

    private static void SortChildren(FolderNode node)
    {
        var sorted = node.Children.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
        node.Children.Clear();
        foreach (var child in sorted)
        {
            node.Children.Add(child);
            SortChildren(child);
        }
    }

    private void FolderTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        filterFolderPath = (e.NewValue as FolderNode)?.FullPath;
        if (IsLoaded)
        {
            viewSource.View.Refresh();
        }
    }

    private void FolderTree_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        // WPF trees do not select on right-click by default; select the node
        // under the cursor so the context menu acts on the intended folder.
        var item = FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject);
        if (item is not null)
        {
            item.IsSelected = true;
            item.Focus();
        }
    }

    private void EditFolderAssignment_Click(object sender, RoutedEventArgs e)
    {
        if (FolderTree.SelectedItem is not FolderNode node || node.FullPath is null)
        {
            StatusText.Text = "割り当てを編集するフォルダをツリーで選んでください。";
            return;
        }

        index.FolderSettings.TryGetValue(node.FullPath, out var current);
        var window = new FolderAssignWindow(node.FullPath, current, index.Categories)
        {
            Owner = Window.GetWindow(this),
        };
        if (window.ShowDialog() != true)
        {
            return;
        }

        if (window.Result is null)
        {
            index.FolderSettings.Remove(node.FullPath);
            StatusText.Text = $"フォルダの割り当てを消しました: {node.FullPath}";
        }
        else
        {
            index.FolderSettings[node.FullPath] = window.Result;
            if (!string.IsNullOrWhiteSpace(window.Result.Category)
                && !index.Categories.Contains(window.Result.Category, StringComparer.OrdinalIgnoreCase))
            {
                index.Categories.Add(window.Result.Category);
            }

            StatusText.Text = $"フォルダの割り当てを保存しました: {node.FullPath}";
        }

        IndexStore.Save(index);
        Rescan();
    }

    private void OpenCategoryManager_Click(object sender, RoutedEventArgs e)
    {
        var window = new CategoryManagerWindow(index)
        {
            Owner = Window.GetWindow(this),
        };
        if (window.ShowDialog() == true)
        {
            IndexStore.Save(index);
            Rescan();
            StatusText.Text = "分類を更新しました。";
        }
    }

    private void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        if (FolderTree.SelectedItem is not FolderNode node || node.FullPath is null)
        {
            StatusText.Text = "解除するフォルダをツリーで選んでください。";
            return;
        }

        if (!node.IsRoot)
        {
            StatusText.Text = "登録を解除できるのはツリー最上位の登録フォルダだけです。";
            return;
        }

        index.Folders.RemoveAll(f => string.Equals(f, node.FullPath, StringComparison.OrdinalIgnoreCase));
        foreach (var key in index.FolderSettings.Keys
                     .Where(k => string.Equals(k, node.FullPath, StringComparison.OrdinalIgnoreCase)
                                 || FolderAssignments.IsUnder(k, node.FullPath))
                     .ToList())
        {
            index.FolderSettings.Remove(key);
        }

        IndexStore.Save(index);

        if (filterFolderPath is not null && IsUnder(filterFolderPath, node.FullPath))
        {
            filterFolderPath = null;
        }

        Rescan();
        StatusText.Text = $"フォルダ登録を解除しました: {node.FullPath}";
    }

    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (selectedItem is null)
        {
            return;
        }

        selectedItem.IsFavorite = !selectedItem.IsFavorite;
        if (selectedItem.IsFavorite)
        {
            index.Favorites.Add(selectedItem.FullPath);
        }
        else
        {
            index.Favorites.Remove(selectedItem.FullPath);
        }

        IndexStore.Save(index);
        UpdateFavoriteButton();
        viewSource.View.Refresh();
    }

    private void AlwaysUsedCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (selectedItem is { IsUserVirtual: true })
        {
            var id = selectedItem.FullPath["virtual:".Length..];
            var def = index.VirtualMaterials.FirstOrDefault(d => d.Id == id);
            if (def is not null)
            {
                def.AlwaysUsed = AlwaysUsedCheckBox.IsChecked == true;
                selectedItem.ForceUsed = def.AlwaysUsed;
                IndexStore.Save(index);
                ApplyUsedState();
            }

            return;
        }

        if (selectedItem?.EffectiveParentId is not { } parentId)
        {
            return;
        }

        if (AlwaysUsedCheckBox.IsChecked == true)
        {
            if (!index.AlwaysUsedParentIds.Contains(parentId, StringComparer.OrdinalIgnoreCase))
            {
                index.AlwaysUsedParentIds.Add(parentId);
            }
        }
        else
        {
            index.AlwaysUsedParentIds.RemoveAll(
                id => string.Equals(id, parentId, StringComparison.OrdinalIgnoreCase));
        }

        IndexStore.Save(index);
        ApplyUsedState();
    }

    private void UpdateAlwaysUsedCheckBox()
    {
        AlwaysUsedCheckBox.IsEnabled = selectedItem is not null
                                       && (selectedItem.IsUserVirtual || selectedItem.EffectiveParentId is not null);
        AlwaysUsedCheckBox.IsChecked = selectedItem is not null
                                       && (selectedItem.ForceUsed
                                           || (selectedItem.EffectiveParentId is { } parentId
                                               && index.AlwaysUsedParentIds.Contains(parentId, StringComparer.OrdinalIgnoreCase)));
        DeleteVirtualButton.Visibility = selectedItem is { IsUserVirtual: true }
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void UpdateFavoriteButton()
    {
        FavoriteButton.Content = selectedItem is { IsFavorite: true } ? "★ お気に入り" : "☆ お気に入り";
        FavoriteButton.IsEnabled = selectedItem is not null;
    }

    private static System.Windows.Media.Imaging.BitmapImage? LoadFullImage(string path)
    {
        try
        {
            var image = new System.Windows.Media.Imaging.BitmapImage();
            image.BeginInit();
            image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void SelectedItem_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // The video frame capture finishes asynchronously; swap it in as the
        // still preview while this item is selected and not playing.
        if (e.PropertyName == nameof(MaterialItem.Thumbnail)
            && selectedItem is { Kind: MaterialKind.Video } item
            && ReferenceEquals(sender, item)
            && VideoPreview.Visibility != Visibility.Visible)
        {
            PreviewImage.Source = item.Thumbnail;
        }
    }

    private void VideoPreview_MediaOpened(object sender, RoutedEventArgs e)
    {
        // Prime the first frame so the element does not stay black. Playback
        // is immediately paused; the still frame remains visible instead.
        if (VideoPreview.Visibility != Visibility.Visible)
        {
            VideoPreview.Play();
            VideoPreview.Pause();
            VideoPreview.Position = TimeSpan.Zero;
        }
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (selectedItem is { Kind: MaterialKind.Audio })
        {
            player.Open(new Uri(selectedItem.FullPath));
            player.Play();
        }
        else if (selectedItem is { Kind: MaterialKind.Video })
        {
            PreviewImage.Visibility = Visibility.Collapsed;
            VideoPreview.Visibility = Visibility.Visible;
            VideoPreview.Play();
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        player.Stop();
        VideoPreview.Stop();

        if (selectedItem is { Kind: MaterialKind.Video })
        {
            VideoPreview.Visibility = Visibility.Collapsed;
            PreviewImage.Visibility = Visibility.Visible;
            PreviewImage.Source = selectedItem.Thumbnail;
        }
    }

    private void CopyParentIds_Click(object sender, RoutedEventArgs e)
    {
        var ids = MaterialList.SelectedItems
            .Cast<MaterialItem>()
            .Select(item => item.EffectiveParentId)
            .Where(id => id is not null)
            .Distinct()
            .ToList();

        if (ids.Count > 0)
        {
            Clipboard.SetText(string.Join(Environment.NewLine, ids));
            StatusText.Text = $"親作品IDを {ids.Count} 件コピーしました。";
        }
    }

    private void CopyPaths_Click(object sender, RoutedEventArgs e)
    {
        var paths = MaterialList.SelectedItems
            .Cast<MaterialItem>()
            .Where(item => !item.IsBuiltin)
            .Select(item => item.FullPath)
            .ToList();

        if (paths.Count > 0)
        {
            Clipboard.SetText(string.Join(Environment.NewLine, paths));
            StatusText.Text = $"パスを {paths.Count} 件コピーしました。";
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (selectedItem is null || selectedItem.IsBuiltin)
        {
            return;
        }

        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{selectedItem.FullPath}\"")
        {
            UseShellExecute = true,
        });
    }

    // --- Bulk parent-ID output for copy & paste ---

    private void OpenUsedIds_Click(object sender, RoutedEventArgs e)
    {
        var ids = CollectUsedParentIds();
        if (ids.Count == 0)
        {
            StatusText.Text = "使用中の素材がありません。";
            return;
        }

        var window = new UsedIdsWindow(string.Join(" ", ids))
        {
            Owner = Window.GetWindow(this),
        };
        window.ShowDialog();
    }

    private List<string> CollectUsedParentIds()
    {
        var ids = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in allItems)
        {
            if (item.IsUsed && item.EffectiveParentId is not null && seen.Add(item.EffectiveParentId))
            {
                ids.Add(item.EffectiveParentId);
            }
        }

        foreach (var id in index.AlwaysUsedParentIds)
        {
            if (seen.Add(id))
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    /// <summary>Fills blank fields of the YMM4 entry from its known data,
    /// and adds it as a fixed item when no scanned file carries its ID.</summary>
    private void ApplyBuiltinMaterials()
    {
        var entry = BuiltinMaterials.Ymm4;
        var existing = allItems
            .Where(i => string.Equals(i.ParentId, entry.ParentId, StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var item in existing)
        {
            item.Title ??= entry.Title;
            item.Author ??= entry.Author;
            item.Category ??= entry.Category;
            item.LicenseNotation ??= entry.LicenseNotation;
        }

        if (existing.Count == 0)
        {
            allItems.Insert(0, new MaterialItem(
                BuiltinMaterials.VirtualPath(entry.ParentId),
                MaterialKind.Other,
                entry.ParentId,
                entry.LicenseNotation)
            {
                Title = entry.Title,
                Author = entry.Author,
                Category = entry.Category,
                IsBuiltin = true,
            });
        }

        foreach (var def in index.VirtualMaterials)
        {
            var path = $"virtual:{def.Id}";
            var item = new MaterialItem(path, MaterialKind.Other, def.ParentId, null)
            {
                Title = def.Title,
                Author = def.Author,
                Category = def.Category,
                IsBuiltin = true,
                ForceUsed = def.AlwaysUsed,
            };

            if (index.Overrides.TryGetValue(path, out var manual))
            {
                item.ParentId = manual.ParentId;
                item.ManualLicenseNotation = manual.LicenseNotation;
                item.Title = manual.Title;
                item.Author = manual.Author;
                item.Memo = manual.Memo;
                item.Category = manual.Category;
            }

            allItems.Add(item);
        }
    }

    private void AddVirtual_Click(object sender, RoutedEventArgs e)
    {
        var window = new VirtualMaterialWindow { Owner = Window.GetWindow(this) };
        if (window.ShowDialog() == true && window.Result is { } def)
        {
            index.VirtualMaterials.Add(def);
            IndexStore.Save(index);
            Rescan();
            StatusText.Text = $"仮想素材を追加しました: {def.Title}";
        }
    }

    private void DeleteVirtual_Click(object sender, RoutedEventArgs e)
    {
        if (selectedItem is not { IsUserVirtual: true })
        {
            return;
        }

        var id = selectedItem.FullPath["virtual:".Length..];
        index.VirtualMaterials.RemoveAll(d => d.Id == id);
        index.Overrides.Remove(selectedItem.FullPath);
        index.TagAssignments.Remove(selectedItem.FullPath);
        IndexStore.Save(index);
        Rescan();
        StatusText.Text = "仮想素材を削除しました。";
    }

    private void OpenCredit_Click(object sender, RoutedEventArgs e)
    {
        var entries = allItems
            .Where(item => item.IsUsed)
            .Select(item => new CreditEntry(
                CreditTitleOf(item),
                item.EffectiveParentId,
                item.EffectiveAuthor,
                !string.IsNullOrWhiteSpace(item.EffectiveCategory)
                    ? item.EffectiveCategory
                    : item.Kind == MaterialKind.Other ? "その他" : item.KindDisplay,
                item.EffectiveLicenseNotation))
            .ToList();

        if (entries.Count == 0)
        {
            StatusText.Text = "使用中の素材がありません。";
            return;
        }

        var window = new CreditWindow(entries)
        {
            Owner = Window.GetWindow(this),
        };
        window.ShowDialog();
    }

    private static string CreditTitleOf(MaterialItem item)
    {
        if (!string.IsNullOrWhiteSpace(item.Title))
        {
            return item.Title;
        }

        if (!string.IsNullOrWhiteSpace(item.ParsedTitle))
        {
            return item.ParsedTitle;
        }

        return System.IO.Path.GetFileNameWithoutExtension(item.FileName);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded)
        {
            viewSource.View.Refresh();
        }
    }

    // --- Drag & drop to the YMM4 timeline (verified in stage 0) ---

    private void MaterialList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        dragStartPoint = e.GetPosition(this);
        pendingSingleSelect = null;
        dragPerformed = false;

        if (Keyboard.Modifiers != ModifierKeys.None)
        {
            return;
        }

        // Keep a multi-selection intact when an already-selected item is
        // pressed; collapse to that item on mouse-up only if no drag happened.
        var container = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (container is { IsSelected: true, DataContext: MaterialItem item })
        {
            pendingSingleSelect = item;
            e.Handled = true;
        }
    }

    private void MaterialList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (pendingSingleSelect is not null && !dragPerformed)
        {
            MaterialList.SelectedItem = pendingSingleSelect;
        }

        pendingSingleSelect = null;
        dragPerformed = false;
    }

    private void MaterialList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var currentPoint = e.GetPosition(this);
        if (Math.Abs(currentPoint.X - dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(currentPoint.Y - dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var selectedPaths = MaterialList.SelectedItems
            .Cast<MaterialItem>()
            .Select(item => item.FullPath)
            .Where(File.Exists)
            .ToList();

        if (selectedPaths.Count == 0)
        {
            return;
        }

        var files = new StringCollection();
        files.AddRange([.. selectedPaths]);

        var data = new DataObject();
        data.SetFileDropList(files);

        dragPerformed = true;
        DragDrop.DoDragDrop(MaterialList, data, DragDropEffects.Copy);
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }
}
