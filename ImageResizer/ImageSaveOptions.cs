using System.Windows.Media.Imaging;

namespace ImageResizer
{
    /// <summary>Identifica els formats que ofereixen opcions de codificació a Llenç.</summary>
    internal enum ConfigurableImageFormat { Jpeg, JpegXr, Png, Tiff, Webp }

    /// <summary>Conté els valors de codificació seleccionats al diàleg de desament.</summary>
    /// <param name="JpegQuality">Qualitat del JPEG, entre 1 i 100.</param>
    /// <param name="JpegXrLossless">Indica si el JPEG XR es desa sense pèrdua.</param>
    /// <param name="JpegXrQuality">Qualitat del JPEG XR quan es desa amb pèrdua, entre 1 i 100.</param>
    /// <param name="PngInterlace">Mode d’entrellaçat del PNG.</param>
    /// <param name="TiffCompression">Mètode de compressió del TIFF.</param>
    /// <param name="WebpLossless">Indica si SkiaSharp ha de desar el WebP sense pèrdua.</param>
    /// <param name="WebpQuality">Qualitat del WebP amb pèrdua quan es codifica amb SkiaSharp.</param>
    internal sealed record ImageSaveOptions(
        int JpegQuality = 95,
        bool JpegXrLossless = true,
        int JpegXrQuality = 90,
        PngInterlaceOption PngInterlace = PngInterlaceOption.Default,
        TiffCompressOption TiffCompression = TiffCompressOption.Zip,
        bool WebpLossless = false,
        int WebpQuality = 90);
}
