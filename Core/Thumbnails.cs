using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace ScopeForge.Core;

/// <summary>
/// Builds the 700x700 PNG thumbnails Arsenal shows on option cards.
/// User-image options use the raw source picture; the "Original" option decodes
/// the stock reticle texture from the template.
/// </summary>
public static class Thumbnails
{
    public const int Size = 700;

    /// <summary>Resizes a user image to a 700x700 PNG (aspect kept, transparent pad).</summary>
    public static void SaveFromImage(string sourcePath, string destPng)
    {
        using var source = LoadBitmap(sourcePath);
        using var thumb = FitSquare(source, Size);
        thumb.Save(destPng, ImageFormat.Png);
    }

    /// <summary>
    /// Decodes a template reticle texture (DDS header in the patch entry + pixel
    /// blob from the sidecar) to PNG with texconv and saves it as a square thumbnail.
    /// Returns false when the texture cannot be decoded.
    /// </summary>
    public static bool TrySaveStock(byte[] gpuBytes, PatchEntry entry, string destPng)
    {
        try
        {
            if (entry.DdsOffset < 0 || entry.GSize <= 0 || entry.GpuOffset < 0)
                return false;

            int headerLen = PatchFile.DdsHeaderLength(entry.Main, entry.DdsOffset);
            if (headerLen <= 0 || entry.DdsOffset + headerLen > entry.Main.Length)
                return false;
            if (entry.GpuOffset + entry.GSize > gpuBytes.Length)
                return false;

            string work = Path.Combine(Path.GetTempPath(), "ScopeForge", "thumb");
            Directory.CreateDirectory(work);
            string stem = "stock_" + Guid.NewGuid().ToString("N")[..8];
            string ddsPath = Path.Combine(work, stem + ".dds");
            string outDir = Path.Combine(work, "out_" + stem);
            Directory.CreateDirectory(outDir);

            try
            {
                var dds = new byte[headerLen + entry.GSize];
                Buffer.BlockCopy(entry.Main, entry.DdsOffset, dds, 0, headerLen);
                Buffer.BlockCopy(gpuBytes, (int)entry.GpuOffset, dds, headerLen, (int)entry.GSize);
                File.WriteAllBytes(ddsPath, dds);

                string texconv = TextureEncoder.EnsureTexconv();
                var psi = new ProcessStartInfo(texconv)
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                };
                psi.ArgumentList.Add("-nologo");
                psi.ArgumentList.Add("-y");
                psi.ArgumentList.Add("-ft");
                psi.ArgumentList.Add("png");
                psi.ArgumentList.Add("-o");
                psi.ArgumentList.Add(outDir);
                psi.ArgumentList.Add(ddsPath);

                using var proc = Process.Start(psi);
                if (proc is null)
                    return false;
                proc.StandardOutput.ReadToEnd();
                proc.StandardError.ReadToEnd();
                proc.WaitForExit();

                string png = Path.Combine(outDir, stem + ".png");
                if (proc.ExitCode != 0 || !File.Exists(png))
                    return false;

                using var decoded = LoadBitmap(png);
                using var thumb = FitSquare(decoded, Size);
                thumb.Save(destPng, ImageFormat.Png);
                return true;
            }
            finally
            {
                try { if (File.Exists(ddsPath)) File.Delete(ddsPath); } catch (IOException) { }
                try { if (Directory.Exists(outDir)) Directory.Delete(outDir, true); } catch (IOException) { }
            }
        }
        catch (Exception)
        {
            return false;
        }
    }

    static Bitmap FitSquare(Image source, int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.SmoothingMode = SmoothingMode.HighQuality;

        double scale = Math.Min((double)size / source.Width, (double)size / source.Height);
        int w = Math.Max(1, (int)Math.Round(source.Width * scale));
        int h = Math.Max(1, (int)Math.Round(source.Height * scale));
        g.DrawImage(source, new Rectangle((size - w) / 2, (size - h) / 2, w, h));
        return bmp;
    }

    static Bitmap LoadBitmap(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var ms = new MemoryStream();
        fs.CopyTo(ms);
        ms.Position = 0;
        using var tmp = Image.FromStream(ms, useEmbeddedColorManagement: false, validateImageData: false);
        return new Bitmap(tmp);
    }
}
