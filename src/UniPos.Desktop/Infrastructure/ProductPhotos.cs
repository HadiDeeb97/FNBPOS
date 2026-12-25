using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using UniPos.Core;
using UniPos.Core.Localization;
using UniPos.Data.Services;

namespace UniPos.Desktop.Infrastructure;

/// <summary>
/// The item photos of the touch register, decoded once and kept while the app runs. <see cref="RefreshAsync"/> only loads
/// the ones that are new or were changed, here or at another till.
/// </summary>
public sealed class ProductPhotos(ProductPhotoService service)
{
    /// <summary>Photos read from the database at a time, so a big menu's pictures arrive in groups.</summary>
    private const int BatchSize = 40;

    /// <summary>A null picture is a damaged one: remembered, so it isn't read again every time.</summary>
    private readonly Dictionary<int, (DateTime Version, ImageSource? Image)> _photos = [];

    private Task _refresh = Task.CompletedTask;

    /// <summary>The item's photo; null when it has none (or it can't be shown), and its card shows the category's colour.</summary>
    public ImageSource? For(int productId) => _photos.TryGetValue(productId, out var photo) ? photo.Image : null;

    /// <summary>
    /// Brings the photos of these items up to date and calls <paramref name="changed"/> after each group. Called from the
    /// screen's thread; one refresh runs at a time.
    /// </summary>
    public Task RefreshAsync(IReadOnlyCollection<int> productIds, Action changed)
    {
        var before = _refresh;
        return _refresh = RunAsync();

        async Task RunAsync()
        {
            try { await before; }
            catch { /* reported to whoever asked for it */ }

            var versions = await service.GetVersionsAsync();
            var gone = _photos.Keys.Where(id => !versions.ContainsKey(id)).ToList();
            foreach (var id in gone) _photos.Remove(id);
            if (gone.Count > 0) changed();

            var wanted = productIds.Where(id => versions.TryGetValue(id, out var version) && (!_photos.TryGetValue(id, out var have) || have.Version != version));
            foreach (var batch in wanted.Chunk(BatchSize))
            {
                var loaded = await service.GetAsync(batch);
                // Off the screen's thread: decoding is the slow part, and frozen pictures can be handed over.
                var decoded = await Task.Run(() => loaded.Select(p => (p.ProductId, p.UpdatedAt, Image: TryDecode(p.Image))).ToList());
                foreach (var (id, version, image) in decoded) _photos[id] = (version, image);
                changed();
            }
        }
    }

    public static ImageSource? TryDecode(byte[] image)
    {
        try
        {
            return Branding.Decode(image);
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or ArgumentException or InvalidOperationException or FileFormatException)
        {
            return null; // a damaged photo never stops the register
        }
    }

    // ---- Making a photo --------------------------------------------------------------------------------

    /// <summary>Twice the size of a card's picture, so it stays sharp when the screen is zoomed.</summary>
    public const int Width = 320;
    public const int Height = 240;

    /// <summary>
    /// Turns any picture file into the photo of a card: the right way up (phones store photos sideways and say so in the
    /// file), its middle cut to the card's shape, on white, as a small JPEG.
    /// </summary>
    public static byte[] Prepare(byte[] file)
    {
        BitmapSource source;
        try
        {
            using var input = new MemoryStream(file);
            var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            source = Upright(decoder.Frames.OrderByDescending(f => (long)f.PixelWidth * f.PixelHeight).First());

            var scale = Math.Max((double)Width / source.PixelWidth, (double)Height / source.PixelHeight);
            var (width, height) = (source.PixelWidth * scale, source.PixelHeight * scale);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, Width, Height));
                dc.DrawImage(source, new Rect((Width - width) / 2, (Height - height) / 2, width, height));
            }
            var target = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);

            var encoder = new JpegBitmapEncoder { QualityLevel = 85 };
            encoder.Frames.Add(BitmapFrame.Create(target));
            using var output = new MemoryStream();
            encoder.Save(output);
            return output.ToArray();
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException or IOException
                                       or OverflowException or System.Runtime.InteropServices.COMException)
        {
            throw new BusinessRuleException(Loc.T("Err.PhotoUnreadable"));
        }
    }

    private static BitmapSource Upright(BitmapFrame frame)
    {
        ushort orientation = 1;
        try
        {
            if (frame.Metadata is BitmapMetadata metadata && metadata.GetQuery("/app1/ifd/{ushort=274}") is ushort stored) orientation = stored;
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException or IOException)
        {
            // A PNG or BMP has no such note: it is stored as it looks.
        }
        var (angle, mirrored) = orientation switch
        {
            2 => (0, true), 3 => (180, false), 4 => (180, true), 5 => (90, true), 6 => (90, false), 7 => (270, true), 8 => (270, false), _ => (0, false),
        };
        if (angle == 0 && !mirrored) return frame;
        var transform = new TransformGroup();
        if (mirrored) transform.Children.Add(new ScaleTransform(-1, 1));
        if (angle != 0) transform.Children.Add(new RotateTransform(angle));
        return new TransformedBitmap(frame, transform);
    }
}
