using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Collections.Specialized;

namespace RefTags;

public static class Imaging
{
    static readonly string[] ImageExts = { ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif", ".tif", ".tiff" };

    public static bool IsImageFile(string path) =>
        ImageExts.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant());

    /// Loads an image without keeping the file locked (so shared folders can sync/delete it).
    public static Bitmap Load(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            using var ms = new MemoryStream(bytes);
            using var img = Image.FromStream(ms);
            return new Bitmap(img);
        }
        catch { return null; }
    }

    public static Bitmap Downscaled(Image src, int maxSide)
    {
        double scale = Math.Min(1.0, (double)maxSide / Math.Max(src.Width, src.Height));
        int w = Math.Max(1, (int)(src.Width * scale)), h = Math.Max(1, (int)(src.Height * scale));
        var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(src, new Rectangle(0, 0, w, h));
        return bmp;
    }

    public static void SaveJpeg(Image img, string path, long quality = 85)
    {
        var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var p = new EncoderParameters(1);
        p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
        img.Save(path, codec, p);
    }

    /// Adds a black strip with the tag name under the image, so the AI knows which face is which.
    public static Bitmap Labeled(Image src, string text)
    {
        int w = src.Width, h = src.Height;
        int bar = Math.Max(36, (int)(h * 0.07));
        var bmp = new Bitmap(w, h + bar, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Black);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(src, new Rectangle(0, 0, w, h));
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var font = new Font("Segoe UI", bar * 0.45f, FontStyle.Bold, GraphicsUnit.Pixel);
        var size = g.MeasureString(text, font);
        g.DrawString(text, font, Brushes.White, (w - size.Width) / 2f, h + (bar - size.Height) / 2f);
        return bmp;
    }

    /// Images currently on the clipboard: a copied image, or image files copied in Explorer.
    public static List<Bitmap> FromClipboard()
    {
        var list = new List<Bitmap>();
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                StringCollection files = Clipboard.GetFileDropList();
                foreach (string f in files)
                    if (IsImageFile(f)) { var b = Load(f); if (b != null) list.Add(b); }
                if (list.Count > 0) return list;
            }
            var data = Clipboard.GetDataObject();
            if (data != null && data.GetDataPresent("PNG"))
            {
                if (data.GetData("PNG") is MemoryStream ms)
                {
                    using var img = Image.FromStream(ms);
                    list.Add(new Bitmap(img));
                    return list;
                }
            }
            if (Clipboard.ContainsImage())
            {
                using var img = Clipboard.GetImage();
                if (img != null) list.Add(new Bitmap(img));
            }
        }
        catch { }
        return list;
    }

    public static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// Draws an image cropped to fill a square, with rounded corners.
    public static void DrawThumb(Graphics g, Image img, RectangleF r, float radius)
    {
        if (img == null) return;
        var state = g.Save();
        using var path = RoundRect(r, radius);
        g.SetClip(path);
        float scale = Math.Max(r.Width / img.Width, r.Height / img.Height);
        float w = img.Width * scale, h = img.Height * scale;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(img, r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
        g.Restore(state);
        using var pen = new Pen(Color.FromArgb(230, 255, 255, 255), 1.5f);
        g.DrawPath(pen, path);
    }
}
