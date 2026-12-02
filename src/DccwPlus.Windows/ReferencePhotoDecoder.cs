using DccwPlus.Core.Calibration;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace DccwPlus.Windows;

public static class ReferencePhotoDecoder
{
    private const int FallbackEdge = 4096;
    private const int FullScreenPixelBudget = 7680 * 4320;

    public static async Task<SoftwareBitmap> DecodeAsync(IRandomAccessStream stream, IReadOnlyList<DisplayInfo> displays,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancellationToken).ConfigureAwait(false);
        Guid codec = decoder.DecoderInformation.CodecId;
        if (codec != BitmapDecoder.PngDecoderId && codec != BitmapDecoder.JpegDecoderId && codec != BitmapDecoder.TiffDecoderId)
            throw new InvalidDataException("The reference photo is not PNG, JPEG, or TIFF.");

        var transform = ChooseTransform(decoder, displays);
        cancellationToken.ThrowIfCancellationRequested();
        return await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb)
            .AsTask(cancellationToken).ConfigureAwait(false);
    }

    private static BitmapTransform ChooseTransform(BitmapDecoder decoder, IReadOnlyList<DisplayInfo> displays)
    {
        uint width = decoder.OrientedPixelWidth;
        uint height = decoder.OrientedPixelHeight;
        if (width == 0 || height == 0) throw new InvalidDataException("Invalid reference photo dimensions.");
        double Fit(int displayWidth, int displayHeight) =>
            Math.Min((double)displayWidth / width, (double)displayHeight / height);
        double displayScale = displays.Where(display => display.Width > 0 && display.Height > 0)
            .Select(display => Fit(display.Width!.Value, display.Height!.Value))
            .DefaultIfEmpty(Fit(FallbackEdge, FallbackEdge)).Max();
        double scale = Math.Min(displayScale, Math.Sqrt(FullScreenPixelBudget / ((double)width * height)));
        var transform = new BitmapTransform();
        if (scale < 1)
        {
            // WIC scales in the source coordinate space before applying EXIF rotation.
            transform.ScaledWidth = (uint)Math.Max(1, Math.Floor(decoder.PixelWidth * scale));
            transform.ScaledHeight = (uint)Math.Max(1, Math.Floor(decoder.PixelHeight * scale));
        }
        return transform;
    }
}
