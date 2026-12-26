using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using ScopeForge.Core;

namespace ScopeForge.UI;

/// <summary>
/// Approximate in-game look: the reticle image composited inside the sight's
/// window (circle, rounded square or rounded rectangle). This is a guide only -
/// the real projection is driven by the material's ReticuleScale. The image can
/// be dragged with the mouse; that only affects the preview.
/// </summary>
public sealed class PreviewPanel : Control
{
    Image? _image;
    float _intensity = 1f;
    float _opacity = 1f;
    float _imageScale = 1f;
    Color _tint = Color.White;

    LensShape _shape = LensShape.Circle;
    float _lensAspect = 1f;
    float _lensCorner = 0.2f;
    Image? _backdrop;
    bool _showGuides;

    private Point _dragOffset = Point.Empty;
    private bool _dragging;
    private Point _lastMouse;

    public PreviewPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        SetStyle(ControlStyles.Selectable, true);
        TabStop = false;
        BackColor = Color.FromArgb(24, 26, 28);
    }

    /// <summary>Raised when the mouse wheel is turned over the preview. +1 = bigger, -1 = smaller.</summary>
    public event Action<int>? ZoomStep;

    /// <summary>Raised after the user drags the artwork or centres it.</summary>
    public event Action? OffsetChanged;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Image? Image
    {
        get => _image;
        set
        {
            bool changed = !ReferenceEquals(_image, value);
            _image = value;
            if (changed)
                _dragOffset = Point.Empty; // a new image starts centred
            Invalidate();
        }
    }

    /// <summary>Puts the artwork back in the centre of the lens.</summary>
    public void CenterImage()
    {
        if (_dragOffset.IsEmpty)
            return;
        _dragOffset = Point.Empty;
        Invalidate();
        OffsetChanged?.Invoke();
    }

    /// <summary>
    /// Centre offset of the artwork as a fraction of the lens width/height.
    /// The same fraction (scaled by the sight's visible fraction) moves the
    /// image in the exported texture.
    /// </summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PointF OffsetFraction
    {
        get
        {
            var lens = Lens();
            if (lens.Width < 2 || lens.Height < 2)
                return PointF.Empty;
            return new PointF((float)_dragOffset.X / lens.Width, (float)_dragOffset.Y / lens.Height);
        }
        set
        {
            var lens = Lens();
            if (lens.Width < 2 || lens.Height < 2)
            {
                _dragOffset = Point.Empty;
            }
            else
            {
                _dragOffset = new Point(
                    (int)Math.Round(value.X * lens.Width),
                    (int)Math.Round(value.Y * lens.Height));
                ClampDrag();
            }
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

    /// <summary>
    /// How much bigger than the lens window the artwork is drawn, as a fraction
    /// of the lens: 1 fits the window exactly, &gt;1 is enlarged and cropped by it.
    /// </summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float ImageScale
    {
        get => _imageScale;
        set { _imageScale = Math.Clamp(value, 0.02f, 4f); Invalidate(); }
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public LensShape Shape
    {
        get => _shape;
        set { _shape = value; Invalidate(); }
    }

    /// <summary>Window width / height. 1 = square, 0.75 = taller than wide.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float LensAspect
    {
        get => _lensAspect;
        set { _lensAspect = Math.Clamp(value, 0.25f, 4f); Invalidate(); }
    }

    /// <summary>Corner radius as a fraction of the shorter side (rounded shapes only).</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float LensCorner
    {
        get => _lensCorner;
        set { _lensCorner = Math.Clamp(value, 0.02f, 0.5f); Invalidate(); }
    }

    /// <summary>Scene image shown through the lens, behind the reticle.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Image? Backdrop
    {
        get => _backdrop;
        set { _backdrop = value; Invalidate(); }
    }

    /// <summary>Draw horizontal and vertical lines through the centre of the lens.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowGuides
    {
        get => _showGuides;
        set { _showGuides = value; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(BackColor);

        var lens = Lens();
        if (lens.Width < 40 || lens.Height < 40)
            return;

        using var lensPath = LensPath(lens);

        // lens body
        using (var body = new PathGradientBrush(lensPath)
        {
            CenterColor = Color.FromArgb(18, 20, 22),
            SurroundColors = new[] { Color.FromArgb(6, 7, 8) },
        })
        {
            g.FillPath(body, lensPath);
        }

        if (_backdrop is not null || _image is not null)
        {
            var state = g.Save();
            g.SetClip(lensPath);

            if (_backdrop is not null)
                DrawBackdrop(g, lens);

            if (_image is not null)
            {
                using var attrs = new ImageAttributes();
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

                var art = ArtRect();
                DrawImageAspectPreserving(g, art, _image, attrs);
            }

            g.Restore(state);
        }

        // vignette + rim
        using (var vignette = new PathGradientBrush(lensPath)
        {
            CenterColor = Color.FromArgb(0, 0, 0, 0),
            SurroundColors = new[] { Color.FromArgb(200, 0, 0, 0) },
        })
        {
            g.FillPath(vignette, lensPath);
        }
        using (var pen = new Pen(Color.FromArgb(90, 110, 120), 2f))
            g.DrawPath(pen, lensPath);

        if (_showGuides)
        {
            int midY = lens.Top + lens.Height / 2;
            int midX = lens.Left + lens.Width / 2;
            using var guide = new Pen(Color.FromArgb(170, 110, 215, 235), 1f);
            g.DrawLine(guide, lens.Left, midY, lens.Right, midY);
            g.DrawLine(guide, midX, lens.Top, midX, lens.Bottom);
        }

        using (var cross = new Pen(Color.FromArgb(70, 120, 130), 1f))
        {
            int midY = lens.Top + lens.Height / 2;
            int midX = lens.Left + lens.Width / 2;
            g.DrawLine(cross, lens.Left, midY, lens.Left + 10, midY);
            g.DrawLine(cross, lens.Right - 10, midY, lens.Right, midY);
            g.DrawLine(cross, midX, lens.Top, midX, lens.Top + 10);
            g.DrawLine(cross, midX, lens.Bottom - 10, midX, lens.Bottom);
        }

        using var font = new Font("Segoe UI", 8f);
        using var brush = new SolidBrush(Color.FromArgb(150, 170, 175));
        g.DrawString("approximate in-game look", font, brush, 8, ClientSize.Height - 20);
    }

    // The window rectangle for the current aspect ratio, fitted to the panel.
    private Rectangle Lens()
    {
        int availW = ClientSize.Width - 24;
        int availH = ClientSize.Height - 24;
        if (availW < 40 || availH < 40)
            return Rectangle.Empty;

        float aspect = Math.Clamp(_lensAspect, 0.25f, 4f);
        int h = availH;
        int w = (int)Math.Round(h * aspect);
        if (w > availW)
        {
            w = availW;
            h = (int)Math.Round(w / aspect);
        }
        return new Rectangle((ClientSize.Width - w) / 2, (ClientSize.Height - h) / 2, w, h);
    }

    private GraphicsPath LensPath(Rectangle lens)
    {
        var path = new GraphicsPath();
        if (_shape == LensShape.Circle)
        {
            path.AddEllipse(lens);
            return path;
        }

        float r = Math.Max(2f, Math.Min(lens.Width, lens.Height) * _lensCorner);
        r = Math.Min(r, Math.Min(lens.Width, lens.Height) / 2f);
        path.AddArc(lens.Left, lens.Top, r * 2f, r * 2f, 180f, 90f);
        path.AddArc(lens.Right - r * 2f, lens.Top, r * 2f, r * 2f, 270f, 90f);
        path.AddArc(lens.Right - r * 2f, lens.Bottom - r * 2f, r * 2f, r * 2f, 0f, 90f);
        path.AddArc(lens.Left, lens.Bottom - r * 2f, r * 2f, r * 2f, 90f, 90f);
        path.CloseFigure();
        return path;
    }

    // Draws the scene image over the whole lens (cover-fit, centred).
    private void DrawBackdrop(Graphics g, Rectangle lens)
    {
        if (_backdrop is null || _backdrop.Width <= 0 || _backdrop.Height <= 0)
            return;

        float scale = Math.Max((float)lens.Width / _backdrop.Width, (float)lens.Height / _backdrop.Height);
        int w = (int)Math.Ceiling(_backdrop.Width * scale);
        int h = (int)Math.Ceiling(_backdrop.Height * scale);
        var dest = new Rectangle(lens.Left + (lens.Width - w) / 2, lens.Top + (lens.Height - h) / 2, w, h);
        g.DrawImage(_backdrop, dest);
    }

    // Draws the image into the art rect without stretching it: the image keeps
    // its own aspect ratio and is centred inside the rect (contain-fit).
    private void DrawImageAspectPreserving(Graphics g, Rectangle art, Image image, ImageAttributes attrs)
    {
        if (image is null || image.Width <= 0 || image.Height <= 0)
            return;

        float scale = Math.Min((float)art.Width / image.Width, (float)art.Height / image.Height);
        int w = Math.Max(1, (int)Math.Round(image.Width * scale));
        int h = Math.Max(1, (int)Math.Round(image.Height * scale));
        var dest = new Rectangle(
            art.Left + (art.Width - w) / 2,
            art.Top + (art.Height - h) / 2,
            w, h);

        // Shrinking a high-resolution image looks best with bicubic filtering;
        // enlarging (e.g. small pixel-art reticles) stays sharp with nearest
        // neighbour instead of turning soft and blurry.
        var oldInterp = g.InterpolationMode;
        var oldOffset = g.PixelOffsetMode;
        if (scale > 1.001f)
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
        }
        try
        {
            g.DrawImage(image, dest, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attrs);
        }
        finally
        {
            g.InterpolationMode = oldInterp;
            g.PixelOffsetMode = oldOffset;
        }
    }

    // The rectangle the artwork is drawn in, allowing the drag offset.
    private Rectangle ArtRect()
    {
        if (_image is null)
            return Rectangle.Empty;
        var lens = Lens();
        if (lens.Width < 2 || lens.Height < 2)
            return Rectangle.Empty;

        float scale = Math.Clamp(_imageScale, 0.02f, 4f);
        int artW = Math.Max(2, (int)Math.Round(lens.Width * scale));
        int artH = Math.Max(2, (int)Math.Round(lens.Height * scale));
        return new Rectangle(
            lens.Left + (lens.Width - artW) / 2 + _dragOffset.X,
            lens.Top + (lens.Height - artH) / 2 + _dragOffset.Y,
            artW, artH);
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
        OffsetChanged?.Invoke();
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

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        // Take focus so the wheel goes to the preview while the pointer is over it.
        if (CanFocus)
            Focus();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_image is null || e.Delta == 0)
            return;
        ZoomStep?.Invoke(e.Delta > 0 ? 1 : -1);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragging = false;
    }
}
