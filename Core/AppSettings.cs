using System.Text.Json;

namespace ScopeForge.Core;

public sealed class AppSettings
{
    public string? TemplatePath { get; set; }
    public string? OutputRoot { get; set; }
    public string ModName { get; set; } = "My Custom Scopes";
    public string Author { get; set; } = "";
    public string? ModThumbnailPath { get; set; }
    public float NaturalIntensity { get; set; } = 1f;
    public float NaturalOpacity { get; set; } = 1f;
    public bool IncludeOriginal { get; set; } = true;
    public bool RemoveCasing { get; set; } = true;
    public bool ConvertSrgbToLinear { get; set; } = true;
    public bool CreateZip { get; set; } = true;
    /// <summary>Preview backdrop: 0 = none, 1..3 = embedded scene image.</summary>
    public int PreviewBackground { get; set; } = 1;
    /// <summary>Use the dark colour scheme for the window and dialogs.</summary>
    public bool DarkTheme { get; set; }
    /// <summary>Show horizontal/vertical centre lines in the preview.</summary>
    public bool ShowCenterGuides { get; set; }

    static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ScopeForge", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            string p = FilePath;
            if (File.Exists(p))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(p)) ?? new AppSettings();
        }
        catch (Exception) { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            string p = FilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception) { }
    }
}
