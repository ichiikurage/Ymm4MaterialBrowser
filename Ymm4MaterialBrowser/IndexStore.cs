using System.IO;
using System.Text.Json;

namespace Ymm4MaterialBrowser;

/// <summary>Loads and saves the plugin index as JSON under
/// %LocalAppData%\Ymm4MaterialBrowser\index.json.</summary>
public static class IndexStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string IndexPath
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Ymm4MaterialBrowser");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "index.json");
        }
    }

    public static IndexData Load()
    {
        try
        {
            if (File.Exists(IndexPath))
            {
                var json = File.ReadAllText(IndexPath);
                return JsonSerializer.Deserialize<IndexData>(json, Options) ?? new IndexData();
            }
        }
        catch (JsonException)
        {
            // A broken index must not stop the plugin from opening.
        }
        catch (IOException)
        {
        }

        return new IndexData();
    }

    public static void Save(IndexData data)
    {
        try
        {
            File.WriteAllText(IndexPath, JsonSerializer.Serialize(data, Options));
        }
        catch (IOException)
        {
            // Saving is best-effort in this foundation build.
        }
    }
}
