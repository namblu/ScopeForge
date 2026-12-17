using System.Drawing;
using System.Windows.Forms;

namespace ScopeForge.UI;

/// <summary>
/// Per-pixel editor for a reticle image. The edited bitmap is returned via
/// <see cref="Edited"/> when the dialog is closed with OK.
/// </summary>
public sealed class PixelEditorForm : Form
{
    private readonly Bitmap _orig;
    private Bitmap _bmp;
    private readonly PictureBox _pb;
    private readonly ComboBox _colors;
    private readonly NumericUpDown _brush;
    private bool _paintMode = true;
    private bool _mouseDown;

    public Bitmap? Edited { get; private set; }

    public PixelEditorForm(Image source, string title, bool dark = false)
    {
        Text = title;
        _orig = new Bitmap(source);
        _bmp = new Bitmap(_orig);

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 28, AutoSize = true, WrapContents = false };

        _colors = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        _colors.Items.Add(Color.Black);
        _colors.Items.Add(Color.White);
        _colors.Items.Add(Color.Red);
        _colors.Items.Add(Color.Green);
        _colors.Items.Add(Color.Blue);
        _colors.Items.Add(Color.Yellow);
        _colors.Items.Add(Color.Magenta);
        _colors.Items.Add(Color.Cyan);
        _colors.SelectedIndex = 1;

        _brush = new NumericUpDown { Minimum = 1, Maximum = 10, Value = 1, Width = 44 };

        var paintBtn = new Button { Text = "Paint", AutoSize = true };
        var clearBtn = new Button { Text = "Clear", AutoSize = true };
        paintBtn.Click += (_, _) => SetTool(true);
        clearBtn.Click += (_, _) => SetTool(false);

        top.Controls.Add(_colors);
        top.Controls.Add(_brush);
        top.Controls.Add(paintBtn);
        top.Controls.Add(clearBtn);

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 28, AutoSize = true, WrapContents = false };
        var okBtn = new Button { Text = "OK", AutoSize = true };
        var cancelBtn = new Button { Text = "Cancel", AutoSize = true };
        okBtn.Click += (_, _) => DialogResult = DialogResult.OK;
        cancelBtn.Click += (_, _) => DialogResult = DialogResult.Cancel;
        bottom.Controls.Add(okBtn);
        bottom.Controls.Add(cancelBtn);

        _pb = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Normal };
        _pb.MouseDown += Pb_MouseDown;
        _pb.MouseMove += Pb_MouseMove;
        _pb.MouseUp += Pb_MouseUp;

        Controls.Add(top);
        Controls.Add(_pb);
        Controls.Add(bottom);
        AcceptButton = okBtn;
        CancelButton = cancelBtn;

        Theme.Apply(this, dark);
    }

    void SetTool(bool paint)
    {
        _paintMode = paint;
        foreach (Control c in Controls.OfType<Button>())
            c.BackColor = string.Equals(c.Text, paint ? "Paint" : "Clear", StringComparison.Ordinal)
                ? SystemColors.Highlight
                : SystemColors.Window;
    }

    void Pb_MouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
            return;
        _mouseDown = true;
        PaintAt(e.X, e.Y);
    }

    void Pb_MouseMove(object? sender, MouseEventArgs e)
    {
        if (!_mouseDown || e.Button != MouseButtons.Left)
            return;
        PaintAt(e.X, e.Y);
    }

    void Pb_MouseUp(object? sender, MouseEventArgs e) => _mouseDown = false;

    void PaintAt(int clientX, int clientY)
    {
        // With SizeMode.Normal the picture is drawn top-left at its natural
        // size, so client coordinates map straight to image coordinates.
        int ix = clientX;
        int iy = clientY;
        if (ix < 0 || iy < 0 || ix >= _bmp.Width || iy >= _bmp.Height)
            return;

        int b = (int)_brush.Value;
        Color c = Color.Black;
        if (_paintMode && _colors.SelectedItem is Color cc)
            c = cc;

        for (int dx = -b; dx <= b; dx++)
            for (int dy = -b; dy <= b; dy++)
            {
                int x = ix + dx, y = iy + dy;
                if (x < 0 || x >= _bmp.Width || y < 0 || y >= _bmp.Height)
                    continue;
                _bmp.SetPixel(x, y, c);
            }
        _pb.Invalidate();
    }

    void Reset()
    {
        _bmp?.Dispose();
        _bmp = new Bitmap(_orig);
        _pb.Image = _bmp;
        _pb.Invalidate();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        bool keep = DialogResult == DialogResult.OK || DialogResult == DialogResult.Yes;
        if (!keep)
            _bmp?.Dispose();
        if (keep)
            Edited = _bmp;
        base.OnFormClosing(e);
    }
}
