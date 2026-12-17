using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;

namespace ScopeForge.Core;

/// <summary>Encodes prepared images into GPU texture blobs via texconv (DirectXTex).</summary>
public static class TextureEncoder
{
    static string? _texconvPath;

    /// <summary>Extracts the embedded texconv.exe once and returns its path.</summary>
    public static string EnsureTexconv()
    {
        if (_texconvPath is not null && File.Exists(_texconvPath))
            return _texconvPath;

        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ScopeForge");
        Directory.CreateDirectory(dir);
        string exe = Path.Combine(dir, "texconv.exe");

        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream("texconv.exe")
            ?? throw new InvalidOperationException("Embedded texconv.exe is missing from the build.");
        using (var fs = File.Create(exe))
            stream.CopyTo(fs);

        _texconvPath = exe;
        return exe;
    }

    /// <summary>
    /// Fits an image into a square of <paramref name="fraction"/> of the canvas,
    /// centred, on a black canvas. A fraction of 1 fills the whole texture; a
    /// smaller value leaves the surrounding canvas black so nothing is cropped by
    /// the sight's optics.
    /// </summary>
    public static Bitmap Prepare(Image source, int width, int height, bool grayscale,
                                 bool convertSrgbToLinear = true, float fraction = 1f,
                                 float offsetX = 0f, float offsetY = 0f)
    {
        fraction = Math.Clamp(fraction, 0.02f, 2f);
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Black);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.SmoothingMode = SmoothingMode.HighQuality;

            float box = fraction * Math.Min(width, height);
            double scale = Math.Min(box / source.Width, box / source.Height);
            int dw = Math.Max(1, (int)Math.Round(source.Width * scale));
            int dh = Math.Max(1, (int)Math.Round(source.Height * scale));
            // Offsets are fractions of the canvas dimensions (drag in the preview).
            int left = (int)Math.Round(width / 2.0 + offsetX * width - dw / 2.0);
            int top = (int)Math.Round(height / 2.0 + offsetY * height - dh / 2.0);
            g.DrawImage(source, new Rectangle(left, top, dw, dh));
        }

        // texconv decodes sRGB input to linear before writing a UNORM texture.
        // When the user wants raw byte values we pre-encode, cancelling that decode.
        if (!convertSrgbToLinear)
            ApplySRgbEncode(bmp);

        return grayscale ? ToGrayscale(bmp) : bmp;
    }

    static readonly byte[] SRgbEncodeLut = BuildSRgbEncodeLut();

    static byte[] BuildSRgbEncodeLut()
    {
        var lut = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            double x = i / 255.0;
            double y = x <= 0.0031308 ? 12.92 * x : 1.055 * Math.Pow(x, 1.0 / 2.4) - 0.055;
            lut[i] = (byte)Math.Clamp(Math.Round(y * 255.0), 0, 255);
        }
        return lut;
    }

    static unsafe void ApplySRgbEncode(Bitmap bmp)
    {
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            byte* p = (byte*)data.Scan0;
            for (int y = 0; y < data.Height; y++)
            {
                byte* row = p + y * data.Stride;
                for (int x = 0; x < data.Width; x++)
                {
                    byte* px = row + x * 4;
                    px[0] = SRgbEncodeLut[px[0]];
                    px[1] = SRgbEncodeLut[px[1]];
                    px[2] = SRgbEncodeLut[px[2]];
                }
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    public static Bitmap ToGrayscale(Bitmap src)
    {
        var dst = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(dst);
        using var attrs = new ImageAttributes();
        attrs.SetColorMatrix(new ColorMatrix(new[]
        {
            new[] { 0.299f, 0.299f, 0.299f, 0f, 0f },
            new[] { 0.587f, 0.587f, 0.587f, 0f, 0f },
            new[] { 0.114f, 0.114f, 0.114f, 0f, 0f },
            new[] { 0f,     0f,     0f,     1f, 0f },
            new[] { 0f,     0f,     0f,     0f, 1f },
        }));
        g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height),
            0, 0, src.Width, src.Height, GraphicsUnit.Pixel, attrs);
        return dst;
    }

    /// <summary>
    /// Encodes <paramref name="prepared"/> to a raw mip chain matching the template entry.
    /// The returned byte count is validated against the template's GPU size.
    /// </summary>
    public static byte[] Encode(Bitmap prepared, int width, int height, uint dxgiFormat,
                                int mipCount, string workDir)
    {
        string? fmt = Dds.TexconvName(dxgiFormat)
            ?? throw new NotSupportedException($"Unsupported texture format 0x{dxgiFormat:X}.");

        Directory.CreateDirectory(workDir);
        string stem = "src_" + Guid.NewGuid().ToString("N")[..8];
        string inPath = Path.Combine(workDir, stem + ".png");
        string outDir = Path.Combine(workDir, "out_" + stem);
        Directory.CreateDirectory(outDir);

        try
        {
            prepared.Save(inPath, ImageFormat.Png);

            string texconv = EnsureTexconv();
            var psi = new ProcessStartInfo(texconv)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-nologo");
            psi.ArgumentList.Add("-y");
            psi.ArgumentList.Add("-dx10");
            psi.ArgumentList.Add("-f");
            psi.ArgumentList.Add(fmt);
            psi.ArgumentList.Add("-m");
            psi.ArgumentList.Add(mipCount.ToString());
            psi.ArgumentList.Add("-o");
            psi.ArgumentList.Add(outDir);
            psi.ArgumentList.Add(inPath);

            using var proc = Process.Start(psi)
                ?? throw new InvalidOperationException("Could not start texconv.");
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();

            string outPath = Path.Combine(outDir, stem + ".dds");
            if (proc.ExitCode != 0 || !File.Exists(outPath))
                throw new InvalidOperationException(
                    $"texconv failed ({proc.ExitCode}) for {fmt} {width}x{height} mips={mipCount}. " +
                    $"{stdout.Trim()} {stderr.Trim()}");

            byte[] dds = File.ReadAllBytes(outPath);
            int header = IsDx10(dds) ? 148 : 128;
            if (dds.Length <= header)
                throw new InvalidDataException("texconv produced an empty texture.");

            long expected = Dds.ChainSize(dxgiFormat, width, height, mipCount);
            long actual = dds.Length - header;
            if (expected != actual)
                throw new InvalidDataException(
                    $"Encoded size mismatch: got {actual} bytes, template expects {expected}.");

            return dds.AsSpan(header).ToArray();
        }
        finally
        {
            TryDelete(inPath);
            try { Directory.Delete(outDir, true); } catch (IOException) { }
        }
    }

    static bool IsDx10(byte[] dds) =>
        dds.Length > 92 && dds[84] == (byte)'D' && dds[85] == (byte)'X' &&
        dds[86] == (byte)'1' && dds[87] == (byte)'0';

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
    }
}
