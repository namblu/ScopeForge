using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace ScopeForge.UI;

/// <summary>
/// Approximate in-game look: the reticle image composited inside a dark scope lens.
/// This is a guide only - the real projection is driven by the material's ReticuleScale.
/// The image can be dragged with the mouse; that only affects the preview.
/// </summary>
public sealed class PreviewPanel : Control
{
    Image? _image;
    float _intensity = 1f;
    float _opacity = 1f;
    float _imageScale = 1f;
    Color _tint = Color.White;

    private Point _dragOffset = Point.Empty;
    private bool _dragging;

    public PreviewPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.FromArgb(24, 26, 28);
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Image? Image
    {
        get => _image;
        set
        {
            _image = value;
            _dragOffset = Point.Empty; // a new image starts centred
            Invalidate();
        }
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float Intensity
    {
        get => _intensity;
        set { _intensity = value; Invalidate(); }
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float Opacity
    {
        get => _opacity;
        set { _opacity = value; Invalidate(); }
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color Tint
    {
        get => _tint;
        set { _tint = value; Invalidate(); }
    }

    /// <summary>How much of the lens width the artwork covers, 0..1.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float ImageScale
    {
        get => _imageScale;
        set { _imageScale = Math.Clamp(value, 0.02f, 1f); Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.Clear(BackColor);

        int size = Math.Min(ClientSize.Width, ClientSize.Height) - 24;
        if (size < 40)
            return;

        var lens = new Rectangle((ClientSize.Width - size) / 2, (ClientSize.Height - size) / 2, size, size);

        // lens body
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(lens);
            using var body = new PathGradientBrush(path)
            {
                CenterColor = Color.FromArgb(18, 20, 22),
                SurroundColors = new[] { Color.FromArgb(6, 7, 8) },
            };
            g.FillEllipse(body, lens);
        }

        if (_image is not null)
        {
            var state = g.Save();
            using (var clip = new GraphicsPath())
            {
                clip.AddEllipse(lens);
                g.SetClip(clip);
            }

            var attrs = new ImageAttributes();
            float a = Math.Clamp(_opacity, 0f, 1f);
            float mul = Math.Clamp(_intensity, 0f, 4f);
            attrs.SetColorMatrix(new ColorMatrix(new[]
            {
                new[] { _tint.R / 255f * mul, 0f, 0f, 0f, 0f },
                new[] { 0f, _tint.G / 255f * mul, 0f, 0f, 0f },
                new[] { 0f, 0f, _tint.B / 255f * mul, 0f, 0f },
                new[] { 0f, 0f, 0f, a, 0f },
                new[] { 0f, 0f, 0f, 0f, 1f },
            }));

            // The lens shows VisibleFraction of the canvas, so the artwork covers
            // ImageScale of the lens width.
            Rectangle art = ArtRect();

            g.DrawImage(_image, art, 0, 0, _image.Width, _image.Height, GraphicsUnit.Pixel, attrs);
            g.Restore(state);
            attrs.Dispose();
        }

        // vignette + rim
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(lens);
            using var vignette = new PathGradientBrush(path)
            {
                CenterColor = Color.FromArgb(0, 0, 0, 0),
                SurroundColors = new[] { Color.FromArgb(200, 0, 0, 0) },
            };
            g.FillEllipse(vignette, lens);
        }
        using var pen = new Pen(Color.FromArgb(90, 110, 120), 2f);
        g.DrawEllipse(pen, lens);

        using var cross = new Pen(Color.FromArgb(70, 120, 130), 1f);
        g.DrawLine(cross, lens.Left, lens.Top + lens.Height / 2, lens.Left + 10, lens.Top + lens.Height / 2);
        g.DrawLine(cross, lens.Right - 10, lens.Top + lens.Height / 2, lens.Right, lens.Top + lens.Height / 2);

        using var font = new Font("Segoe UI", 8f);
        using var brush = new SolidBrush(Color.FromArgb(150, 170, 175));
        g.DrawString("approximate in-game look", font, brush, 8, ClientSize.Height - 20);
    }

    // The lens rectangle, recomputed from the current client size.
    private Rectangle Lens()
    {
        int size = Math.Min(ClientSize.Width, ClientSize.Height) - 24;
        if (size < 40)
            return Rectangle.Empty;
        return new Rectangle((ClientSize.Width - size) / 2, (ClientSize.Height - size) / 2, size, size);
    }

    // The rectangle the artwork is drawn in, allowing the drag offset.
    private Rectangle ArtRect()
    {
        if (_image is null)
            return Rectangle.Empty;
        var lens = Lens();
        if (lens.Width < 2)
            return Rectangle.Empty;
        int artSize = Math.Max(2, (int)Math.Round(lens.Width * Math.Clamp(_imageScale, 0.02f, 1f)));
        return new Rectangle(
            lens.Left + (lens.Width - artSize) / 2 + _dragOffset.X,
            lens.Top + (lens.Height - artSize) / 2 + _dragOffset.Y,
            artSize, artSize);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_image is null || e.Button != MouseButtons.Left)
            return;
        var art = ArtRect();
        if (art.Contains(e.X, e.Y))
        {
            _dragging = true;
            _lastMouse = new Point(e.X, e.Y);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging)
        {
            // Hover feedback: show a move cursor when the artwork is under the pointer.
            var hover = ArtRect();
            Cursor = _image is not null && hover.Contains(e.X, e.Y) ? Cursors.SizeAll : Cursors.Default;
            return;
        }
        if (e.Button != MouseButtons.Left)
            return;

        _dragOffset = new Point(
            _dragOffset.X + e.X - _lastMouse.X,
            _dragOffset.Y + e.Y - _lastMouse.Y);
        _lastMouse = new Point(e.X, e.Y);
        ClampDrag();
        Invalidate();
    }

    // Keep the artwork's centre inside the lens so it can never be dragged
    // completely out of view.
    private void ClampDrag()
    {
        var lens = Lens();
        if (lens.Width < 2)
            return;
        int margin = 20;
        int limitX = Math.Max(0, lens.Width / 2 - margin);
        int limitY = Math.Max(0, lens.Height / 2 - margin);
        _dragOffset = new Point(
            Math.Clamp(_dragOffset.X, -limitX, limitX),
            Math.Clamp(_dragOffset.Y, -limitY, limitY));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragging = false;
    }

    private Point _lastMouse;
}
