using System.Drawing;
using System.Windows.Forms;
using ScopeForge.Core;

namespace ScopeForge.UI;

/// <summary>
/// Export dialog: collects the mod name, author and output folder, then asks
/// the main form to run the build.
/// </summary>
public sealed class ExportForm : Form
{
    readonly AppSettings _settings;
    readonly ModSpec _spec;

    readonly TextBox _nameBox = new();
    readonly TextBox _authorBox = new();
    readonly TextBox _outputBox = new();
    readonly TextBox _iconBox = new();

    /// <summary>True when the user pressed "Export mod" (the dialog closed with OK).</summary>
    public bool StartRequested { get; private set; }

    public ExportForm(AppSettings settings, ModSpec spec)
    {
        _settings = settings;
        _spec = spec;

        Text = "Export mod";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(580, 252);
        Font = new Font("Segoe UI", 9f);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 5,
            Padding = new Padding(12, 12, 12, 8),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        // Mod name
        layout.Controls.Add(Label("Mod name"), 0, 0);
        _nameBox.Dock = DockStyle.Fill;
        _nameBox.Margin = new Padding(0, 4, 0, 4);
        _nameBox.Text = _spec.Name;
        layout.Controls.Add(_nameBox, 1, 0);

        // Author
        layout.Controls.Add(Label("Author"), 0, 1);
        _authorBox.Dock = DockStyle.Fill;
        _authorBox.Margin = new Padding(0, 4, 0, 4);
        _authorBox.Text = _spec.Author;
        layout.Controls.Add(_authorBox, 1, 1);

        // Output folder + browse
        layout.Controls.Add(Label("Output folder"), 0, 2);
        var outputRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 4, 0, 4),
        };
        outputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        outputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 36));
        _outputBox.Dock = DockStyle.Fill;
        _outputBox.Margin = new Padding(0, 0, 4, 0);
        _outputBox.Text = _spec.OutputRoot;
        var browse = new Button { Text = "...", Dock = DockStyle.Fill, Margin = new Padding(0) };
        browse.Click += (_, _) => BrowseOutput();
        outputRow.Controls.Add(_outputBox, 0, 0);
        outputRow.Controls.Add(browse, 1, 0);
        layout.Controls.Add(outputRow, 1, 2);

        // Mod thumbnail (optional): used as the mod icon in Arsenal.
        layout.Controls.Add(Label("Mod thumbnail"), 0, 3);
        var iconRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0, 4, 0, 4),
        };
        iconRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        iconRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 36));
        iconRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 36));
        _iconBox.Dock = DockStyle.Fill;
        _iconBox.Margin = new Padding(0, 0, 4, 0);
        _iconBox.PlaceholderText = "optional image (PNG/JPG)";
        _iconBox.Text = _spec.ModThumbnailPath ?? "";
        var iconBrowse = new Button { Text = "...", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 4, 0) };
        iconBrowse.Click += (_, _) => BrowseIcon();
        var iconClear = new Button { Text = "X", Dock = DockStyle.Fill, Margin = new Padding(0) };
        iconClear.Click += (_, _) => _iconBox.Text = "";
        iconRow.Controls.Add(_iconBox, 0, 0);
        iconRow.Controls.Add(iconBrowse, 1, 0);
        iconRow.Controls.Add(iconClear, 2, 0);
        layout.Controls.Add(iconRow, 1, 3);

        // Buttons: the existing "Export mod" button lives here now.
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(0, 6, 0, 0),
        };
        var closeBtn = new Button { Text = "Close", AutoSize = true, MinimumSize = new Size(88, 28) };
        closeBtn.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        var exportBtn = new Button { Text = "Export mod", AutoSize = true, MinimumSize = new Size(104, 28) };
        exportBtn.Click += (_, _) => ConfirmExport();
        buttons.Controls.Add(closeBtn);
        buttons.Controls.Add(exportBtn);
        layout.Controls.Add(buttons, 0, 4);
        layout.SetColumnSpan(buttons, 2);

        Controls.Add(layout);
        AcceptButton = exportBtn;
        CancelButton = closeBtn;

        Theme.Apply(this, _settings.DarkTheme);
    }

    static Label Label(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(0, 6, 6, 0),
    };

    void BrowseOutput()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Where should generated mods go?",
            SelectedPath = Directory.Exists(_outputBox.Text) ? _outputBox.Text : "",
        };
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _outputBox.Text = dlg.SelectedPath;
            _settings.OutputRoot = dlg.SelectedPath;
            _settings.Save();
        }
    }

    void BrowseIcon()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Choose a mod thumbnail",
            Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tif;*.tiff|All files|*.*",
        };
        if (dlg.ShowDialog(this) == DialogResult.OK)
            _iconBox.Text = dlg.FileName;
    }

    void ConfirmExport()
    {
        if (string.IsNullOrWhiteSpace(_outputBox.Text))
        {
            BrowseOutput();
            if (string.IsNullOrWhiteSpace(_outputBox.Text))
                return;
        }

        _spec.Name = string.IsNullOrWhiteSpace(_nameBox.Text) ? "My Custom Scopes" : _nameBox.Text.Trim();
        _spec.Author = _authorBox.Text.Trim();
        _spec.OutputRoot = _outputBox.Text.Trim();
        _spec.ModThumbnailPath = string.IsNullOrWhiteSpace(_iconBox.Text) ? null : _iconBox.Text.Trim();

        _settings.ModName = _spec.Name;
        _settings.Author = _spec.Author;
        _settings.OutputRoot = _spec.OutputRoot;
        _settings.ModThumbnailPath = _spec.ModThumbnailPath;
        _settings.Save();

        StartRequested = true;
        DialogResult = DialogResult.OK;
        Close();
    }
}
