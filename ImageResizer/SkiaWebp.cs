using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

namespace ImageResizer
{
    /// <summary>Codifica WebP amb SkiaSharp quan Windows no ofereix un codificador WIC per a aquest format.</summary>
    internal static class SkiaWebp
    {
        #region Public Static Methods

        /// <summary>Comprova que els components de SkiaSharp poden codificar una imatge WebP.</summary>
        /// <returns><see langword="true"/> si la codificació de prova funciona.</returns>
        public static bool Probe()
        {
            using SKBitmap bitmap = new(new SKImageInfo(1, 1, SKColorType.Bgra8888, SKAlphaType.Unpremul));
            using SKPixmap pixels = bitmap.PeekPixels();
            using MemoryStream stream = new();
            return SKWebpEncoder.Encode(stream, pixels, new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossy, 90));
        }

        /// <summary>Escriu la imatge en WebP i conserva el canal alfa.</summary>
        /// <param name="stream">Flux on s’ha d’escriure el fitxer.</param>
        /// <param name="image">Imatge que s’ha de codificar.</param>
        /// <param name="options">Valors triats al diàleg de desament o els valors per defecte.</param>
        public static void Save(Stream stream, BitmapSource image, ImageSaveOptions? options)
        {
            const int maximumWebpSide = 16383;
            if (image.PixelWidth > maximumWebpSide || image.PixelHeight > maximumWebpSide)
                throw new NotSupportedException("El format WebP admet fins a 16.383 píxels per costat.");

            BitmapSource source = image.Format == PixelFormats.Bgra32
                ? image : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            using SKBitmap bitmap = new(new SKImageInfo(source.PixelWidth, source.PixelHeight, SKColorType.Bgra8888, SKAlphaType.Unpremul));
            source.CopyPixels(Int32Rect.Empty, bitmap.GetPixels(), checked(bitmap.RowBytes * bitmap.Height), bitmap.RowBytes);
            using SKPixmap pixels = bitmap.PeekPixels();
            SKWebpEncoderOptions encoderOptions = options?.WebpLossless == true
                ? new(SKWebpEncoderCompression.Lossless, 75)
                : new(SKWebpEncoderCompression.Lossy, options?.WebpQuality ?? 90);
            if (!SKWebpEncoder.Encode(stream, pixels, encoderOptions))
                throw new IOException("SkiaSharp no ha pogut codificar la imatge WebP.");
        }

        #endregion Public Static Methods
    }
}
