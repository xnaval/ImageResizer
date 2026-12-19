using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ImageResizer
{
    /// <summary>Identifica els tractaments disponibles per al fons d’una fotografia.</summary>
    internal enum BackgroundEffect { Blur, Transparent, Solid }

    /// <summary>Combina la cobertura del subjecte amb el fons que ha triat l’usuari.</summary>
    internal static class BackgroundEffects
    {
        #region Private Static Methods

        /// <summary>Interpola la cobertura entre els quatre píxels més pròxims de la màscara.</summary>
        /// <param name="mask">Màscara del subjecte.</param>
        /// <param name="x">Columna fraccionària en coordenades de la màscara.</param>
        /// <param name="y">Fila fraccionària en coordenades de la màscara.</param>
        /// <returns>Cobertura interpolada entre zero i 255.</returns>
        private static int Sample(BackgroundMask mask, double x, double y)
        {
            double column = Math.Max(0, Math.Min(mask.Width - 1, x));
            double row = Math.Max(0, Math.Min(mask.Height - 1, y));
            int left = (int)column, top = (int)row;
            int right = Math.Min(left + 1, mask.Width - 1);
            int bottom = Math.Min(top + 1, mask.Height - 1);
            double fractionX = column - left, fractionY = row - top;
            int upper = top * mask.Width, lower = bottom * mask.Width;
            double first = mask.Coverage[upper + left] * (1 - fractionX) + mask.Coverage[upper + right] * fractionX;
            double second = mask.Coverage[lower + left] * (1 - fractionX) + mask.Coverage[lower + right] * fractionX;
            return (int)(first * (1 - fractionY) + second * fractionY + 0.5);
        }

        #endregion Private Static Methods

        #region Public Static Methods

        /// <summary>Desenfoca, fa transparent o pinta la zona que la màscara identifica com a fons.</summary>
        /// <param name="source">Imatge de resolució completa.</param>
        /// <param name="mask">Cobertura del subjecte detectat.</param>
        /// <param name="effect">Tractament triat per al fons.</param>
        /// <param name="color">Color usat en el tractament de fons opac.</param>
        /// <returns>Imatge composta, congelada i amb les dimensions i la resolució originals.</returns>
        public static BitmapSource Apply(BitmapSource source, BackgroundMask mask, BackgroundEffect effect, Color color)
        {
            BitmapSource premultiplied = source.Format == PixelFormats.Pbgra32 ? source
                : new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
            int width = source.PixelWidth, height = source.PixelHeight;
            int stride = checked(width * 4);
            byte[] pixels = new byte[checked(stride * height)];
            premultiplied.CopyPixels(pixels, stride, 0);
            double scaleX = (double)mask.Width / width, scaleY = (double)mask.Height / height;
            BitmapSource? blurred = null;
            byte[] replacement = new byte[stride];
            if (effect == BackgroundEffect.Blur)
            {
                int radius = Math.Max(3, Math.Min(60, Math.Max(width, height) / 55));
                blurred = ImageOperations.Blur(premultiplied, new Int32Rect(0, 0, width, height), radius);
            }
            else if (effect == BackgroundEffect.Solid)
            {
                for (int i = 0; i < stride; i += 4)
                {
                    replacement[i] = color.B;
                    replacement[i + 1] = color.G;
                    replacement[i + 2] = color.R;
                    replacement[i + 3] = 255;
                }
            }

            for (int y = 0; y < height; y++)
            {
                blurred?.CopyPixels(new Int32Rect(0, y, width, 1), replacement, stride, 0);
                double maskY = (y + 0.5) * scaleY - 0.5;
                int offset = y * stride;
                for (int x = 0; x < width; x++)
                {
                    int foreground = Sample(mask, (x + 0.5) * scaleX - 0.5, maskY);
                    if (foreground == 255)
                        continue;

                    for (int channel = 0; channel < 4; channel++)
                    {
                        int index = x * 4 + channel;
                        pixels[offset + index] = (byte)((pixels[offset + index] * foreground +
                            replacement[index] * (255 - foreground) + 127) / 255);
                    }
                }
            }

            BitmapSource result = BitmapSource.Create(width, height, source.DpiX, source.DpiY,
                PixelFormats.Pbgra32, null, pixels, stride);
            result.Freeze();
            return result;
        }

        #endregion Public Static Methods
    }
}
