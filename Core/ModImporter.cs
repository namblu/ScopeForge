using System.Text;

namespace ScopeForge.Core;

/// <summary>
/// Imports image options from an exported mod folder: each image folder
/// (e.g. "holo/reticle 1") holds a patch file plus its .gpu_resources
/// sidecar; this decodes the encoded texture back to a PNG.
/// </summary>
public static class ModImporter
{
    /// <summary>
    /// Decodes the texture in the given folder to a PNG. The folder must
    /// contain a *.patch_0 file and its .gpu_resources sidecar.
    /// </summary>
    public static bool TryDecodeFolderToPng(string folder, out string pngPath)
    {
        pngPath = "";
        try
        {
            string? patchFile = Directory.EnumerateFiles(folder, "*.patch_0").FirstOrDefault();
            if (patchFile is null)
                return false;

            byte[] data = File.ReadAllBytes(patchFile);
            string sidecar = patchFile + ".gpu_resources";
            byte[]? gpu = File.Exists(sidecar) ? File.ReadAllBytes(sidecar) : null;

            var pf = PatchFile.Parse(data, gpu);
            var entry = pf.TextureEntries.FirstOrDefault();
            if (entry is null)
                return false;

            string outDir = Path.Combine(Path.GetTempPath(), "ScopeForge", "imported");
            Directory.CreateDirectory(outDir);
            pngPath = Path.Combine(outDir, Path.GetFileNameWithoutExtension(patchFile) + ".png");
            return Thumbnails.TrySaveStock(gpu ?? Array.Empty<byte>(), entry, pngPath);
        }
        catch
        {
            return false;
        }
    }
}
