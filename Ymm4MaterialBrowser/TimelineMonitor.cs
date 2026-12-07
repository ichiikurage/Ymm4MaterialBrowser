using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Windows;

namespace Ymm4MaterialBrowser;

/// <summary>Reads the file names of materials currently placed on the YMM4
/// timeline. YMM4 exposes no public API for this, so — like
/// CommonsLicenseViewer — it walks the main window's view model by
/// reflection (ActiveTimelineViewModel.Items, each item's Label).
/// Any failure returns an empty set instead of throwing.</summary>
public static class TimelineMonitor
{
    // Reflection metadata is identical for every instance of a type, so
    // it is resolved once and reused by every scan.
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> PublicProperties = new();
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> AllProperties = new();
    private static readonly ConcurrentDictionary<Type, FieldInfo[]> AllFields = new();

    private static PropertyInfo[] GetPublicProperties(Type type)
        => PublicProperties.GetOrAdd(type, static t =>
        {
            try { return t.GetProperties(BindingFlags.Public | BindingFlags.Instance); }
            catch (Exception) { return []; }
        });

    private static PropertyInfo[] GetAllProperties(Type type)
        => AllProperties.GetOrAdd(type, static t =>
        {
            try { return t.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance); }
            catch (Exception) { return []; }
        });

    private static FieldInfo[] GetAllFields(Type type)
        => AllFields.GetOrAdd(type, static t =>
        {
            try { return t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance); }
            catch (Exception) { return []; }
        });

    /// <summary>Resolves the timeline's item view models. This touches
    /// WPF window objects owned by the UI thread, so it must be called
    /// on the UI thread; the returned list is plain data and the heavy
    /// scan below can run on a background thread.</summary>
    public static List<object>? CaptureTimelineItems()
    {
        try
        {
            var mainWindow = Application.Current.Windows
                .OfType<Window>()
                .FirstOrDefault(w => string.Equals(
                    w.GetType().FullName,
                    "YukkuriMovieMaker.Views.MainView",
                    StringComparison.Ordinal));

            var viewModel = mainWindow?.DataContext;
            if (viewModel is null)
            {
                return null;
            }

            var timelineViewModel = GetProperty(viewModel, "ActiveTimelineViewModel");
            if (timelineViewModel is null)
            {
                var area = GetProperty(viewModel, "TimelineAreaViewModel");
                var inner = GetProperty(area, "ViewModel");
                timelineViewModel = GetProperty(inner, "Value");
            }

            if (GetProperty(timelineViewModel, "Items") is IEnumerable items)
            {
                return items.Cast<object?>().Where(i => i is not null).Cast<object>().ToList();
            }
        }
        catch (Exception)
        {
            // Reflection into YMM4 internals must never break the browser.
        }

        return null;
    }

    /// <summary>Scans already-captured timeline items for material file
    /// names. Safe to run on a background thread: it only reads item
    /// view-model properties and project model objects.</summary>
    public static HashSet<string> ScanUsedFileNames(List<object> itemList)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // First pass: labels only, for every item. This is the
        // original, reliable route and must not be lost even if
        // the property scan below fails on some item.
        foreach (var item in itemList)
        {
            try
            {
                var label = GetProperty(item, "Label")?.ToString();
                if (!string.IsNullOrWhiteSpace(label))
                {
                    result.Add(label);
                }
            }
            catch (Exception)
            {
                // Keep scanning the remaining items.
            }
        }

        // Second pass: standing-picture items and shape fills
        // reference their image file inside the item's properties
        // rather than in the label, so scan property values for
        // file paths too. Each item is isolated: a failure on one
        // item never stops the others.
        foreach (var item in itemList)
        {
            try
            {
                CollectMaterialFileNames(item, result, depth: 0);
            }
            catch (Exception)
            {
                // Keep scanning the remaining items.
            }

            // The view model itself exposes no file path for shape
            // or standing-picture items; the model item underneath
            // (YukkuriMovieMaker.Project.Items.*) holds the actual
            // parameters, so scan those too.
            foreach (var modelItem in ExtractModelItems(item))
            {
                try
                {
                    CollectFromModel(modelItem, result);
                }
                catch (Exception)
                {
                    // Keep scanning the remaining items.
                }
            }
        }

        return result;
    }

    public static HashSet<string> GetUsedFileNames()
    {
        var items = CaptureTimelineItems();
        return items is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : ScanUsedFileNames(items);
    }

    private static readonly string[] MaterialExtensions =
    [
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".psd",
        ".wav", ".mp3", ".ogg", ".flac",
        ".mp4", ".avi", ".mov", ".mkv", ".webm",
    ];

    private static void CollectMaterialFileNames(object target, HashSet<string> result, int depth)
    {
        // Shape fills and standing-picture parts keep their image file in
        // nested parameter objects (item → shape → pattern → file), deeper
        // than a single level, and sometimes wrapped in a file-path type
        // rather than a plain string. Walk up to three object levels,
        // checking ToString() of wrapper values as well. A visited set and
        // a node budget keep the walk bounded even when the graph loops
        // back into view models.
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var budget = 4000;
        CollectValue(target, result, 0, visited, ref budget);
    }

    private static void CollectValue(
        object? value, HashSet<string> result, int depth, HashSet<object> visited, ref int budget)
    {
        if (value is null || budget <= 0)
        {
            return;
        }

        switch (value)
        {
            case string text:
                AddIfMaterialFile(text, result);
                return;
            case IEnumerable enumerable:
                if (!visited.Add(value))
                {
                    return;
                }

                try
                {
                    foreach (var element in enumerable)
                    {
                        if (budget-- <= 0)
                        {
                            break;
                        }

                        CollectValue(element, result, depth, visited, ref budget);
                    }
                }
                catch (Exception)
                {
                    // A collection that throws while enumerating must not
                    // stop the rest of the scan.
                }

                return;
        }

        var type = value.GetType();
        if (type.IsValueType)
        {
            return;
        }

        // File-path wrapper types expose the path through ToString().
        try
        {
            var text = value.ToString();
            if (text is not null && !string.Equals(text, type.FullName, StringComparison.Ordinal))
            {
                AddIfMaterialFile(text, result);
            }
        }
        catch (Exception)
        {
            // Ignore values whose ToString fails.
        }

        if (depth >= 3 || type.FullName?.StartsWith("System.Windows", StringComparison.Ordinal) == true)
        {
            return;
        }

        if (!visited.Add(value))
        {
            return;
        }

        foreach (var property in GetPublicProperties(type))
        {
            if (property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            object? propertyValue;
            try
            {
                propertyValue = property.GetValue(value);
            }
            catch (Exception)
            {
                continue;
            }

            if (budget-- <= 0)
            {
                break;
            }

            CollectValue(propertyValue, result, depth + 1, visited, ref budget);
        }
    }

    /// <summary>Finds the project model items (YukkuriMovieMaker.Project
    /// .Items.*) behind a timeline item view model. The view model keeps
    /// its model in non-public members, and failing that, inside the
    /// closure objects of its commands, so this searches members first
    /// and then walks fields and delegate targets a few levels deep.</summary>
    internal static List<object> ExtractModelItems(object viewModel)
    {
        var found = new List<object>();
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        foreach (var field in GetAllFields(viewModel.GetType()))
        {
            object? value;
            try
            {
                value = field.GetValue(viewModel);
            }
            catch (Exception)
            {
                continue;
            }

            if (value is not null && IsModelItem(value))
            {
                found.Add(value);
            }
        }

        if (found.Count > 0)
        {
            return found;
        }

        foreach (var property in GetAllProperties(viewModel.GetType()))
        {
            if (property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            object? value;
            try
            {
                value = property.GetValue(viewModel);
            }
            catch (Exception)
            {
                continue;
            }

            if (value is not null && IsModelItem(value))
            {
                found.Add(value);
            }
        }

        if (found.Count > 0)
        {
            return found;
        }

        // Walk fields and delegate targets (command closures capture the
        // model item) a few levels deep.
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance) { viewModel };
        var frontier = new Queue<(object Value, int Depth)>();
        frontier.Enqueue((viewModel, 0));
        var budget = 3000;
        while (frontier.Count > 0 && budget-- > 0)
        {
            var (current, depth) = frontier.Dequeue();
            if (depth >= 4)
            {
                continue;
            }

            if (current is Delegate del)
            {
                var target = del.Target;
                if (target is not null && visited.Add(target))
                {
                    if (IsModelItem(target))
                    {
                        found.Add(target);
                    }
                    else
                    {
                        frontier.Enqueue((target, depth + 1));
                    }
                }

                continue;
            }

            var fields = GetAllFields(current.GetType());

            foreach (var field in fields)
            {
                object? value;
                try
                {
                    value = field.GetValue(current);
                }
                catch (Exception)
                {
                    continue;
                }

                if (value is null || value.GetType().IsValueType || !visited.Add(value))
                {
                    continue;
                }

                if (IsModelItem(value))
                {
                    found.Add(value);
                }
                else if (value is Delegate || value.GetType().FullName?.StartsWith("YukkuriMovieMaker", StringComparison.Ordinal) == true)
                {
                    frontier.Enqueue((value, depth + 1));
                }
            }
        }

        return found;
    }

    private static bool IsModelItem(object value)
        => value.GetType().FullName?.StartsWith("YukkuriMovieMaker.Project.Items.", StringComparison.Ordinal) == true;

    /// <summary>Scans a project model item for material file references.
    /// Model items are plain data objects, and unlike the view-model scan
    /// this reads fields as well as properties and walks five levels:
    /// a shape's image pattern keeps its file in a parameter object
    /// several levels down (item → shape parameter → pattern → file),
    /// sometimes in a field rather than a property.</summary>
    private static void CollectFromModel(object modelItem, HashSet<string> result)
    {
        // Breadth-first: shallow references are found before the walk can
        // spend its budget inside keyframe or effect graphs, and the
        // timeline back-reference (which points at every other item) is
        // never followed.
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance) { modelItem };
        var queue = new Queue<(object Value, int Depth)>();
        queue.Enqueue((modelItem, 0));
        var budget = 30000;
        while (queue.Count > 0 && budget-- > 0)
        {
            var (current, depth) = queue.Dequeue();
            CollectModelMembers(current, result, depth, visited, queue);
        }
    }

    private static void CollectModelMembers(
        object current, HashSet<string> result, int depth,
        HashSet<object> visited, Queue<(object Value, int Depth)> queue)
    {
        var type = current.GetType();
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        var properties = GetPublicProperties(type);

        foreach (var property in properties)
        {
            if (property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            object? value;
            try
            {
                value = property.GetValue(current);
            }
            catch (Exception)
            {
                continue;
            }

            EnqueueModelValue(value, result, depth, visited, queue);
        }

        var fields = GetAllFields(type);

        foreach (var field in fields)
        {
            object? value;
            try
            {
                value = field.GetValue(current);
            }
            catch (Exception)
            {
                continue;
            }

            EnqueueModelValue(value, result, depth, visited, queue);
        }
    }

    private static void EnqueueModelValue(
        object? value, HashSet<string> result, int depth,
        HashSet<object> visited, Queue<(object Value, int Depth)> queue)
    {
        if (value is null)
        {
            return;
        }

        switch (value)
        {
            case string text:
                AddIfMaterialFile(text, result);
                return;
            case IEnumerable enumerable:
                if (!visited.Add(value))
                {
                    return;
                }

                try
                {
                    var count = 0;
                    foreach (var element in enumerable)
                    {
                        if (++count > 32)
                        {
                            break;
                        }

                        EnqueueModelValue(element, result, depth, visited, queue);
                    }
                }
                catch (Exception)
                {
                    // Skip collections that throw while enumerating.
                }

                return;
        }

        var type = value.GetType();
        if (type.IsValueType)
        {
            return;
        }

        // Never follow the back-reference to the whole project: it leads
        // to every other item and eats the entire walk budget.
        var fullName = type.FullName ?? string.Empty;
        if (fullName.StartsWith("YukkuriMovieMaker.Project.Timeline", StringComparison.Ordinal)
            || fullName.StartsWith("YukkuriMovieMaker.Project.Project", StringComparison.Ordinal)
            || fullName.StartsWith("System.Windows", StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            var text = value.ToString();
            if (text is not null && !string.Equals(text, type.FullName, StringComparison.Ordinal))
            {
                AddIfMaterialFile(text, result);
            }
        }
        catch (Exception)
        {
            // Ignore values whose ToString fails.
        }

        if (depth < 6 && visited.Add(value))
        {
            queue.Enqueue((value, depth + 1));
        }
    }

    private static void CollectModelValue(
        object? value, HashSet<string> result, int depth, HashSet<object> visited, ref int budget)
    {
        if (value is null || budget <= 0)
        {
            return;
        }

        switch (value)
        {
            case string text:
                AddIfMaterialFile(text, result);
                return;
            case IEnumerable enumerable:
                if (!visited.Add(value))
                {
                    return;
                }

                try
                {
                    foreach (var element in enumerable)
                    {
                        if (budget-- <= 0)
                        {
                            break;
                        }

                        CollectModelValue(element, result, depth, visited, ref budget);
                    }
                }
                catch (Exception)
                {
                    // Skip collections that throw while enumerating.
                }

                return;
        }

        var type = value.GetType();
        if (type.IsValueType)
        {
            return;
        }

        try
        {
            var text = value.ToString();
            if (text is not null && !string.Equals(text, type.FullName, StringComparison.Ordinal))
            {
                AddIfMaterialFile(text, result);
            }
        }
        catch (Exception)
        {
            // Ignore values whose ToString fails.
        }

        if (depth >= 5
            || type.FullName?.StartsWith("System.Windows", StringComparison.Ordinal) == true
            || !visited.Add(value))
        {
            return;
        }

        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        PropertyInfo[] properties;
        try
        {
            properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        }
        catch (Exception)
        {
            properties = [];
        }

        foreach (var property in properties)
        {
            if (property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            object? propertyValue;
            try
            {
                propertyValue = property.GetValue(value);
            }
            catch (Exception)
            {
                continue;
            }

            if (budget-- <= 0)
            {
                return;
            }

            CollectModelValue(propertyValue, result, depth + 1, visited, ref budget);
        }

        FieldInfo[] fields;
        try
        {
            fields = type.GetFields(flags);
        }
        catch (Exception)
        {
            fields = [];
        }

        foreach (var field in fields)
        {
            object? fieldValue;
            try
            {
                fieldValue = field.GetValue(value);
            }
            catch (Exception)
            {
                continue;
            }

            if (budget-- <= 0)
            {
                return;
            }

            CollectModelValue(fieldValue, result, depth + 1, visited, ref budget);
        }
    }

    private static void AddIfMaterialFile(string text, HashSet<string> result)
    {
        var extension = System.IO.Path.GetExtension(text);
        if (extension.Length > 0
            && MaterialExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            result.Add(System.IO.Path.GetFileName(text));
        }
    }

    private static object? GetProperty(object? target, string name)
    {
        if (target is null)
        {
            return null;
        }

        try
        {
            return target.GetType()
                .GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
                ?.GetValue(target);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
