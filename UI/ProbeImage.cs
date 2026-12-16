using System.Drawing;
using System.Drawing.Drawing2D;

namespace ScopeForge.UI;

/// <summary>
/// Renders a calibration target. Put it in a scope, screenshot it in game, and the
/// visible rings tell us exactly how the reticle texture is projected.
/// </summary>
public static class ProbeImage
{
    public static Bitmap Create(int width, int height, string label)
    {
        var bmp = new Bitmap(width, height);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Black);

        float cx = width / 2f, cy = height / 2f;
        float radius = Math.Min(width, height) / 2f;

        using var thin = new Pen(Color.FromArgb(150, 150, 150), Math.Max(2f, radius / 220f));
        using var bold = new Pen(Color.White, Math.Max(3f, radius / 110f));
        using var marker = new Pen(Color.FromArgb(255, 60, 60), Math.Max(3f, radius / 100f));

        // concentric rings every 5% of the half-size, labelled every 10%
        using var font = new Font("Consolas", Math.Max(8f, radius / 22f), FontStyle.Bold, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(Color.White);

        for (int pct = 5; pct <= 50; pct += 5)
        {
            float r = radius * pct / 50f;
            var pen = pct % 10 == 0 ? bold : thin;
            g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);

            if (pct % 10 == 0)
            {
                string text = pct + "%";
                var sz = g.MeasureString(text, font);
                float ly = Math.Max(2f, cy - r - sz.Height / 2f);
                g.FillRectangle(Brushes.Black, cx - sz.Width / 2, ly, sz.Width, sz.Height);
                g.DrawString(text, font, brush, cx - sz.Width / 2, ly);
            }
        }

        // full width / height cross lines
        g.DrawLine(bold, 0, cy, width, cy);
        g.DrawLine(bold, cx, 0, cx, height);

        // diagonals
        using var diag = new Pen(Color.FromArgb(90, 90, 90), Math.Max(2f, radius / 220f)) { DashStyle = DashStyle.Dash };
        g.DrawLine(diag, cx - radius, cy - radius, cx + radius, cy + radius);
        g.DrawLine(diag, cx + radius, cy - radius, cx - radius, cy + radius);

        // tick marks on the cross
        for (int i = 1; i <= 10; i++)
        {
            float d = (width / 2f) * i / 10f;
            float len = i % 5 == 0 ? radius / 12f : radius / 24f;
            g.DrawLine(bold, cx + d, cy - len, cx + d, cy + len);
            g.DrawLine(bold, cx - d, cy - len, cx - d, cy + len);
            g.DrawLine(bold, cx - len, cy + d, cx + len, cy + d);
            g.DrawLine(bold, cx - len, cy - d, cx + len, cy - d);
        }

        // corner labels so a cropped view is still identifiable
        using var corner = new Font("Consolas", Math.Max(10f, radius / 14f), FontStyle.Bold, GraphicsUnit.Pixel);
        float cw = g.MeasureString("TR", corner).Width;
        float ch = g.MeasureString("TR", corner).Height;
        g.DrawString("TL", corner, brush, 6, 4);
        g.DrawString("TR", corner, brush, width - cw - 6, 4);
        g.DrawString("BL", corner, brush, 6, height - ch - 4);
        g.DrawString("BR", corner, brush, width - cw - 6, height - ch - 4);

        // red corner blocks
        float blk = Math.Max(6f, radius / 60f);
        g.FillRectangle(Brushes.Red, 0, 0, blk, blk);
        g.FillRectangle(Brushes.Lime, width - blk, 0, blk, blk);
        g.FillRectangle(Brushes.Blue, 0, height - blk, blk, blk);
        g.FillRectangle(Brushes.Yellow, width - blk, height - blk, blk, blk);

        // centre marker
        using var centre = new Font("Consolas", Math.Max(10f, radius / 16f), FontStyle.Bold, GraphicsUnit.Pixel);
        var cz = g.MeasureString("PROBE", centre);
        g.FillRectangle(Brushes.Black, cx - cz.Width / 2, cy + radius / 22, cz.Width, cz.Height);
        g.DrawString("PROBE", centre, brush, cx - cz.Width / 2, cy + radius / 22);

        using var title = new Font("Consolas", Math.Max(12f, radius / 12f), FontStyle.Bold, GraphicsUnit.Pixel);
        var tz = g.MeasureString(label, title);
        g.FillRectangle(Brushes.Black, cx - tz.Width / 2, cy - radius / 12 - tz.Height, tz.Width, tz.Height);
        g.DrawString(label, title, brush, cx - tz.Width / 2, cy - radius / 12 - tz.Height);

        return bmp;
    }
}
