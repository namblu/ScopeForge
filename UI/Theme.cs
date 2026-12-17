using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ScopeForge.UI;

/// <summary>
/// Applies (or removes) the dark colour scheme on a form and every control in
/// it. Light mode restores the normal Windows system colours.
/// </summary>
internal static class Theme
{
    // ---- dark palette ----------------------------------------------------
    public static readonly Color FormBack = Color.FromArgb(28, 30, 34);
    public static readonly Color InputBack = Color.FromArgb(22, 24, 28);
    public static readonly Color ButtonBack = Color.FromArgb(58, 62, 70);
    public static readonly Color ButtonHover = Color.FromArgb(76, 81, 92);
    public static readonly Color ButtonDown = Color.FromArgb(44, 47, 54);
    public static readonly Color Border = Color.FromArgb(70, 74, 82);
    public static readonly Color Text = Color.FromArgb(232, 234, 238);
    public static readonly Color MenuBack = Color.FromArgb(24, 26, 30);
    public static readonly Color MenuHover = Color.FromArgb(54, 60, 70);
    public static readonly Color StatusBack = Color.FromArgb(22, 24, 28);

    static readonly ToolStripProfessionalRenderer DarkRenderer =
        new(new DarkColorTable()) { RoundedEdges = false };

    /// <summary>Applies dark or light colours to a whole form, including its title bar.</summary>
    public static void Apply(Form form, bool dark)
    {
        form.SuspendLayout();
        try
        {
            form.BackColor = dark ? FormBack : SystemColors.Control;
            form.ForeColor = dark ? Text : SystemColors.ControlText;
            foreach (Control child in form.Controls)
                ApplyControl(child, dark);
        }
        finally
        {
            form.ResumeLayout(true);
        }

        if (form.IsHandleCreated)
        {
            ApplyTitleBar(form, dark);
        }
        else
        {
            void OnCreated(object? sender, EventArgs e)
            {
                form.HandleCreated -= OnCreated;
                ApplyTitleBar(form, dark);
            }
            form.HandleCreated += OnCreated;
        }

        form.Invalidate(true);
    }

    static void ApplyControl(Control c, bool dark)
    {
        switch (c)
        {
            case ToolStrip strip:
                ApplyToolStrip(strip, dark);
                return;

            case PreviewPanel:
                return; // the preview viewport is always dark

            case Button b:
                ApplyButton(b, dark);
                return;

            case TextBoxBase tb:
                tb.BackColor = dark ? InputBack : SystemColors.Window;
                tb.ForeColor = dark ? Text : SystemColors.WindowText;
                tb.BorderStyle = dark ? BorderStyle.FixedSingle : BorderStyle.Fixed3D;
                return;

            case NumericUpDown num:
                num.BackColor = dark ? InputBack : SystemColors.Window;
                num.ForeColor = dark ? Text : SystemColors.WindowText;
                num.BorderStyle = dark ? BorderStyle.FixedSingle : BorderStyle.Fixed3D;
                return;

            case ComboBox cb:
                cb.FlatStyle = dark ? FlatStyle.Flat : FlatStyle.Standard;
                cb.BackColor = dark ? InputBack : SystemColors.Window;
                cb.ForeColor = dark ? Text : SystemColors.WindowText;
                return;

            case ListBox lb:
                lb.BackColor = dark ? InputBack : SystemColors.Window;
                lb.ForeColor = dark ? Text : SystemColors.WindowText;
                lb.BorderStyle = dark ? BorderStyle.FixedSingle : BorderStyle.Fixed3D;
                return;

            case ListView lv:
                lv.BackColor = dark ? InputBack : SystemColors.Window;
                lv.ForeColor = dark ? Text : SystemColors.WindowText;
                lv.BorderStyle = dark ? BorderStyle.FixedSingle : BorderStyle.Fixed3D;
                return;

            case PictureBox pb:
                pb.BackColor = dark ? FormBack : SystemColors.Control;
                return;

            case Label l:
                l.ForeColor = dark ? Text : SystemColors.ControlText;
                return;

            case CheckBox chk:
                chk.ForeColor = dark ? Text : SystemColors.ControlText;
                return;

            case RadioButton rb:
                rb.ForeColor = dark ? Text : SystemColors.ControlText;
                return;

            case GroupBox gb:
                gb.BackColor = dark ? FormBack : SystemColors.Control;
                gb.ForeColor = dark ? Text : SystemColors.ControlText;
                break;

            case Panel p: // also covers FlowLayoutPanel and TableLayoutPanel
                p.BackColor = dark ? FormBack : SystemColors.Control;
                p.ForeColor = dark ? Text : SystemColors.ControlText;
                break;

            default:
                return;
        }

        foreach (Control child in c.Controls)
            ApplyControl(child, dark);
    }

