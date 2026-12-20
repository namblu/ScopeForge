using ScopeForge.Core;

namespace ScopeForge.Core;

/// <summary>
/// Creates a trimmed copy of a template: only the folders a scope actually
/// needs (reticle, material, clear, no-casing folders and always-included
/// folders) are copied; everything else (other scope folders, "pics"
/// folders, version/material subfolders, ...) is left out.
/// </summary>
public static class TemplateTrimmer
{
    /// <summary>
    /// Copies the required folders of the given scopes (all scopes when
    /// scopeIds is null) into destRoot, preserving the template's relative
    /// folder paths. Returns the number of files copied.
    /// </summary>
    public static int Trim(ITemplateSource source, string destRoot, IEnumerable<string>? scopeIds = null)
    {
        Directory.CreateDirectory(destRoot);
        int copied = 0;

        foreach (var def in ScopeCatalog.Scopes)
        {
            if (scopeIds is not null && !scopeIds.Contains(def.Id, StringComparer.OrdinalIgnoreCase))
                continue;

            foreach (var folder in RequiredFolders(def))
            {
                if (!source.FolderExists(folder))
                    continue;
                foreach (var file in source.ListFiles(folder))
                {
                    string destPath = Path.Combine(destRoot, folder.Replace('/', Path.DirectorySeparatorChar), file);
                    string destDir = Path.GetDirectoryName(destPath)!;
                    Directory.CreateDirectory(destDir);
                    File.WriteAllBytes(destPath, source.Read(folder, file));
                    copied++;
                }
            }
        }

        return copied;
    }

    /// <summary>Folder paths a scope needs for its base reticle, materials, casing and always-included data.</summary>
    static IEnumerable<string> RequiredFolders(ScopeDef def)
    {
        yield return def.ReticleFolder;
        if (def.MatFolder is not null)
            yield return def.MatFolder;
        if (def.ClearFolder is not null)
            yield return def.ClearFolder;
        if (def.NoCasingFolder is not null)
            yield return def.NoCasingFolder;
        foreach (var f in def.NoCasingExtra)
            yield return f;
        foreach (var f in def.AlwaysInclude)
            yield return f;
    }
}
