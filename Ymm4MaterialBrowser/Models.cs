using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Ymm4MaterialBrowser;

public enum MaterialKind
{
    Image,
    Audio,
    Video,
    Other,
}

public sealed class MaterialItem : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    public MaterialItem(string fullPath, MaterialKind kind, string? parentId, string? licenseNotation)
    {
        FullPath = fullPath;
        Kind = kind;
        this.parentId = parentId;
        this.licenseNotation = licenseNotation;
    }

    public string FullPath { get; }

    public string FileName => System.IO.Path.GetFileName(FullPath);

    public MaterialKind Kind { get; }

    private string? parentId;
    private string? licenseNotation;

    /// <summary>Parent-work ID (e.g. nc12345). Starts as the value parsed
    /// from the file name; a manual override stored in the index wins.</summary>
    public string? ParentId
    {
        get => parentId;
        set
        {
            if (parentId != value)
            {
                parentId = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ParentIdDisplay));
            }
        }
    }

    /// <summary>License notation (e.g. I-O-O-OR-OR) parsed from the file
    /// name. Manual and folder-assigned notations live in their own
    /// properties; EffectiveLicenseNotation decides which one applies.</summary>
    public string? LicenseNotation
    {
        get => licenseNotation;
        set
        {
            if (licenseNotation != value)
            {
                licenseNotation = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>License notation set by hand for this material.</summary>
    public string? ManualLicenseNotation { get; set; }

    /// <summary>License notation inherited from the registered folder
    /// this material sits in, when the folder has one assigned.</summary>
    public string? AssignedLicenseNotation { get; set; }

    /// <summary>The license that actually applies: the manual notation
    /// first, then the folder assignment, then the file name.</summary>
    public string? EffectiveLicenseNotation =>
        !string.IsNullOrWhiteSpace(ManualLicenseNotation) ? ManualLicenseNotation
        : !string.IsNullOrWhiteSpace(AssignedLicenseNotation) ? AssignedLicenseNotation
        : LicenseNotation;

    private string? title;
    private string? author;
    private string? memo;

    /// <summary>Display title set by hand; independent of the file name.</summary>
    public string? Title
    {
        get => title;
        set
        {
            if (title != value)
            {
                title = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DisplayName));
            }
        }
    }

    /// <summary>Author name set by hand.</summary>
    public string? Author
    {
        get => author;
        set
        {
            if (author != value)
            {
                author = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Free-form memo set by hand.</summary>
    public string? Memo
    {
        get => memo;
        set
        {
            if (memo != value)
            {
                memo = value;
                OnPropertyChanged();
            }
        }
    }

    private string? category;

    /// <summary>Category set by hand, e.g. アプリケーション.</summary>
    public string? Category
    {
        get => category;
        set
        {
            if (category != value)
            {
                category = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>True for built-in fixed entries that have no real file.</summary>
    public bool IsBuiltin { get; set; }

    /// <summary>True when this entry always counts as in use regardless of
    /// the timeline, e.g. a user-defined virtual material.</summary>
    public bool ForceUsed { get; set; }

    /// <summary>True for virtual materials the user added by hand.</summary>
    public bool IsUserVirtual => FullPath.StartsWith("virtual:", StringComparison.Ordinal);

    /// <summary>Work title extracted from a Commons-style file name
    /// ({id}_{title}_[{license}]), when the name follows that convention.</summary>
    public string? ParsedTitle { get; set; }

    /// <summary>Author extracted from the @ segment of a Commons-style
    /// file name ({id}_{title}@{author}_[{license}]), when present.</summary>
    public string? ParsedAuthor { get; set; }

    /// <summary>Values inherited from the registered folder this material
    /// sits in. Set during scans from the index's folder assignments.</summary>
    public string? AssignedParentId { get; set; }
    public string? AssignedAuthor { get; set; }
    public string? AssignedCategory { get; set; }

    /// <summary>The author to display and credit: manual value first, then
    /// the folder assignment, then the file name.</summary>
    public string? EffectiveAuthor =>
        !string.IsNullOrWhiteSpace(Author) ? Author
        : !string.IsNullOrWhiteSpace(AssignedAuthor) ? AssignedAuthor
        : ParsedAuthor;

    /// <summary>The category to group and filter by: manual value first,
    /// then the folder assignment, then the file kind itself, so every
    /// material always belongs to a category.</summary>
    public string EffectiveCategory =>
        !string.IsNullOrWhiteSpace(Category) ? Category
        : !string.IsNullOrWhiteSpace(AssignedCategory) ? AssignedCategory
        : KindDisplay;

    /// <summary>True when neither a manual category nor a folder
    /// assignment sets one (the file kind is used instead).</summary>
    public bool HasOwnCategory =>
        !string.IsNullOrWhiteSpace(Category) || !string.IsNullOrWhiteSpace(AssignedCategory);

    /// <summary>The parent ID to output and match against: the material's
    /// own ID first, then the folder assignment.</summary>
    public string? EffectiveParentId => ParentId ?? AssignedParentId;

    /// <summary>What the list shows: the manual title if set, else the work
    /// title parsed from the file name, else the file name itself.</summary>
    public string DisplayName =>
        !string.IsNullOrWhiteSpace(Title) ? Title
        : !string.IsNullOrWhiteSpace(ParsedTitle) ? ParsedTitle
        : FileName;

    private bool isUsed;

    /// <summary>True while this material is placed on the YMM4 timeline.</summary>
    public bool IsUsed
    {
        get => isUsed;
        set
        {
            if (isUsed != value)
            {
                isUsed = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(UsedDisplay));
            }
        }
    }

    public string UsedDisplay => IsUsed ? "使用中" : "";

    // File stamps captured at scan time, used by the incremental rescan to
    // decide whether the previous item instance can be reused as-is.
    public long FileLastWriteTicks { get; set; }

    public long FileLength { get; set; }

    public string ParentIdDisplay => ParentId ?? "未登録";

    private bool isFavorite;

    public bool IsFavorite
    {
        get => isFavorite;
        set
        {
            if (isFavorite != value)
            {
                isFavorite = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(FavoriteDisplay));
            }
        }
    }

    public string FavoriteDisplay => IsFavorite ? "★" : "";

    public string KindDisplay => Kind switch
    {
        MaterialKind.Image => "画像",
        MaterialKind.Audio => "音声",
        MaterialKind.Video => "動画",
        _ => "その他",
    };

    private BitmapSource? thumbnail;
    private bool thumbnailStarted;

    /// <summary>Small preview: images are decoded directly; for videos a
    /// representative frame is captured asynchronously and the binding is
    /// notified when it is ready. Null until (or unless) one is available.</summary>
    public BitmapSource? Thumbnail
    {
        get
        {
            if (thumbnail is not null || thumbnailStarted)
            {
                return thumbnail;
            }

            if (Kind == MaterialKind.Image)
            {
                thumbnailStarted = true;
                try
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth = 96;
                    image.UriSource = new Uri(FullPath);
                    image.EndInit();
                    image.Freeze();
                    thumbnail = image;
                }
                catch (Exception)
                {
                    thumbnail = null;
                }

                return thumbnail;
            }

            if (Kind == MaterialKind.Video)
            {
                thumbnailStarted = true;
                var cached = ThumbnailCache.TryLoad(FullPath);
                if (cached is not null)
                {
                    thumbnail = cached;
                    return thumbnail;
                }

                StartVideoThumbnailCapture();
            }

            return thumbnail;
        }

        private set
        {
            thumbnail = value;
            OnPropertyChanged();
        }
    }

    private void StartVideoThumbnailCapture()
    {
        MediaPlayer? player = null;
        try
        {
            player = new MediaPlayer { ScrubbingEnabled = true, Volume = 0 };
            var captured = player;
            captured.MediaOpened += (_, _) =>
            {
                try
                {
                    var duration = captured.NaturalDuration.HasTimeSpan
                        ? captured.NaturalDuration.TimeSpan
                        : TimeSpan.Zero;
                    captured.Position = duration > TimeSpan.FromSeconds(2)
                        ? TimeSpan.FromSeconds(1)
                        : duration / 2;

                    // Give the decoder a moment to present the sought frame.
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                    timer.Tick += (_, _) =>
                    {
                        timer.Stop();
                        try
                        {
                            var frame = CaptureFrame(captured);
                            if (frame is not null)
                            {
                                Thumbnail = frame;
                                ThumbnailCache.Save(FullPath, frame);
                            }
                        }
                        catch (Exception)
                        {
                            // Leave the thumbnail empty on failure.
                        }
                        finally
                        {
                            captured.Close();
                        }
                    };
                    timer.Start();
                }
                catch (Exception)
                {
                    captured.Close();
                }
            };
            captured.MediaFailed += (_, _) => captured.Close();
            captured.Open(new Uri(FullPath));
        }
        catch (Exception)
        {
            player?.Close();
        }
    }

    private static BitmapSource? CaptureFrame(MediaPlayer player)
    {
        var width = player.NaturalVideoWidth;
        var height = player.NaturalVideoHeight;
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        const int targetWidth = 96;
        var targetHeight = Math.Max(1, (int)(height * (double)targetWidth / width));

        var drawing = new VideoDrawing
        {
            Player = player,
            Rect = new Rect(0, 0, targetWidth, targetHeight),
        };

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawDrawing(drawing);
        }

        var bitmap = new RenderTargetBitmap(targetWidth, targetHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}

/// <summary>One node of the folder tree shown in the left pane. Mirrors the
/// on-disk folder structure under a registered root folder.</summary>
public sealed class FolderNode
{
    public string Name { get; set; } = "";

    /// <summary>Full path of this folder; null for the "all folders" node.</summary>
    public string? FullPath { get; set; }

    /// <summary>True for registered root folders (only roots can be unregistered).</summary>
    public bool IsRoot { get; set; }

    public int DirectCount { get; set; }

    /// <summary>Materials in this folder and all its subfolders.</summary>
    public int Count { get; set; }

    public System.Collections.ObjectModel.ObservableCollection<FolderNode> Children { get; } = [];
}

/// <summary>A manually assigned tag. Manual tags live only in the index and
/// are never written back to material files.</summary>
public sealed class TagDef
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "";

    public bool IsPinned { get; set; }

    public string? Color { get; set; }
}

/// <summary>Everything the plugin persists: registered folders, tag
/// definitions, tag assignments (keyed by full path) and favorites.
/// Material files themselves are never modified.</summary>
public sealed class IndexData
{
    public List<string> Folders { get; set; } = [];

    public List<TagDef> Tags { get; set; } = [];

    public Dictionary<string, List<string>> TagAssignments { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> Favorites { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Manual corrections to parsed values, keyed by full path.
    /// An entry here wins over whatever the file name parses to.</summary>
    public Dictionary<string, MaterialOverride> Overrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Parent-work IDs that always count as in use, whether or not
    /// they are currently on the timeline.</summary>
    public List<string> AlwaysUsedParentIds { get; set; } = [];

    /// <summary>Assignments keyed by registered folder path. Materials
    /// under a folder inherit its author, parent ID and category.</summary>
    public Dictionary<string, FolderAssignment> FolderSettings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The user's category list. Categories can be added, renamed
    /// and removed; materials pick from this list or type their own.</summary>
    public List<string> Categories { get; set; } = [];

    /// <summary>Virtual materials with no file on disk: software, tools and
    /// anything else that never appears on the timeline.</summary>
    public List<VirtualMaterialDef> VirtualMaterials { get; set; } = [];
}

/// <summary>Definition of a user-added virtual material. Display fields can
/// be refined afterwards through the detail pane, which stores them as an
/// override keyed by the virtual path.</summary>
public sealed class VirtualMaterialDef
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string? ParentId { get; set; }

    public string? Title { get; set; }

    public string? Author { get; set; }

    public string? Category { get; set; }

    public bool AlwaysUsed { get; set; } = true;
}

/// <summary>Values assigned to a whole registered folder. Every material
/// under the folder inherits them unless it has its own manual value or a
/// value parsed from its file name.</summary>
public sealed class FolderAssignment
{
    public string? ParentId { get; set; }
    public string? Author { get; set; }
    public string? Category { get; set; }
    public string? LicenseNotation { get; set; }
}

/// <summary>Resolves which folder assignment applies to a file: the
/// longest registered folder that contains it.</summary>
public static class FolderAssignments
{
    public static FolderAssignment? Resolve(
        IReadOnlyDictionary<string, FolderAssignment> settings, string fullPath)
    {
        FolderAssignment? best = null;
        var bestLength = -1;
        foreach (var (folder, assignment) in settings)
        {
            if (folder.Length <= bestLength || !IsUnder(fullPath, folder))
            {
                continue;
            }

            best = assignment;
            bestLength = folder.Length;
        }

        return best;
    }

    public static bool IsUnder(string fullPath, string folder)
    {
        if (!fullPath.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return fullPath.Length == folder.Length
               || fullPath[folder.Length] is '\\' or '/';
    }
}

/// <summary>Manually corrected parent-work ID / license notation for one
/// material. Stored only in the index; the file name is never changed.</summary>
public sealed class MaterialOverride
{
    public string? ParentId { get; set; }

    public string? LicenseNotation { get; set; }

    public string? Title { get; set; }

    public string? Author { get; set; }

    public string? Memo { get; set; }

    public string? Category { get; set; }
}

/// <summary>Fixed entries that are always part of the library, with or
/// without a matching file on disk.</summary>
public static class BuiltinMaterials
{
    public sealed record Entry(string ParentId, string Title, string Author, string Category, string LicenseNotation);

    /// <summary>YMM4 itself: always in use while editing with YMM4.
    /// License: インターネット全般 / 親子登録 必須 / 権利表記 任意 /
    /// 収益化 OK・OK / 営利利用 OK・OK.</summary>
    public static readonly Entry Ymm4 = new(
        "nc236011", "ゆっくりMovieMaker4", "饅頭遣い", "アプリケーション", "I-R-O-OO-OO");

    public static string VirtualPath(string parentId) => $"builtin:{parentId}";
}