    static void ApplyButton(Button b, bool dark)
    {
        if (dark)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = ButtonBack;
            b.ForeColor = Text;
            b.UseVisualStyleBackColor = false;
            b.FlatAppearance.BorderColor = Border;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.MouseOverBackColor = ButtonHover;
            b.FlatAppearance.MouseDownBackColor = ButtonDown;
        }
        else
        {
            b.FlatStyle = FlatStyle.Standard;
            b.BackColor = SystemColors.Control;
            b.ForeColor = SystemColors.ControlText;
            b.UseVisualStyleBackColor = true;
        }
    }

    static void ApplyToolStrip(ToolStrip strip, bool dark)
    {
        strip.Renderer = dark ? DarkRenderer : null;
        strip.BackColor = dark ? (strip is StatusStrip ? StatusBack : MenuBack) : SystemColors.Control;
        strip.ForeColor = dark ? Text : SystemColors.ControlText;

        foreach (ToolStripItem item in strip.Items)
            ApplyToolStripItem(item, dark);
    }

    static void ApplyToolStripItem(ToolStripItem item, bool dark)
    {
        item.ForeColor = dark ? Text : SystemColors.ControlText;

        if (item is ToolStripDropDownItem dd)
        {
            var drop = dd.DropDown;
            drop.Renderer = dark ? DarkRenderer : null;
            drop.BackColor = dark ? MenuBack : SystemColors.Control;
            drop.ForeColor = dark ? Text : SystemColors.ControlText;

            foreach (ToolStripItem child in dd.DropDownItems)
                ApplyToolStripItem(child, dark);
        }
    }

    // ---- dark title bar (Windows 10 1809+ / Windows 11) ------------------

    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    public static void ApplyTitleBar(Form form, bool dark)
    {
        if (!form.IsHandleCreated)
            return;

        try
        {
            int value = dark ? 1 : 0;
            int hr = DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int));
            if (hr != 0)
                hr = DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref value, sizeof(int));

            if (hr == 0)
            {
                const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002,
                    SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010, SWP_FRAMECHANGED = 0x0020;
                SetWindowPos(form.Handle, IntPtr.Zero, 0, 0, 0, 0,
                    SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
            }
        }
        catch
        {
            // Older Windows or no DWM: the form simply keeps its normal title bar.
        }
    }

    sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => MenuBack;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => MenuHover;
        public override Color MenuItemSelected => MenuHover;
        public override Color MenuItemSelectedGradientBegin => MenuHover;
        public override Color MenuItemSelectedGradientEnd => MenuHover;
        public override Color MenuItemPressedGradientBegin => MenuHover;
        public override Color MenuItemPressedGradientMiddle => MenuHover;
        public override Color MenuItemPressedGradientEnd => MenuHover;
        public override Color ImageMarginGradientBegin => MenuBack;
        public override Color ImageMarginGradientMiddle => MenuBack;
        public override Color ImageMarginGradientEnd => MenuBack;
        public override Color ImageMarginRevealedGradientBegin => MenuBack;
        public override Color ImageMarginRevealedGradientMiddle => MenuBack;
        public override Color ImageMarginRevealedGradientEnd => MenuBack;
        public override Color MenuStripGradientBegin => MenuBack;
        public override Color MenuStripGradientEnd => MenuBack;
        public override Color ToolStripGradientBegin => MenuBack;
        public override Color ToolStripGradientMiddle => MenuBack;
        public override Color ToolStripGradientEnd => MenuBack;
        public override Color ToolStripBorder => Border;
        public override Color ToolStripPanelGradientBegin => MenuBack;
        public override Color ToolStripPanelGradientEnd => MenuBack;
        public override Color StatusStripGradientBegin => StatusBack;
        public override Color StatusStripGradientEnd => StatusBack;
        public override Color SeparatorDark => Border;
        public override Color SeparatorLight => Border;
        public override Color OverflowButtonGradientBegin => MenuBack;
        public override Color OverflowButtonGradientMiddle => MenuBack;
        public override Color OverflowButtonGradientEnd => MenuBack;
        public override Color GripDark => Border;
        public override Color GripLight => MenuBack;
        public override Color CheckBackground => MenuHover;
        public override Color CheckSelectedBackground => MenuHover;
        public override Color CheckPressedBackground => MenuHover;
        public override Color ButtonSelectedHighlight => MenuHover;
        public override Color ButtonSelectedHighlightBorder => MenuHover;
        public override Color ButtonSelectedGradientBegin => MenuHover;
        public override Color ButtonSelectedGradientMiddle => MenuHover;
        public override Color ButtonSelectedGradientEnd => MenuHover;
        public override Color ButtonSelectedBorder => MenuHover;
        public override Color ButtonPressedHighlight => MenuHover;
        public override Color ButtonPressedHighlightBorder => MenuHover;
        public override Color ButtonPressedGradientBegin => MenuHover;
        public override Color ButtonPressedGradientMiddle => MenuHover;
        public override Color ButtonPressedGradientEnd => MenuHover;
        public override Color ButtonPressedBorder => MenuHover;
        public override Color ButtonCheckedHighlight => MenuHover;
        public override Color ButtonCheckedHighlightBorder => MenuHover;
        public override Color ButtonCheckedGradientBegin => MenuHover;
        public override Color ButtonCheckedGradientMiddle => MenuHover;
        public override Color ButtonCheckedGradientEnd => MenuHover;
    }
}
