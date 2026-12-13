using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using GlyphScannerTest;

namespace GlyphCodecGui;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new GlyphWindow());
    }
}

internal sealed class GlyphWindow : Form
{
    private static readonly Color Ink = Color.FromArgb(26, 40, 48);
    private static readonly Color Muted = Color.FromArgb(76, 97, 105);
    private static readonly Color Paper = Color.FromArgb(241, 246, 246);
    private static readonly Color Accent = Color.FromArgb(0, 106, 96);
    private readonly TextBox input = new() { CharacterCasing = CharacterCasing.Upper, MaxLength = 64 };
    private readonly Label status = new();
    private readonly Label mode = new();
    private readonly Label info = new();
    private readonly NumericUpDown crop = new() { Minimum = 0, Maximum = 8192, Increment = 8 };
    private readonly GlyphPreview preview = new();
    private readonly Button generate = MakeButton("Generate", true);
    private readonly Button open = MakeButton("Open & decode…");
    private readonly Button save = MakeButton("Save PNG…");
    private readonly Button saveSvg = MakeButton("Save SVG…");
    private readonly Button chooseBackground = MakeButton("#9F9F9F…");
    private readonly CheckBox transparent = new() { Text="Transparent",AutoSize=true };
    private Color background = Color.FromArgb(159,159,159);
    private const int PreviewSide=512;
    private byte[] previewCoverage;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 200 };
    private GlyphOutlineVerifier.Template current;
    private string currentWord;
    private bool busy;
    private bool settingWord;

    internal GlyphWindow()
    {
        Text = "GlyphCodec";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(930, 650);
        MinimumSize = new Size(770, 650);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10F);
        BackColor = Paper;
        ForeColor = Ink;
        AllowDrop = true;

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22), ColumnCount = 1, RowCount = 3 };
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 84));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        Controls.Add(grid);

        var title = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, RowCount = 2, ColumnCount = 1 };
        title.RowStyles.Add(new RowStyle(SizeType.Absolute, 49));
        title.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        title.Controls.Add(LabelFor("GlyphCodec", 28F, FontStyle.Bold, Ink), 0, 0);
        title.Controls.Add(LabelFor("Generate and read the same glyphs as the Subnautica scanner.", 10F, FontStyle.Regular, Muted), 0, 1);
        grid.Controls.Add(title, 0, 0);

        var main = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2, RowCount = 1 };
        main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        main.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 283));
        grid.Controls.Add(main, 0, 1);

        var card = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 16, 0), BackColor = Color.White, Padding = new Padding(16), RowCount = 3, ColumnCount = 1 };
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        card.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        mode.Dock = DockStyle.Fill; mode.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        info.Dock = DockStyle.Fill; info.ForeColor = Muted; info.TextAlign = ContentAlignment.MiddleLeft;
        card.Controls.Add(mode, 0, 0);
        card.Controls.Add(preview, 0, 1);
        card.Controls.Add(info, 0, 2);
        main.Controls.Add(card, 0, 0);

        var tools = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = Padding.Empty, Padding = new Padding(15), ColumnCount = 1 };
        int row = 0;
        void Add(Control control, int height)
        {
            tools.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            control.Dock = DockStyle.Fill;
            tools.Controls.Add(control, 0, row++);
        }
        Add(LabelFor("Generate", 13F, FontStyle.Bold, Ink), 34);
        var wordLabel = LabelFor("&Word (A–Z)", 9F, FontStyle.Regular, Muted);
        Add(wordLabel, 23);
        input.AccessibleName = "Glyph word";
        Add(input, 30);
        Add(generate, 40);
        Add(LabelFor("Export background",9F,FontStyle.Regular,Muted),23);
        var backgroundRow=new TableLayoutPanel{ColumnCount=2,RowCount=1,Margin=Padding.Empty};
        backgroundRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,47));
        backgroundRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,53));
        chooseBackground.AccessibleName="Choose export background colour";
        chooseBackground.Dock=DockStyle.Fill;
        transparent.Dock=DockStyle.Fill;
        transparent.Margin=new Padding(8,0,0,0);
        backgroundRow.Controls.Add(chooseBackground,0,0);
        backgroundRow.Controls.Add(transparent,1,0);
        Add(backgroundRow,37);
        var exportRow = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        exportRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        exportRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        save.Dock = saveSvg.Dock = DockStyle.Fill;
        save.Margin = new Padding(0, 3, 4, 3);
        saveSvg.Margin = new Padding(4, 3, 0, 3);
        exportRow.Controls.Add(save, 0, 0);
        exportRow.Controls.Add(saveSvg, 1, 0);
        Add(exportRow, 40);
        Add(new Panel(), 9);
        Add(LabelFor("Decode an image", 13F, FontStyle.Bold, Ink), 34);
        var cropLabel = LabelFor("Scan box pixels (0 = whole image)", 9F, FontStyle.Regular, Muted);
        Add(cropLabel, 27);
        crop.AccessibleName = "Scan box pixels";
        Add(crop, 30);
        Add(open, 40);
        Add(LabelFor("Or drag an image onto the preview.", 9F, FontStyle.Regular, Muted), 29);
        main.Controls.Add(tools, 1, 0);

        status.Dock = DockStyle.Fill;
        status.TextAlign = ContentAlignment.MiddleLeft;
        status.AutoEllipsis = true;
        grid.Controls.Add(status, 0, 2);
        AcceptButton = generate;

        input.Text = "RBN";
        input.TextChanged += (_, _) =>
        {
            if (settingWord) return;
            saveSvg.Enabled = save.Enabled = false;
            timer.Stop();
            timer.Start();
        };
        timer.Tick += (_, _) => Generate();
        generate.Click += (_, _) => Generate();
        save.Click += (_, _) => SavePng();
        saveSvg.Click += (_, _) => SaveSvg();
        chooseBackground.Click += (_,_) =>
        {
            using var dialog = new ColorDialog{Color=background,FullOpen=true};
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            background=dialog.Color;
            UpdateBackground();
        };
        transparent.CheckedChanged += (_,_) => UpdateBackground();
        open.Click += async (_, _) =>
        {
            using var dialog = new OpenFileDialog
            {
                Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|All files|*.*",
                CheckFileExists = true, Multiselect = false
            };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                await Decode(dialog.FileName);
        };
        foreach (Control target in new Control[]{this, preview})
        {
            target.AllowDrop = true;
            target.DragEnter += (_, e) =>
                e.Effect = !busy && e.Data?.GetDataPresent(DataFormats.FileDrop) == true
                    ? DragDropEffects.Copy : DragDropEffects.None;
            target.DragDrop += async (_, e) =>
            {
                if (!busy && e.Data?.GetData(DataFormats.FileDrop) is string[] files && files.Length == 1)
                    await Decode(files[0]);
            };
        }
        Shown += (_, _) => { input.Focus(); input.SelectAll(); };
        UpdateBackground();
        Generate();
    }

    private static Label LabelFor(string text, float size, FontStyle style, Color color) => new()
    {
        Text = text, Dock = DockStyle.Fill, ForeColor = color, Font = new Font("Segoe UI", size, style),
        TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty, AutoEllipsis = true
    };
    private static Button MakeButton(string text, bool primary = false)
    {
        var button = new Button { Text = text, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            Margin = new Padding(0, 3, 0, 3), BackColor = primary ? Accent : Paper,
            ForeColor = primary ? Color.White : Ink };
        button.FlatAppearance.BorderSize = 0;
        return button;
    }

    private void ShowStatus(string text, bool error = false)
    {
        status.ForeColor = error ? Color.FromArgb(159, 47, 38) : Muted;
        status.Text = text;
    }

    private void ShowGlyph(string word, GlyphOutlineVerifier.Template glyph, string title)
    {
        current = glyph; currentWord = word;
        mode.Text = title;
        info.Text = $"{word}  ·  {GlyphTexture.ExportSide} × {GlyphTexture.ExportSide} px PNG  ·  scalable SVG";
        previewCoverage=GlyphTexture.Render(glyph,PreviewSide,255,0);
        PaintGlyph();
        saveSvg.Enabled = save.Enabled = true;
    }

    private bool LightBackground => !transparent.Checked &&
        (77*background.R+150*background.G+29*background.B)/256>=219;

    private void UpdateBackground()
    {
        chooseBackground.Text=$"#{background.R:X2}{background.G:X2}{background.B:X2}…";
        chooseBackground.BackColor=background;
        chooseBackground.ForeColor=background.GetBrightness()<.49f?Color.White:Ink;
        chooseBackground.Enabled=!busy&&!transparent.Checked;
        if(current==null)return;
        PaintGlyph();
        ShowStatus(LightBackground?"This background may be too light for reliable scanning.":"Ready to save a PNG or SVG.",LightBackground);
    }

    private void PaintGlyph()
    {
        if(previewCoverage==null)return;
        var rgba=GrayPng.ColorGlyph(previewCoverage,background.R,background.G,background.B,transparent.Checked);
        preview.ShowImage(Raster.ToAlphaBitmap(rgba,PreviewSide,PreviewSide),transparent.Checked);
    }

    private void Generate()
    {
        timer.Stop();
        if (busy) return;
        string word = input.Text.Trim().ToUpperInvariant();
        if (word.Length == 0 || word.Any(c => c < 'A' || c > 'Z'))
        {
            current = null;
            saveSvg.Enabled = save.Enabled = false;
            preview.ShowImage(null);
            mode.Text = "GLYPH PREVIEW"; info.Text = string.Empty;
            ShowStatus("Enter a word using A–Z only.", true);
            return;
        }
        try
        {
            ShowGlyph(word, WordEncoder.Encode(word), "GENERATED GLYPH");
            ShowStatus(LightBackground?"This background may be too light for reliable scanning.":"Ready to save a PNG or SVG.",LightBackground);
        }
        catch (Exception ex) { current = null; saveSvg.Enabled = save.Enabled = false; ShowStatus(ex.Message, true); }
    }

    private void SavePng()
    {
        if (current == null || !save.Enabled) return;
        using var dialog = new SaveFileDialog
        {
            Filter = "PNG image (*.png)|*.png", DefaultExt = "png", AddExtension = true,
            FileName = currentWord + ".png", OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            int side=GlyphTexture.ExportSide;
            var coverage=GlyphTexture.Render(current,side,255,0);
            GrayPng.WriteRgba(dialog.FileName,GrayPng.ColorGlyph(coverage,background.R,background.G,background.B,transparent.Checked),side,side);
            ShowStatus("Saved "+Path.GetFileName(dialog.FileName)+(transparent.Checked?" with transparency.":"."));
        }
        catch (Exception ex) { ShowStatus("Couldn’t save PNG: " + ex.Message, true); }
    }

    private void SaveSvg()
    {
        if (current == null || !saveSvg.Enabled) return;
        using var dialog = new SaveFileDialog
        {
            Filter = "SVG vector image (*.svg)|*.svg", DefaultExt = "svg", AddExtension = true,
            FileName = currentWord + ".svg", OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            string fill = transparent.Checked ? null : $"#{background.R:X2}{background.G:X2}{background.B:X2}";
            GlyphSvg.Write(dialog.FileName, current, fill);
            ShowStatus("Saved " + Path.GetFileName(dialog.FileName) + (transparent.Checked ? " with transparency." : "."));
        }
        catch (Exception ex) { ShowStatus("Couldn’t save SVG: " + ex.Message, true); }
    }

    private async Task Decode(string path)
    {
        if (busy) return;
        timer.Stop();
        busy = true;
        input.Enabled=generate.Enabled=open.Enabled=crop.Enabled=saveSvg.Enabled=save.Enabled=transparent.Enabled=chooseBackground.Enabled=false;
        try
        {
            int scanBox = (int)crop.Value;
            ShowStatus("Decoding " + Path.GetFileName(path) + "…");
            var result = await Task.Run(() =>
            {
                var (gray, w, h) = Raster.Read(path, scanBox);
                string word = WordDecoder.Decode(gray, w, h, out _, out double fit, out var glyph);
                return (gray, w, h, word, fit, glyph);
            });
            if (IsDisposed || Disposing) return;
            if (result.word == null)
            {
                current = null;
                preview.ShowImage(Raster.ToBitmap(result.gray, result.w, result.h));
                mode.Text = "DECODER INPUT";
                info.Text = $"{Path.GetFileName(path)}  ·  {result.w} × {result.h} px";
                ShowStatus("No confident match. Try a scan box that contains the full glyph.", true);
            }
            else
            {
                settingWord = true;
                input.Text = result.word;
                settingWord = false;
                ShowGlyph(result.word, result.glyph, "DECODED GLYPH");
                ShowStatus($"Read {result.word}  ·  {result.fit:P0} outline match");
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing) ShowStatus("Couldn’t open or decode the image: " + ex.Message, true);
        }
        finally
        {
            busy = false;
            if (!IsDisposed && !Disposing)
            {
                input.Enabled=generate.Enabled=open.Enabled=crop.Enabled=transparent.Enabled=true;
                chooseBackground.Enabled=!transparent.Checked;
                saveSvg.Enabled = save.Enabled = current != null;
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class GlyphPreview : Control
{
    private Bitmap image;
    private bool checker;
    internal GlyphPreview()
    {
        Dock = DockStyle.Fill; Margin = Padding.Empty;
        BackColor = Color.FromArgb(30, 43, 50);
        DoubleBuffered = true; AccessibleName = "Glyph preview";
    }

    internal void ShowImage(Bitmap next,bool showChecker=false)
    {
        image?.Dispose();image=next;checker=showChecker;Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (image == null) return;
        int border = 20;
        float scale = Math.Min((float)(Width - 2 * border) / image.Width, (float)(Height - 2 * border) / image.Height);
        if (scale <= 0) return;
        int w = Math.Max(1, (int)(image.Width * scale)), h = Math.Max(1, (int)(image.Height * scale));
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
        var area=new Rectangle((Width-w)/2,(Height-h)/2,w,h);
        if(checker)
        {
            const int cell=14;
            using var dark=new SolidBrush(Color.FromArgb(75,88,94));
            using var light=new SolidBrush(Color.FromArgb(108,122,127));
            for(int y=0;y<h;y+=cell)
                for(int x=0;x<w;x+=cell)
                    e.Graphics.FillRectangle(((x/cell+y/cell)&1)==0?dark:light,
                        area.X+x,area.Y+y,Math.Min(cell,w-x),Math.Min(cell,h-y));
        }
        e.Graphics.DrawImage(image,area);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) image?.Dispose();
        base.Dispose(disposing);
    }
}

internal static class Raster
{
    internal static (byte[], int, int) Read(string path, int box)
    {
        using var source = Image.FromFile(path);
        if (source.Width < 40 || source.Height < 40) throw new InvalidDataException("Image must be at least 40 × 40 pixels.");
        if (box != 0 && (box < 46 || box > Math.Min(source.Width, source.Height)))
            throw new ArgumentException("Scan box must be 0 or between 46 pixels and the shorter side of the image.");
        int w = box == 0 ? source.Width : box-6;
        int h = box == 0 ? source.Height : box-6;
        if ((long)w*h > 16_000_000) throw new ArgumentException("Use the scan-box option for very large images.");
        int x = box == 0 ? 0 : (source.Width-box)/2+3, y = box == 0 ? 0 : (source.Height-box+1)/2+3;
        using var rgb = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(rgb))
        {
            graphics.Clear(Color.FromArgb(159,159,159));
            graphics.DrawImage(source, new Rectangle(0,0,w,h), new Rectangle(x,y,w,h), GraphicsUnit.Pixel);
        }
        var gray = new byte[w*h];
        var data = rgb.LockBits(new Rectangle(0,0,w,h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            var row = new byte[3*w];
            for(int yy=0;yy<h;yy++)
            {
                Marshal.Copy(IntPtr.Add(data.Scan0, yy*data.Stride), row, 0, row.Length);
                for(int xx=0;xx<w;xx++)
                    gray[yy*w+xx]=(byte)((77*row[3*xx+2]+150*row[3*xx+1]+29*row[3*xx])>>8);
            }
        }
        finally { rgb.UnlockBits(data); }
        return (gray,w,h);
    }

    internal static Bitmap ToAlphaBitmap(byte[] rgba,int w,int h)
    {
        var bitmap=new Bitmap(w,h,PixelFormat.Format32bppArgb);
        var data=bitmap.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
        try
        {
            var row=new byte[w*4];
            for(int y=0;y<h;y++)
            {
                for(int x=0;x<w;x++)
                {
                    int src=(y*w+x)*4,i=x*4;
                    row[i]=rgba[src+2];row[i+1]=rgba[src+1];row[i+2]=rgba[src];row[i+3]=rgba[src+3];
                }
                Marshal.Copy(row,0,IntPtr.Add(data.Scan0,y*data.Stride),row.Length);
            }
        }
        finally{bitmap.UnlockBits(data);}
        return bitmap;
    }

    internal static Bitmap ToBitmap(byte[] gray, int w, int h)
    {
        var rgb = new Bitmap(w,h,PixelFormat.Format24bppRgb);
        var data = rgb.LockBits(new Rectangle(0,0,w,h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            var row = new byte[w*3];
            for(int y=0;y<h;y++)
            {
                for(int x=0;x<w;x++) row[3*x]=row[3*x+1]=row[3*x+2]=gray[y*w+x];
                Marshal.Copy(row,0,IntPtr.Add(data.Scan0,y*data.Stride),row.Length);
            }
        }
        finally { rgb.UnlockBits(data); }
        return rgb;
    }
}
