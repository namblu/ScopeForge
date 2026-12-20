using System.IO.Compression;
using System.Text;

namespace ScopeForge.Core;

/// <summary>Read-only access to the template base (a Scopes-style Arsenal mod).</summary>
public interface ITemplateSource : IDisposable
{
    string DisplayName { get; }
    bool FolderExists(string folder);
    IReadOnlyList<string> ListFiles(string folder);
    byte[] Read(string folder, string file);
    string? ReadText(string folder, string file);
}

public sealed class ZipTemplateSource : ITemplateSource
{
    readonly ZipArchive _zip;
    readonly Dictionary<string, List<string>> _folders = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, ZipArchiveEntry> _files = new(StringComparer.OrdinalIgnoreCase);

    public string DisplayName { get; }

    public ZipTemplateSource(string path)
        : this(ZipFile.OpenRead(path), Path.GetFileName(path)) { }

    public ZipTemplateSource(ZipArchive zip, string displayName)
    {
        DisplayName = displayName;
        _zip = zip;
        foreach (var e in _zip.Entries)
        {
            string name = e.FullName.Replace('\\', '/');
            if (name.EndsWith('/'))
                continue;
            int slash = name.LastIndexOf('/');
            string folder = slash < 0 ? "" : name[..slash];
            string file = slash < 0 ? name : name[(slash + 1)..];
            _files[name] = e;
            if (!_folders.TryGetValue(folder, out var list))
                _folders[folder] = list = new List<string>();
            list.Add(file);
        }
    }

    public bool FolderExists(string folder) => _folders.ContainsKey(Normalize(folder));

    public IReadOnlyList<string> ListFiles(string folder) =>
        _folders.TryGetValue(Normalize(folder), out var list) ? list : Array.Empty<string>();

    public byte[] Read(string folder, string file)
    {
        string key = Normalize(folder) + "/" + file;
        if (!_files.TryGetValue(key, out var e))
            throw new FileNotFoundException($"'{key}' not found in {DisplayName}.");
        using var s = e.Open();
        using var ms = new MemoryStream((int)e.Length);
        s.CopyTo(ms);
        return ms.ToArray();
    }

    public string? ReadText(string folder, string file)
    {
        try { return Encoding.UTF8.GetString(Read(folder, file)); }
        catch (FileNotFoundException) { return null; }
    }

    static string Normalize(string folder) => folder.Replace('\\', '/').Trim('/');

    public void Dispose() => _zip.Dispose();
}

public sealed class FolderTemplateSource : ITemplateSource
{
    readonly string _root;
    public string DisplayName { get; }

    public FolderTemplateSource(string root)
    {
        _root = root;
        DisplayName = new DirectoryInfo(root).Name;
    }

    string Path_(string folder, string file = "") =>
        string.IsNullOrEmpty(file)
            ? Path.Combine(_root, folder.Replace('/', Path.DirectorySeparatorChar))
            : Path.Combine(_root, folder.Replace('/', Path.DirectorySeparatorChar), file);

    public bool FolderExists(string folder) => Directory.Exists(Path_(folder));

    public IReadOnlyList<string> ListFiles(string folder)
    {
        string p = Path_(folder);
        return Directory.Exists(p)
            ? Directory.GetFiles(p).Select(Path.GetFileName).Where(n => n is not null).Cast<string>().ToList()
            : Array.Empty<string>();
    }

    public byte[] Read(string folder, string file) => File.ReadAllBytes(Path_(folder, file));

    public string? ReadText(string folder, string file)
    {
        string p = Path_(folder, file);
        return File.Exists(p) ? File.ReadAllText(p) : null;
    }

    public void Dispose() { }
}

public static class TemplateSourceFactory
{
    /// <summary>Manifest resource name of the built-in minimal Scopes template.</summary>
    public const string EmbeddedTemplateResource = "Scopes.zip";

    /// <summary>Opens the built-in minimal Scopes template embedded in this assembly.</summary>
    public static ITemplateSource OpenEmbedded()
    {
        var asm = typeof(TemplateSourceFactory).Assembly;
        using var stream = asm.GetManifestResourceStream(EmbeddedTemplateResource)
            ?? throw new InvalidOperationException("Built-in template is missing from this build.");
        var ms = new MemoryStream();
        stream.CopyTo(ms);
        ms.Position = 0;
        return new ZipTemplateSource(new ZipArchive(ms, ZipArchiveMode.Read), "Scopes Minimal (built-in)");
    }

    public static ITemplateSource Open(string path)
    {
        if (Directory.Exists(path))
            return new FolderTemplateSource(path);
        if (File.Exists(path) && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return new ZipTemplateSource(path);
        throw new FileNotFoundException("Template must be a .zip archive or an extracted folder.", path);
    }

    /// <summary>Looks for a usable Scopes template in the usual places.</summary>
    public static string? AutoDetect()
    {
        var candidates = new List<string>
        {
            @"G:\Scopes.zip",
            Path.Combine(AppContext.BaseDirectory, "Scopes.zip"),
            Path.Combine(AppContext.BaseDirectory, "templates"),
        };
        foreach (var drive in new[] { "G:", "D:", "E:", "F:", "C:" })
            candidates.Add(Path.Combine(drive + "\\", "Scopes.zip"));

        foreach (var c in candidates)
            if (File.Exists(c) || Directory.Exists(c))
                return c;

        // Any extracted folder that contains a manifest.json plus a 10x folder.
        foreach (var drive in new[] { "G:", "D:", "E:", "F:" })
        {
            try
            {
                if (!Directory.Exists(drive + "\\"))
                    continue;
                foreach (var dir in Directory.EnumerateDirectories(drive + "\\"))
                {
                    if (File.Exists(Path.Combine(dir, "manifest.json")) &&
                        Directory.Exists(Path.Combine(dir, "10x")))
                        return dir;
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }
        return null;
    }
}
