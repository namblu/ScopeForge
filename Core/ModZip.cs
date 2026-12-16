using System.IO.Compression;

namespace ScopeForge.Core;

/// <summary>Packs a generated mod folder into a zip Arsenal can import directly.</summary>
public static class ModZip
{
    public static string Create(string folder)
    {
        string zip = folder.TrimEnd('\\', '/') + ".zip";
        if (File.Exists(zip))
            File.Delete(zip);

        // includeBaseDirectory: false keeps manifest.json at the archive root,
        // which is how Arsenal mods are normally packaged.
        ZipFile.CreateFromDirectory(folder, zip, CompressionLevel.Optimal, includeBaseDirectory: false);
        return zip;
    }
}
