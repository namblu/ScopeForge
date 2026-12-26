using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using ScopeForge.Core;

namespace ScopeForge.UI;

public sealed class MainForm : Form
{
    readonly AppSettings _settings = AppSettings.Load();
    readonly ModSpec _spec = new();

    ITemplateSource? _source;
    CancellationTokenSource? _cts;
    Image? _previewSourceImage;
    string? _previewSourcePath;

    readonly ListBox _scopeList = new();
    readonly ListView _images = new();
    readonly ImageList _thumbs = new();
    readonly PreviewPanel _preview = new();
    readonly NumericUpDown _intensity = new();
    readonly NumericUpDown _opacity = new();
    readonly CheckBox _includeOriginal = new();
    readonly CheckBox _removeCasing = new();
    readonly CheckBox _srgbLinear = new();
    readonly CheckBox _createZip = new();
    readonly CheckBox _darkTheme = new();
    readonly CheckBox _centerGuides = new();
    readonly ToolStripMenuItem _darkThemeMenu = new("Dark &theme") { CheckOnClick = true };
    bool _syncingTheme;
    readonly NumericUpDown _size = new();
    readonly NumericUpDown _previewSize = new();
    bool _syncingSize;
    readonly ComboBox _backdropBox = new();
    readonly Image?[] _backgrounds = LoadBackgrounds();

    static readonly string[] BackdropNames =
    {
        "None", "Scene 1", "Scene 2", "Scene 3",
        "Red", "Green", "Blue", "Yellow", "Magenta", "Cyan", "Black", "White",
    };
    readonly ToolStripProgressBar _progressBar = new();
    readonly ToolStripStatusLabel _statusLabel = new();
    readonly ToolStripStatusLabel _templateLabel = new();

    public MainForm()
    {
        Text = "ScopeForge - Helldivers 2 reticle generator";
        Width = 1180;
        Height = 800;
        MinimumSize = new Size(940, 640);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9f);

        BuildUi();
        LoadSettingsIntoUi();
        Theme.Apply(this, _settings.DarkTheme);

