using DccwPlus.Core.Calibration;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Xunit;

namespace DccwPlus.Windows.Tests;

public sealed class ReferencePhotoDecoderTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LargeReferencePhotosFitTheDisplayWithoutDistortingTheAspectRatio(bool tiff)
    {
        using var stream = new InMemoryRandomAccessStream();
        await EncodeAsync(stream, tiff ? BitmapEncoder.TiffEncoderId : BitmapEncoder.PngEncoderId);
        using var image = await ReferencePhotoDecoder.DecodeAsync(stream, [Screen(width: 120, height: 200)], CancellationToken.None);

        Assert.Equal(120, image.PixelWidth);
        Assert.Equal(60, image.PixelHeight);
        Assert.Equal(BitmapPixelFormat.Bgra8, image.BitmapPixelFormat);
        Assert.Equal(BitmapAlphaMode.Premultiplied, image.BitmapAlphaMode);
    }

    [Fact]
    public async Task RotatedJpegUsesThePortraitDisplayBounds()
    {
        using var stream = new InMemoryRandomAccessStream();
        await EncodeAsync(stream, BitmapEncoder.JpegEncoderId, exifOrientation: 6);
        using var image = await ReferencePhotoDecoder.DecodeAsync(stream,
            [Screen(width: 120, height: 90), Screen(width: 120, height: 240)], CancellationToken.None);

        Assert.Equal(120, image.PixelWidth);
        Assert.Equal(240, image.PixelHeight);
    }

    [Fact]
    public async Task SmallPhotosAreNotUpscaledDuringDecode()
    {
        using var stream = new InMemoryRandomAccessStream();
        await EncodeAsync(stream, BitmapEncoder.PngEncoderId);
        using var image = await ReferencePhotoDecoder.DecodeAsync(stream, [], CancellationToken.None);

        Assert.Equal(320, image.PixelWidth);
        Assert.Equal(160, image.PixelHeight);
    }

    [Fact]
    public async Task UnsupportedCodecIsNotUsedForThePhotoPreview()
    {
        using var stream = new InMemoryRandomAccessStream();
        await EncodeAsync(stream, BitmapEncoder.BmpEncoderId);
        await Assert.ThrowsAsync<InvalidDataException>(() => ReferencePhotoDecoder.DecodeAsync(stream, [], CancellationToken.None));
    }

    [Fact]
    public async Task CancelledSelectionDoesNotTryToDecode()
    {
        using var stream = new InMemoryRandomAccessStream();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ReferencePhotoDecoder.DecodeAsync(stream, [], new CancellationToken(canceled: true)));
    }

    private static DisplayInfo Screen(int width, int height) =>
        new("0123456789abcdef", "Fixture", "DISPLAY", true, "sdr", Width: width, Height: height);

    private static async Task EncodeAsync(IRandomAccessStream stream, Guid encoderId, ushort? exifOrientation = null)
    {
        var encoder = await BitmapEncoder.CreateAsync(encoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, 320, 160, 96, 96, new byte[320 * 160 * 4]);
        if (exifOrientation is ushort orientation)
            await encoder.BitmapProperties.SetPropertiesAsync(new BitmapPropertySet
            {
                ["/app1/ifd/{ushort=274}"] = new BitmapTypedValue(orientation, PropertyType.UInt16)
            });
        await encoder.FlushAsync();
        stream.Seek(0);
    }
}