        Shown += (_, _) => LoadBuiltInTemplate();
    }

    // ------------------------------------------------------------------ UI

    void BuildUi()
    {
        var menu = new MenuStrip();
        var fileMenu = new ToolStripMenuItem("&File");
        fileMenu.DropDownItems.Add("Import mod folder...", null, (_, _) => ImportModFolder());
        fileMenu.DropDownItems.Add("Export mod...", null, (_, _) => OpenExportDialog());
        fileMenu.DropDownItems.Add(new ToolStripSeparator());
        fileMenu.DropDownItems.Add("Open output folder", null, (_, _) => OpenOutput());
        fileMenu.DropDownItems.Add(new ToolStripSeparator());
        fileMenu.DropDownItems.Add("Exit", null, (_, _) => Close());
        menu.Items.Add(fileMenu);

        var toolsMenu = new ToolStripMenuItem("&Tools");
        toolsMenu.DropDownItems.Add("Add probe pattern to selected sight", null, (_, _) => AddProbePattern());
        toolsMenu.DropDownItems.Add("Add probe pattern to every sight", null, (_, _) => AddProbePatternToAll());
        toolsMenu.DropDownItems.Add("Regenerate texconv.exe", null, (_, _) => RegenerateTexconv());
        menu.Items.Add(toolsMenu);

        var viewMenu = new ToolStripMenuItem("&View");
        _darkThemeMenu.CheckedChanged += (_, _) =>
        {
            if (!_syncingTheme)
                SetDarkTheme(_darkThemeMenu.Checked);
        };
        viewMenu.DropDownItems.Add(_darkThemeMenu);
        menu.Items.Add(viewMenu);

        var helpMenu = new ToolStripMenuItem("&Help");
        helpMenu.DropDownItems.Add("About", null, (_, _) => ShowAbout());
        menu.Items.Add(helpMenu);

        // Export button on the nav bar: opens the export window.
        var exportItem = new ToolStripButton("Export mod...")
        {
            Alignment = ToolStripItemAlignment.Right,
            DisplayStyle = ToolStripItemDisplayStyle.Text,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
        };
        exportItem.Click += (_, _) => OpenExportDialog();
        menu.Items.Add(exportItem);
        MainMenuStrip = menu;

        // ---- status strip -----------------------------------------------
        var status = new StatusStrip();
        _templateLabel.Text = "Template: not loaded";
        _templateLabel.Spring = false;
        _statusLabel.Spring = true;
        _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        _progressBar.Size = new Size(180, 16);
        _progressBar.Visible = false;
        status.Items.Add(_templateLabel);
        status.Items.Add(_statusLabel);
        status.Items.Add(_progressBar);

        // ---- main split --------------------------------------------------
        var main = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(8),
        };
        main.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 268));
        main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        // Left column: Sights on top, shrunk to fit its rows, with Options below it.
        int sightHeight = ScopeCatalog.Scopes.Count * (_scopeList.Font.Height + 4) + 2 + 38;

        var leftColumn = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0),
        };
        leftColumn.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        leftColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, sightHeight));
        leftColumn.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var leftGroup = new GroupBox { Text = "Sights", Dock = DockStyle.Fill, Padding = new Padding(6) };
        _scopeList.Dock = DockStyle.Fill;
        _scopeList.IntegralHeight = false;
        _scopeList.SelectedIndexChanged += (_, _) => OnScopeChanged();
        leftGroup.Controls.Add(_scopeList);
        leftColumn.Controls.Add(leftGroup, 0, 0);

        var right = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(6, 0, 0, 0),
        };
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 224));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        // images area
        var imagesPanel = new GroupBox { Text = "Reticle images for this sight", Dock = DockStyle.Fill, Padding = new Padding(6) };
        var imagesLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        imagesLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        imagesLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var tools = new FlowLayoutPanel { Dock = DockStyle.Fill, Height = 28, WrapContents = false };
        var addBtn = new Button { Text = "Add images...", AutoSize = true };
        addBtn.Click += (_, _) => AddImages();
        var removeBtn = new Button { Text = "Remove", AutoSize = true };
        removeBtn.Click += (_, _) => RemoveImages();
        var clearBtn = new Button { Text = "Clear", AutoSize = true };
        clearBtn.Click += (_, _) => ClearImages();
        var applyBtn = new Button { Text = "Apply to all sights", AutoSize = true };
        applyBtn.Click += (_, _) => ApplyToAll();
        var editBtn = new Button { Text = "Edit pixels...", AutoSize = true };
        editBtn.Click += (_, _) => EditPixels();
        tools.Controls.AddRange(new Control[] { addBtn, removeBtn, clearBtn, editBtn, applyBtn });

        _thumbs.ImageSize = new Size(96, 96);
        _thumbs.ColorDepth = ColorDepth.Depth32Bit;
        _images.View = View.LargeIcon;
        _images.LargeImageList = _thumbs;
        _images.MultiSelect = true;
        _images.Dock = DockStyle.Fill;
        _images.SelectedIndexChanged += (_, _) => UpdatePreview();
        _images.DoubleClick += (_, _) => AddImages();

        imagesLayout.Controls.Add(tools, 0, 0);
        imagesLayout.Controls.Add(_images, 0, 1);
        imagesPanel.Controls.Add(imagesLayout);

        // settings
        var settingsPanel = new GroupBox { Text = "Options", Dock = DockStyle.Fill, Padding = new Padding(8) };
        var settingsFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
        };

        var intensityLabel = new Label { Text = "Natural brightness (emissive intensity)", AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
        _intensity.DecimalPlaces = 2;
        _intensity.Increment = 0.05m;
        _intensity.Minimum = 0.05m;
        _intensity.Maximum = 100m;
        _intensity.Width = 90;
        _intensity.ValueChanged += (_, _) => UpdatePreview();

        var opacityLabel = new Label { Text = "Natural opacity", AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
        _opacity.DecimalPlaces = 2;
        _opacity.Increment = 0.05m;
        _opacity.Minimum = 0m;
        _opacity.Maximum = 1m;
        _opacity.Width = 90;
        _opacity.ValueChanged += (_, _) => UpdatePreview();

        _includeOriginal.Text = "Add an \"Original\" reticle option";
        _includeOriginal.AutoSize = true;
        _includeOriginal.Margin = new Padding(0, 12, 0, 0);
        _removeCasing.Text = "Offer casing removal for this sight";
        _removeCasing.AutoSize = true;
        _removeCasing.Margin = new Padding(0, 4, 0, 0);

        var sizeLabel = new Label
        {
            Text = "Reticle size (% of the texture canvas)",
            AutoSize = true,
            Margin = new Padding(0, 10, 0, 0),
        };
        _size.DecimalPlaces = 0;
        _size.Increment = 5m;
        _size.Minimum = 5m;
        _size.Maximum = 200m;
        _size.Width = 70;
        _size.Value = 100m;
        _size.ValueChanged += (_, _) => OnSizeInputChanged(_size);

        var sizeButtons = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            Margin = new Padding(0, 2, 0, 0),
        };
        var fitButton = new Button { Text = "Fit the sight", AutoSize = true };
        fitButton.Click += (_, _) => SetSizeForCurrent(Current?.Def.VisibleFraction ?? 1f);
        var stockButton = new Button { Text = "Like the original", AutoSize = true };
        stockButton.Click += (_, _) =>
        {
            if (Current is { } plan && plan.StockSpan > 0)
                SetSizeForCurrent(plan.StockSpan);
        };
        sizeButtons.Controls.AddRange(new Control[] { fitButton, stockButton });

        _srgbLinear.Text = "Colour-correct images (convert sRGB to linear)";
        _srgbLinear.AutoSize = true;
        _srgbLinear.Margin = new Padding(0, 4, 0, 0);
        _srgbLinear.CheckedChanged += (_, _) => UpdatePreview();

        _createZip.Text = "Also write a .zip I can drop into Arsenal";
        _createZip.AutoSize = true;
        _createZip.Margin = new Padding(0, 4, 0, 0);

        _darkTheme.Text = "Dark theme";
        _darkTheme.AutoSize = true;
        _darkTheme.Margin = new Padding(0, 4, 0, 0);
        _darkTheme.CheckedChanged += (_, _) =>
        {
            if (!_syncingTheme)
                SetDarkTheme(_darkTheme.Checked);
        };

        _centerGuides.Text = "Show centre lines in the preview";
        _centerGuides.AutoSize = true;
        _centerGuides.Margin = new Padding(0, 6, 0, 0);
        _centerGuides.CheckedChanged += (_, _) =>
        {
            _settings.ShowCenterGuides = _centerGuides.Checked;
            UpdatePreview();
        };

        var hint = new Label
        {
            Text = "Colour presets (Original / Natural / Cyan / Green / Yellow / Red)\nare always exported; pick one per scope inside Arsenal.",
            AutoSize = true,
            MaximumSize = new Size(232, 0),
            ForeColor = Color.DimGray,
            Margin = new Padding(0, 12, 0, 0),
        };

        var backdropLabel = new Label { Text = "Preview background", AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
        _backdropBox.DropDownStyle = ComboBoxStyle.DropDownList;
        _backdropBox.Items.AddRange(BackdropNames);
        _backdropBox.Width = 110;
        _backdropBox.SelectedIndexChanged += (_, _) =>
        {
            _settings.PreviewBackground = Math.Max(0, _backdropBox.SelectedIndex);
            UpdatePreview();
        };

        settingsFlow.Controls.AddRange(new Control[]
        {
            intensityLabel, _intensity, opacityLabel, _opacity,
            sizeLabel, _size, sizeButtons,
            _includeOriginal, _removeCasing, _srgbLinear, _createZip, _darkTheme,
            backdropLabel, _backdropBox, _centerGuides,
            hint,
        });
        settingsPanel.Controls.Add(settingsFlow);

        // preview
        var previewGroup = new GroupBox { Text = "Preview", Dock = DockStyle.Fill, Padding = new Padding(6) };
        var previewLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
        };
        previewLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        previewLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        previewLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));

        _preview.Dock = DockStyle.Fill;
        _preview.ZoomStep += StepPreviewSize;
        _preview.OffsetChanged += StorePreviewOffset;

        _previewSize.DecimalPlaces = 0;
        _previewSize.Increment = 5m;
        _previewSize.Minimum = 5m;
        _previewSize.Maximum = 200m;
        _previewSize.Value = 100m;
        _previewSize.Width = 64;
        _previewSize.TextAlign = HorizontalAlignment.Right;
        _previewSize.ValueChanged += (_, _) => OnSizeInputChanged(_previewSize);

        var previewSizeBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
        };
        previewSizeBar.Controls.Add(new Label
        {
            Text = "Image size % (scroll the preview to resize)",
            AutoSize = true,
            Margin = new Padding(0, 6, 6, 0),
        });
        previewSizeBar.Controls.Add(_previewSize);
        previewSizeBar.Controls.Add(new Label { Text = "%", AutoSize = true, Margin = new Padding(2, 6, 0, 0) });
        var centreButton = new Button { Text = "Centre image", AutoSize = true };
        centreButton.Click += (_, _) => _preview.CenterImage();
        previewSizeBar.Controls.Add(centreButton);

        previewLayout.Controls.Add(_preview, 0, 0);
        previewLayout.Controls.Add(previewSizeBar, 0, 1);
        previewGroup.Controls.Add(previewLayout);

        right.Controls.Add(imagesPanel, 0, 0);
        right.Controls.Add(previewGroup, 0, 1);

        leftColumn.Controls.Add(settingsPanel, 0, 1);
        main.Controls.Add(leftColumn, 0, 0);
        main.Controls.Add(right, 1, 0);

        Controls.Add(main);
        Controls.Add(status);
        Controls.Add(menu);

        RefreshScopeList();
    }

    static Image?[] LoadBackgrounds()
    {
        var asm = Assembly.GetExecutingAssembly();
        var list = new Image?[BackdropNames.Length - 1];

        // The three scene photos are embedded in the exe.
        for (int i = 0; i < 3; i++)
        {
            using var stream = asm.GetManifestResourceStream($"bg{i + 1}.png");
            if (stream is null)
                continue;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            ms.Position = 0;
            using var tmp = Image.FromStream(ms);
            list[i] = new Bitmap(tmp);
        }

        // Solid colour swatches, in the same order as BackdropNames.
        Color[] colours =
        {
            Color.Red, Color.Green, Color.Blue, Color.Yellow,
            Color.Magenta, Color.Cyan, Color.Black, Color.White,
        };
        for (int i = 0; i < colours.Length; i++)
            list[3 + i] = Solid(colours[i]);

        return list;
    }

    static Image Solid(Color colour)
    {
        var bmp = new Bitmap(256, 256);
        using var g = Graphics.FromImage(bmp);
        g.Clear(colour);
        return bmp;
    }

    static Label Label(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(0, 8, 6, 0),
    };

    // -------------------------------------------------------------- state

    ScopePlan? Current => _scopeList.SelectedIndex >= 0 && _scopeList.SelectedIndex < _spec.Scopes.Count
        ? _spec.Scopes[_scopeList.SelectedIndex]
        : null;

    void RefreshScopeList()
    {
        int keep = _scopeList.SelectedIndex;
        _scopeList.BeginUpdate();
        _scopeList.Items.Clear();
        int shown = 0;
        foreach (var plan in _spec.Scopes)
        {
            // only list sights the template can actually patch
            if (_source is not null && !_source.FolderExists(plan.Def.ReticleFolder) &&
                !_source.FolderExists(plan.Def.MatFolder ?? plan.Def.ReticleFolder))
                continue;

            string count = plan.Images.Count > 0 ? $"  ({plan.Images.Count})" : "";
            _scopeList.Items.Add(plan.Def.Title + count);
            shown++;
        }
        _scopeList.EndUpdate();
        if (keep >= 0 && keep < shown)
            _scopeList.SelectedIndex = keep;
        else if (_scopeList.Items.Count > 0)
            _scopeList.SelectedIndex = 0;
    }

    void OnScopeChanged()
    {
        var plan = Current;
        if (plan is null)
            return;
        _removeCasing.Checked = plan.RemoveCasing;
        RebuildImageList(plan);
        _syncingSize = true;
        try { SyncSizeControls(); }
        finally { _syncingSize = false; }
    }

    // The image currently shown in the preview: the selected one, or the
    // first image when nothing is selected.
    ReticleImage? CurrentImage(ScopePlan plan)
    {
        if (_images.SelectedItems.Count > 0)
            return (_images.SelectedItems[0].Tag as ReticleImage) ?? plan.Images.FirstOrDefault();
        return plan.Images.FirstOrDefault();
    }

    // Mirrors the size controls from the size the selected image uses (its
    // own SizeFraction when set, otherwise the scope's).
    void SyncSizeControls()
    {
        var plan = Current;
        if (plan is null)
            return;
        var selected = CurrentImage(plan);
        float eff = plan.EffectiveSizeFor(selected);
        _size.Value = Math.Clamp((decimal)Math.Round(eff * 100f),
            _size.Minimum, _size.Maximum);
        _previewSize.Value = _size.Value;
    }

    void RebuildImageList(ScopePlan plan)
    {
        _images.BeginUpdate();
        _images.Items.Clear();
        _thumbs.Images.Clear();
        foreach (var img in plan.Images)
        {
            int index = -1;
            if (img.Thumbnail is not null)
            {
                _thumbs.Images.Add(img.Thumbnail);
                index = _thumbs.Images.Count - 1;
            }
            var item = new ListViewItem(img.Error is null ? img.DisplayName : img.DisplayName + "  (!)")
            {
                Tag = img,
                ImageIndex = index,
            };
            if (img.Error is not null)
                item.ToolTipText = img.Error;
            _images.Items.Add(item);
        }
        _images.EndUpdate();
        if (_images.Items.Count > 0)
            _images.Items[0].Selected = true;
        else
            UpdatePreview();
    }

    void UpdatePreview()
    {
        var plan = Current;
        if (plan is null)
            return;
        var selected = CurrentImage(plan);

        _preview.Image = PreviewImageFor(selected);
        _preview.OffsetFraction = selected is null
            ? PointF.Empty
            : new PointF(selected.OffsetX, selected.OffsetY);
        _preview.Intensity = (float)_intensity.Value;
        _preview.Opacity = (float)_opacity.Value;
        _preview.Tint = Color.White;
        _preview.ImageScale = plan.EffectiveSizeFor(selected) / Math.Max(0.05f, plan.Def.VisibleFraction);
        _preview.Shape = plan.Def.Shape;
        _preview.LensAspect = plan.Def.LensAspect;
        _preview.LensCorner = plan.Def.LensCorner;
        _preview.ShowGuides = _centerGuides.Checked;

        int bg = _backdropBox.SelectedIndex;
        _preview.Backdrop = bg >= 1 && bg <= _backgrounds.Length ? _backgrounds[bg - 1] : null;

        // Keep the size controls in sync with the selected image's size.
        _syncingSize = true;
        try { SyncSizeControls(); }
        finally { _syncingSize = false; }
    }

    // The preview uses the full-resolution source image, not the small list
    // thumbnail, so it stays sharp when drawn at the lens size. Loaded once
    // per image and reused while the same image stays selected.
    Image? PreviewImageFor(ReticleImage? image)
    {
        if (image is null)
            return null;

        string? path = image.SourcePath;
        if (image.Error is null && !string.IsNullOrEmpty(path))
        {
            if (_previewSourceImage is not null &&
                string.Equals(_previewSourcePath, path, StringComparison.OrdinalIgnoreCase))
                return _previewSourceImage;

            _previewSourceImage?.Dispose();
            _previewSourceImage = null;
            _previewSourcePath = null;
            try
            {
                _previewSourceImage = LoadBitmap(path);
                _previewSourcePath = path;
                return _previewSourceImage;
            }
            catch
            {
                // Fall back to the thumbnail below.
            }
        }
        return image.Thumbnail;
    }

    void InvalidatePreviewImage()
    {
        _previewSourceImage?.Dispose();
        _previewSourceImage = null;
        _previewSourcePath = null;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        InvalidatePreviewImage();
        base.OnFormClosed(e);
    }

    // ------------------------------------------------------- images

    void AddImages()
    {
        var plan = Current;
        if (plan is null)
            return;

        using var dlg = new OpenFileDialog
        {
            Title = $"Add reticle images for {plan.Def.Title}",
            Multiselect = true,
            Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp|All files|*.*",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK)
            return;

        AddImageFiles(plan, dlg.FileNames);
        RefreshScopeList();
        RebuildImageList(plan);
        UpdatePreview();
    }

    void AddImageFiles(ScopePlan plan, IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            var img = new ReticleImage
            {
                SourcePath = path,
                DisplayName = Path.GetFileNameWithoutExtension(path),
            };
            try
            {
                using var src = LoadBitmap(path);
                img.Thumbnail = MakeThumbnail(src, 192);
            }
            catch (Exception ex)
            {
                img.Error = ex.Message;
            }
            plan.Images.Add(img);
        }
    }

    void RemoveImages()
    {
        var plan = Current;
        if (plan is null || _images.SelectedItems.Count == 0)
            return;

        var doomed = _images.SelectedItems.Cast<ListViewItem>()
            .Select(i => (ReticleImage)i.Tag!).ToList();
        foreach (var img in doomed)
        {
            plan.Images.Remove(img);
            img.Thumbnail?.Dispose();
        }
        RefreshScopeList();
        RebuildImageList(plan);
        UpdatePreview();
    }

    void ClearImages()
    {
        var plan = Current;
        if (plan is null || plan.Images.Count == 0)
            return;
        if (MessageBox.Show(this, $"Remove all {plan.Images.Count} image(s) from {plan.Def.Title}?",
                "ScopeForge", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return;

        foreach (var img in plan.Images)
            img.Thumbnail?.Dispose();
        plan.Images.Clear();
        RefreshScopeList();
        RebuildImageList(plan);
        UpdatePreview();
    }

    void EditPixels()
    {
        var plan = Current;
        if (plan is null || plan.Images.Count == 0)
            return;

        var img = plan.Images.FirstOrDefault(i => i.Error is null) ?? plan.Images[0];

        Bitmap? edited = null;
        using (var src = LoadBitmap(img.SourcePath))
        using (var editor = new PixelEditorForm(src, $"Edit pixels: {img.DisplayName}", _settings.DarkTheme))
        {
            if (editor.ShowDialog(this) != DialogResult.OK)
                return;
            edited = editor.Edited;
        }

        if (edited is not null)
        {
            edited.Save(img.SourcePath, ImageFormat.Png);
            InvalidatePreviewImage();
            img.Thumbnail?.Dispose();
            img.Thumbnail = null;
            try
            {
                using var fresh = LoadBitmap(img.SourcePath);
                img.Thumbnail = MakeThumbnail(fresh, 192);
            }
            catch { }
            RebuildImageList(plan);
            UpdatePreview();
            Status($"Pixels edited: {img.DisplayName}");
        }
    }

    void ApplyToAll()
    {
        var plan = Current;
        if (plan is null || plan.Images.Count == 0)
        {
            Status("Add at least one image first.");
            return;
        }

        var others = _spec.Scopes.Where(s => !ReferenceEquals(s, plan)).ToList();
        if (others.Any(s => s.Images.Count > 0) &&
            MessageBox.Show(this, "Some sights already have images. Replace them with this sight's images?",
                "ScopeForge", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        foreach (var other in others)
        {
            foreach (var img in other.Images)
                img.Thumbnail?.Dispose();
            other.Images.Clear();
            foreach (var img in plan.Images)
            {
                other.Images.Add(new ReticleImage
                {
                    SourcePath = img.SourcePath,
                    DisplayName = img.DisplayName,
                    Thumbnail = img.Thumbnail is null ? null : MakeThumbnail(img.Thumbnail, 192),
                    Error = img.Error,
                    OffsetX = img.OffsetX,
                    OffsetY = img.OffsetY,
                });
            }
        }

        RefreshScopeList();
        RebuildImageList(plan);
        Status("Applied to all sights.");
    }

    void AddProbePattern()
    {
        var plan = Current;
        if (plan is null)
            return;

        string dir = Path.Combine(Path.GetTempPath(), "ScopeForge", "probe");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, $"probe_{plan.Def.Id}.png");

        // Always generate at 1024x1024; it gets resized to the template on export.
        using (var bmp = ProbeImage.Create(1024, 1024, plan.Def.Id.ToUpperInvariant()))
            bmp.Save(file, ImageFormat.Png);

        AddImageFiles(plan, new[] { file });
        RefreshScopeList();
        RebuildImageList(plan);
        UpdatePreview();
        Status($"Probe pattern added to {plan.Def.Title}. Export it and screenshot in game.");
    }

    void AddProbePatternToAll()
    {
        if (MessageBox.Show(this,
                "This adds the calibration probe to every sight, replacing their current images.\nContinue?",
                "ScopeForge", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return;

        string dir = Path.Combine(Path.GetTempPath(), "ScopeForge", "probe");
        Directory.CreateDirectory(dir);

        foreach (var plan in _spec.Scopes)
        {
            string file = Path.Combine(dir, $"probe_{plan.Def.Id}.png");
            using (var bmp = ProbeImage.Create(1024, 1024, plan.Def.Id.ToUpperInvariant()))
                bmp.Save(file, ImageFormat.Png);

            foreach (var old in plan.Images)
                old.Thumbnail?.Dispose();
            plan.Images.Clear();
            AddImageFiles(plan, new[] { file });
        }

        RefreshScopeList();
        if (Current is { } current)
            RebuildImageList(current);
        UpdatePreview();
        Status("Probe pattern added to every sight. Export, install, and screenshot in game.");
    }

    /// <summary>Applies a canvas fraction to the selected sight and refreshes the preview.</summary>
    void SetSizeForCurrent(float fraction)
    {
        var plan = Current;
        if (plan is null)
            return;
        var selected = CurrentImage(plan);
        if (selected is not null)
            selected.SizeFraction = Math.Clamp(fraction, 0.05f, 2f);
        else
            plan.SizeFraction = Math.Clamp(fraction, 0.05f, 2f);
        _syncingSize = true;
        try { SyncSizeControls(); }
        finally { _syncingSize = false; }
        UpdatePreview();
    }

    // Both size boxes (Options and below the preview) edit the same value:
    // the fraction of the texture canvas the image occupies for this sight.
    void OnSizeInputChanged(NumericUpDown source)
    {
        if (_syncingSize)
            return;
        _syncingSize = true;
        try
        {
            decimal v = source.Value;
            if (!ReferenceEquals(source, _size))
                _size.Value = v;
            if (!ReferenceEquals(source, _previewSize))
                _previewSize.Value = v;
            if (Current is { } plan)
            {
                var selected = CurrentImage(plan);
                if (selected is not null)
                    selected.SizeFraction = (float)v / 100f;
                else
                    plan.SizeFraction = (float)v / 100f;
            }
            UpdatePreview();
        }
        finally
        {
            _syncingSize = false;
        }
    }

    // Dragging in the preview updates the selected image's stored offset so the
    // exported texture moves too.
    void StorePreviewOffset()
    {
        var selected = _images.SelectedItems.Count > 0
            ? (ReticleImage)_images.SelectedItems[0].Tag!
            : Current?.Images.FirstOrDefault();
        if (selected is null)
            return;
        var offset = _preview.OffsetFraction;
        selected.OffsetX = offset.X;
        selected.OffsetY = offset.Y;
    }

    // Mouse wheel over the preview: one notch = one increment (5%).
    void StepPreviewSize(int steps)
    {
        if (Current is null)
            return;
        decimal v = Math.Clamp(
            _previewSize.Value + steps * _previewSize.Increment,
            _previewSize.Minimum, _previewSize.Maximum);
        _previewSize.Value = v;
    }

    /// <summary>
    /// Reads the template once per sight to learn how big its own reticle artwork
    /// is, which feeds the "Like the original" preset.
    /// </summary>
    void MeasureStockReticles()
    {
        if (_source is null)
            return;

        var previous = Cursor;
        Cursor = Cursors.WaitCursor;
        try
        {
            var builder = new ModBuilder(_source);
            foreach (var plan in _spec.Scopes)
            {
                var target = builder.TryResolve(plan.Def);
                if (target is not null)
                    plan.StockSpan = target.StockSpan;
            }
        }
        finally
        {
            Cursor = previous;
        }
    }

    /// <summary>Adds an image to the first sight without a dialog, for UI screenshots.</summary>
    public void DebugAddImage(string path)
    {
        if (_spec.Scopes.Count == 0)
            return;
        _scopeList.SelectedIndex = 0;
        var plan = _spec.Scopes[0];
        AddImageFiles(plan, new[] { path });
        RefreshScopeList();
        RebuildImageList(plan);
        UpdatePreview();
        Application.DoEvents();
    }

    static Bitmap MakeThumbnail(Image src, int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        // Keep the source's transparency so the preview backdrop shows through.
        g.Clear(Color.Transparent);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        double s = Math.Min((double)size / src.Width, (double)size / src.Height);
        int w = Math.Max(1, (int)Math.Round(src.Width * s));
        int h = Math.Max(1, (int)Math.Round(src.Height * s));
        g.DrawImage(src, new Rectangle((size - w) / 2, (size - h) / 2, w, h));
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

    // ------------------------------------------------------ template

    void ImportModFolder()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Select the scope mod folder",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK)
            return;
        ImportModData(dlg.SelectedPath);
    }

    // Restores the image options (per-scope images, names, offsets, sizes)
    // from a folder exported by ScopeForge. The export writes a "source"
    // folder and a "scopeforge" JSON manifest either inside the output root
    // (next to the mod folder) or, when the selected folder is the output
    // root itself, inside the selected folder.
    void ImportModData(string folder)
    {
        if (_source is null)
            LoadBuiltInTemplate();

        string full = Path.GetFullPath(folder);
        string? parentDir = Path.GetDirectoryName(full);
        string inFolder = Path.Combine(full, "scopeforge");
        string inParent = parentDir is null ? "" : Path.Combine(parentDir, "scopeforge");
        string manifestPath;
        string rootDir;
        if (File.Exists(inFolder))
        {
            manifestPath = inFolder;
            rootDir = full;
        }
        else if (inParent.Length > 0 && File.Exists(inParent))
        {
            manifestPath = inParent;
            rootDir = parentDir!;
        }
        else
        {
            MessageBox.Show(this,
                "No ScopeForge import data was found for that folder.\n\n" +
                "Select the mod folder created by ScopeForge's export (for example " +
                "\"...\\My Custom Scopes\"). Its parent folder should contain \"scopeforge\" and \"source\".",
                "Import mod folder", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        static string? StringProp(System.Text.Json.JsonElement e, string name) =>
            e.TryGetProperty(name, out var p) && p.ValueKind == System.Text.Json.JsonValueKind.String
                ? p.GetString()
                : null;

        int added = 0;
        float? intensity = null;
        float? opacity = null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifestPath));
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("images", out var imagesProp) ||
                imagesProp.ValueKind != System.Text.Json.JsonValueKind.Array)
            {
                MessageBox.Show(this, "The ScopeForge import file is not in the expected format:\n" + manifestPath,
                    "Import mod folder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            foreach (var entry in imagesProp.EnumerateArray())
            {
                if (entry.ValueKind != System.Text.Json.JsonValueKind.Object)
                    continue;
                var scope = StringProp(entry, "scope");
                var name = StringProp(entry, "name");
                var source = StringProp(entry, "source");
                if (string.IsNullOrEmpty(scope) || string.IsNullOrEmpty(source))
                    continue;
                var plan = _spec.Scopes.FirstOrDefault(s =>
                    s.Def.Id.Equals(scope, StringComparison.OrdinalIgnoreCase));
                if (plan is null)
                    continue;

                string srcPath = Path.GetFullPath(Path.Combine(rootDir, source));
                if (plan.Images.Any(i => string.Equals(i.SourcePath, srcPath, StringComparison.OrdinalIgnoreCase)))
                    continue;

                var img = new ReticleImage
                {
                    SourcePath = srcPath,
                    DisplayName = string.IsNullOrWhiteSpace(name)
                        ? Path.GetFileNameWithoutExtension(srcPath)
                        : name,
                };
                // Restore the recorded offset (x/y) and size for this image.
                if (entry.TryGetProperty("offset", out var off) && off.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    if (off.TryGetProperty("x", out var ox) && ox.TryGetDouble(out var x))
                        img.OffsetX = (float)x;
                    if (off.TryGetProperty("y", out var oy) && oy.TryGetDouble(out var y))
                        img.OffsetY = (float)y;
                }
                if (entry.TryGetProperty("size", out var sz) && sz.TryGetDouble(out var size))
                    img.SizeFraction = (float)size;
                if (intensity is null && entry.TryGetProperty("intensity", out var inten) &&
                    inten.TryGetDouble(out var iv))
                    intensity = (float)iv;
                if (opacity is null && entry.TryGetProperty("opacity", out var opac) &&
                    opac.TryGetDouble(out var ov))
                    opacity = (float)ov;

                try
                {
                    using var src = LoadBitmap(img.SourcePath);
                    img.Thumbnail = MakeThumbnail(src, 192);
                }
                catch (Exception ex)
                {
                    img.Error = File.Exists(img.SourcePath)
                        ? ex.Message
                        : "Missing source image: " + img.SourcePath;
                }
                plan.Images.Add(img);
                added++;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not read the ScopeForge import file:\n" + manifestPath + "\n\n" + ex.Message,
                "Import mod folder", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (intensity.HasValue)
            _intensity.Value = Math.Clamp((decimal)intensity.Value, _intensity.Minimum, _intensity.Maximum);
        if (opacity.HasValue)
            _opacity.Value = Math.Clamp((decimal)opacity.Value, _opacity.Minimum, _opacity.Maximum);

        RefreshScopeList();
        // Only the visible scope's image list should be rebuilt; the other
        // scopes are picked up again when the user switches sights.
        OnScopeChanged();
        UpdatePreview();

        if (added == 0)
        {
            Status("No new images found to import.");
            MessageBox.Show(this, "The ScopeForge import file did not contain any new images for this template.",
                "Import mod folder", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        else
        {
            Status($"Imported {added} image(s).");
        }
    }

    void LoadBuiltInTemplate()
    {
        try
        {
            _source?.Dispose();
            _source = TemplateSourceFactory.OpenEmbedded();

            _templateLabel.Text = $"Template: {_source.DisplayName}";
            Status("Template loaded.");
            RefreshScopeList();
            MeasureStockReticles();
            OnScopeChanged();
        }
        catch (Exception ex)
        {
            _source = null;
            MessageBox.Show(this, "Could not open the built-in template:\n\n" + ex.Message,
                "ScopeForge", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    void RegenerateTexconv()
    {
        try
        {
            string p = TextureEncoder.EnsureTexconv();
            MessageBox.Show(this, "texconv.exe is ready at:\n" + p, "ScopeForge",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "ScopeForge", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // -------------------------------------------------------- export

    void OpenExportDialog()
    {
        if (_source is null)
        {
            MessageBox.Show(this, "The built-in template is not loaded.",
                "ScopeForge", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(_spec.OutputRoot))
            _spec.OutputRoot = _settings.OutputRoot ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ScopeForge");
        if (string.IsNullOrWhiteSpace(_spec.Name))
            _spec.Name = _settings.ModName;

        using var dlg = new ExportForm(_settings, _spec);
        if (dlg.ShowDialog(this) == DialogResult.OK && dlg.StartRequested)
            StartExport();
    }

    async void StartExport()
    {
        if (_source is null)
        {
            MessageBox.Show(this, "The built-in template is not loaded.",
                "ScopeForge", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (string.IsNullOrWhiteSpace(_spec.OutputRoot))
            return;

        _spec.TemplatePath = _source.DisplayName;
        _spec.NaturalIntensity = (float)_intensity.Value;
        _spec.NaturalOpacity = (float)_opacity.Value;
        _spec.IncludeOriginal = _includeOriginal.Checked;
        _spec.ConvertSrgbToLinear = _srgbLinear.Checked;
        _spec.CreateZip = _createZip.Checked;
        foreach (var scopePlan in _spec.Scopes)
            scopePlan.RemoveCasing = _removeCasing.Checked;

        if (_spec.ImageCount == 0 &&
            MessageBox.Show(this, "No images were added, so only casing-removal options will be built.\nContinue?",
                "ScopeForge", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return;

        string folder = Path.Combine(_spec.OutputRoot, SafeName(_spec.Name));
        folder = UniqueFolder(folder);

        SetBusy(true);
        Status("Building...");
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        var progress = new Progress<BuildProgress>(p =>
        {
            if (p.Total > 0)
            {
                _progressBar.Maximum = p.Total;
                _progressBar.Value = Math.Min(p.Done, p.Total);
            }
            _statusLabel.Text = p.Stage;
        });

        try
        {
            var builder = new ModBuilder(_source);
            var result = await Task.Run(() => builder.Build(_spec, folder, progress, token), token);

            _settings.Save();
            Status($"{result.FileCount} files written.");
            _progressBar.Value = _progressBar.Maximum;

            string msg = $"Mod written to:\n{(result.ZipPath ?? folder)}";
            msg += $"\n\n{result.FileCount} files, {result.ByteCount / 1024.0 / 1024.0:F1} MB";
            if (result.ZipPath is not null)
                msg += $"\n\nZip for Arsenal:\n{Path.GetFileName(result.ZipPath)}";
            if (result.Warnings.Count > 0)
                msg += "\n\nWarnings:\n" + string.Join("\n", result.Warnings.Take(10));

            if (MessageBox.Show(this, msg + "\n\nOpen the folder?", "ScopeForge",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                Process.Start("explorer.exe", folder);
        }
        catch (OperationCanceledException)
        {
            Status("Cancelled.");
        }
        catch (Exception ex)
        {
            Status("Export failed.");
            MessageBox.Show(this, ex.Message, "Export failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            SetBusy(false);
        }
    }

    void SetBusy(bool busy)
    {
        _progressBar.Visible = busy;
        if (!busy)
            _progressBar.Value = 0;
        Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
    }

    // ------------------------------------------------------- misc

    void OpenOutput()
    {
        string path = _spec.OutputRoot;
        if (Directory.Exists(path))
            Process.Start("explorer.exe", path);
    }

    void LoadSettingsIntoUi()
    {
        _spec.Name = _settings.ModName;
        _spec.Author = _settings.Author;
        _spec.ModThumbnailPath = _settings.ModThumbnailPath;
        _intensity.Value = Math.Clamp((decimal)_settings.NaturalIntensity, _intensity.Minimum, _intensity.Maximum);
        _opacity.Value = Math.Clamp((decimal)_settings.NaturalOpacity, _opacity.Minimum, _opacity.Maximum);
        _includeOriginal.Checked = _settings.IncludeOriginal;
        _removeCasing.Checked = _settings.RemoveCasing;
        _srgbLinear.Checked = _settings.ConvertSrgbToLinear;
        _createZip.Checked = _settings.CreateZip;
        _centerGuides.Checked = _settings.ShowCenterGuides;
        _syncingTheme = true;
        try
        {
            _darkTheme.Checked = _settings.DarkTheme;
            _darkThemeMenu.Checked = _settings.DarkTheme;
        }
        finally { _syncingTheme = false; }
        _backdropBox.SelectedIndex = Math.Clamp(_settings.PreviewBackground, 0, _backdropBox.Items.Count - 1);

        string root = _settings.OutputRoot ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ScopeForge");
        _spec.OutputRoot = root;
        _settings.OutputRoot = root;

        _intensity.ValueChanged += (_, _) => _settings.NaturalIntensity = (float)_intensity.Value;
        _opacity.ValueChanged += (_, _) => _settings.NaturalOpacity = (float)_opacity.Value;
        _includeOriginal.CheckedChanged += (_, _) => _settings.IncludeOriginal = _includeOriginal.Checked;
        _srgbLinear.CheckedChanged += (_, _) => _settings.ConvertSrgbToLinear = _srgbLinear.Checked;
        _createZip.CheckedChanged += (_, _) => _settings.CreateZip = _createZip.Checked;
        _removeCasing.CheckedChanged += (_, _) =>
        {
            _settings.RemoveCasing = _removeCasing.Checked;
            var plan = Current;
            if (plan is not null)
                plan.RemoveCasing = _removeCasing.Checked;
        };
    }

    void SetDarkTheme(bool dark)
    {
        _settings.DarkTheme = dark;
        _settings.Save();

        _syncingTheme = true;
        try
        {
            _darkTheme.Checked = dark;
            _darkThemeMenu.Checked = dark;
        }
        finally { _syncingTheme = false; }

        Theme.Apply(this, dark);
    }

    void Status(string text) => _statusLabel.Text = text;

    void ShowAbout()
    {
        MessageBox.Show(this,
            "ScopeForge\n\nGenerates Arsenal-format scope reticle mods for Helldivers 2.\n\n" +
            "It uses a built-in minimal Scopes template for the shader materials, " +
            "lens textures and casing patches, and only rewrites the reticle texture from your images.\n\n" +
            "Texture encoding by DirectXTex (texconv).",
            "About ScopeForge", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    static string SafeName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        name = name.Trim();
        return string.IsNullOrWhiteSpace(name) ? "ScopeForge mod" : name;
    }

    static string UniqueFolder(string path)
    {
        if (!Directory.Exists(path))
            return path;
        for (int i = 2; i < 1000; i++)
        {
            string candidate = $"{path} ({i})";
            if (!Directory.Exists(candidate))
                return candidate;
        }
        return path + " (" + Guid.NewGuid().ToString("N")[..6] + ")";
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _settings.Save();
        _source?.Dispose();
        base.OnFormClosing(e);
    }
}
