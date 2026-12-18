using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ImageResizer
{

    /// <summary>Conté les propietats del fitxer d’imatge tal com es van llegir en obrir-lo.</summary>
    /// <param name="Format">Nom del format de fitxer que proporciona el còdec.</param>
    /// <param name="PixelFormat">Format dels píxels del fotograma d’origen.</param>
    /// <param name="Width">Amplada original, en píxels.</param>
    /// <param name="Height">Alçada original, en píxels.</param>
    /// <param name="DpiX">Resolució horitzontal original, en punts per polzada.</param>
    /// <param name="DpiY">Resolució vertical original, en punts per polzada.</param>
    /// <param name="Frames">Nombre de fotogrames o pàgines del fitxer.</param>
    /// <param name="Taken">Data de captura informada a les metadades, si està disponible.</param>
    /// <param name="HasColorProfile">Indica si el fotograma té un perfil de color incrustat.</param>
    internal sealed record ImageDetails(string Format, string PixelFormat, int Width, int Height,
        double DpiX, double DpiY, int Frames, string? Taken, bool HasColorProfile);

    /// <summary>Conté els valors dels ajustos de llum i de color aplicables a una imatge.</summary>
    /// <param name="Brightness">Ajust de lluminositat.</param>
    /// <param name="Contrast">Ajust de contrast.</param>
    /// <param name="Saturation">Ajust de saturació.</param>
    /// <param name="Warmth">Ajust de temperatura de color, del blau al vermell.</param>
    /// <param name="Tint">Ajust del tint, del verd al magenta.</param>
    internal readonly record struct Adjustments(double Brightness, double Contrast, double Saturation, double Warmth, double Tint)
    {

        #region Public Properties

        /// <summary>Indica si els ajustos deixen la imatge intacta.</summary>
        /// <value><see langword="true"/> quan tots els ajustos valen zero.</value>
        public bool IsNeutral => this == default;

        #endregion Public Properties
    }

    /// <summary>Carrega, transforma i desa imatges amb els còdecs i les operacions gràfiques de WPF.</summary>
    internal static class ImageOperations
    {

        #region Private Constant/Read-Only Fields

        private const string NativeSaveFilter = "PNG (*.png)|*.png|JPEG (*.jpg)|*.jpg|BMP (*.bmp)|*.bmp|TIFF (*.tiff)|*.tiff|GIF (*.gif)|*.gif|JPEG XR (*.jxr)|*.jxr";
        private static readonly Guid WebpContainerFormat = new("E094B0E2-67F2-45B3-B0EA-115337CA7CF3");

        #endregion Private Constant/Read-Only Fields

        #region Public Constant/Read-Only Fields

        public const string Extensions = ".jpg;.jpeg;.jpe;.jfif;.png;.bmp;.dib;.gif;.tif;.tiff;.ico;.wdp;.jxr;.webp;.heic;.heif;.avif";

        #endregion Public Constant/Read-Only Fields

        #region Public Static Properties

        /// <summary>Obtén els formats disponibles al diàleg de desament.</summary>
        /// <value>Filtre amb WebP quan el sistema disposa d’un codificador WIC compatible.</value>
        public static string SaveFilter => CanEncode(".webp") ? NativeSaveFilter + "|WebP (*.webp)|*.webp" : NativeSaveFilter;

        #endregion Public Static Properties

        #region Private Static Methods

        /// <summary>Compta els fotogrames declarats al contenidor WebP.</summary>
        /// <param name="stream">Flux del fitxer WebP, situat al principi.</param>
        /// <returns>Nombre de blocs de fotograma o zero si el fitxer no en conté.</returns>
        /// <remarks>Permet detectar animacions encara que el descodificador només exposi el primer fotograma.</remarks>
        private static int CountWebpFrames(Stream stream)
        {
            using BinaryReader reader = new(stream, Encoding.ASCII, leaveOpen: true);
            if (stream.Length < 12 || reader.ReadUInt32() != 0x46464952) // RIFF
                return 0;

            long end = Math.Min(stream.Length, 8L + reader.ReadUInt32());
            if (end < 12 || reader.ReadUInt32() != 0x50424557) // WEBP
                return 0;

            int frames = 0;
            while (stream.Position <= end - 8)
            {
                uint chunk = reader.ReadUInt32();
                uint size = reader.ReadUInt32();
                long next = stream.Position + size + (size & 1);
                if (next > end)
                    break;

                if (chunk == 0x464D4E41) // ANMF
                    frames++;

                stream.Position = next;
            }

            return frames;
        }

        /// <summary>Obre el codificador WebP de Windows si està disponible.</summary>
        /// <returns>Codificador WIC o <see langword="null"/> si Windows no el pot crear.</returns>
        private static BitmapEncoder? CreateWebpEncoder()
        {
            BitmapEncoder encoder = BitmapEncoder.Create(WebpContainerFormat);
            try
            {
                // La consulta de les dades força WPF a carregar el còdec del sistema.
                return encoder.CodecInfo is not null ? encoder : null;
            }
            catch (Exception ex) when (ex is NotSupportedException or COMException)
            {
                return null;
            }
        }

        /// <summary>Crea el codificador que correspon a l’extensió del fitxer.</summary>
        /// <param name="path">Camí de sortida que determina el format.</param>
        /// <param name="options">Valors seleccionats al diàleg o <see langword="null"/> per usar els valors per defecte.</param>
        /// <returns>Codificador configurat per al format o <see langword="null"/> si l’extensió no és compatible.</returns>
        private static BitmapEncoder? Encoder(string path, ImageSaveOptions? options = null) => Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => new PngBitmapEncoder { Interlace = options?.PngInterlace ?? PngInterlaceOption.Default },
            ".jpg" or ".jpeg" or ".jpe" or ".jfif" => new JpegBitmapEncoder { QualityLevel = options?.JpegQuality ?? 95 },
            ".bmp" or ".dib" => new BmpBitmapEncoder(),
            ".tiff" or ".tif" => new TiffBitmapEncoder { Compression = options?.TiffCompression ?? TiffCompressOption.Zip },
            ".gif" => new GifBitmapEncoder(),
            ".jxr" or ".wdp" when options is { JpegXrLossless: false } =>
                new WmpBitmapEncoder { ImageQualityLevel = options.JpegXrQuality / 100f },
            ".jxr" or ".wdp" => new WmpBitmapEncoder { Lossless = true },
            ".webp" => CreateWebpEncoder(),
            _ => null
        };

        /// <summary>Compon la imatge sobre un fons blanc per eliminar-ne la transparència.</summary>
        /// <param name="image">Imatge que pot contenir píxels transparents.</param>
        /// <returns>Imatge opaca en format BGR de 24 bits, amb la resolució original.</returns>
        private static BitmapSource Flatten(BitmapSource image)
        {
            DrawingVisual visual = new();
            Rect rect = new(0, 0, image.PixelWidth, image.PixelHeight);
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, rect);
                dc.DrawImage(image, rect);
            }

            RenderTargetBitmap background = new(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Pbgra32);
            background.Render(visual);
            FormatConvertedBitmap opaque = new(background, PixelFormats.Bgr24, null, 0);
            return WithDpi(opaque, image.DpiX, image.DpiY);
        }

        /// <summary>Congela una imatge WPF per compartir-la entre fils i impedir-ne la modificació.</summary>
        /// <typeparam name="T">Tipus concret de la imatge WPF.</typeparam>
        /// <param name="bitmap">Imatge que s’ha de congelar.</param>
        /// <returns>La mateixa instància, un cop congelada.</returns>
        private static T Freeze<T>(T bitmap) where T : BitmapSource
        {
            bitmap.Freeze();
            return bitmap;
        }

        /// <summary>Aplica l’orientació EXIF a la imatge.</summary>
        /// <param name="source">Imatge abans de corregir-ne l’orientació.</param>
        /// <param name="orientation">Codi d’orientació EXIF de la imatge.</param>
        /// <returns>Imatge corregida o la imatge d’entrada si no cal transformar-la.</returns>
        private static BitmapSource Orient(BitmapSource source, ushort orientation)
        {
            return orientation switch
            {
                2 => Transform(source, "horizontal"),
                3 => Freeze(new TransformedBitmap(source, new RotateTransform(180))),
                4 => Transform(source, "vertical"),
                5 => Transform(Transform(source, "horizontal"), "left"),
                6 => Transform(source, "right"),
                7 => Transform(Transform(source, "horizontal"), "right"),
                8 => Transform(source, "left"),
                _ => source
            };
        }

        /// <summary>Llegeix les metadades del fotograma.</summary>
        /// <param name="frame">Fotograma que proporciona les metadades.</param>
        /// <returns>Metadades del fotograma o <see langword="null"/> si no estan disponibles.</returns>
        private static BitmapMetadata? ReadMetadata(BitmapFrame frame)
        {
            try { return frame.Metadata as BitmapMetadata; }
            catch (NotSupportedException) { return null; }
        }

        /// <summary>Cerca l’orientació EXIF a les ubicacions admeses.</summary>
        /// <param name="metadata">Metadades de la imatge, si n’hi ha.</param>
        /// <returns>Codi d’orientació trobat o 1 si la imatge no indica cap transformació.</returns>
        private static ushort ReadOrientation(BitmapMetadata? metadata)
        {
            foreach (string query in new[] { "/app1/ifd/{ushort=274}", "/ifd/{ushort=274}", "/eXIf/ifd/{ushort=274}" })
            {
                try
                {
                    if (metadata?.GetQuery(query) is ushort value)
                        return value;
                }
                catch (NotSupportedException) { }
            }

            return 1;
        }

        /// <summary>Llegeix la data de captura de la imatge.</summary>
        /// <param name="metadata">Metadades de la imatge, si n’hi ha.</param>
        /// <returns>Data de captura tal com es desa a les metadades o <see langword="null"/> si no es pot llegir.</returns>
        private static string? ReadTaken(BitmapMetadata? metadata)
        {
            try { return metadata?.DateTaken; }
            catch (NotSupportedException) { return null; }
        }

        /// <summary>Assigna una resolució a la imatge mantenint-ne els píxels.</summary>
        /// <param name="source">Imatge de la qual es copien els píxels.</param>
        /// <param name="dpiX">Resolució horitzontal en punts per polzada.</param>
        /// <param name="dpiY">Resolució vertical en punts per polzada.</param>
        /// <returns>Còpia congelada amb la resolució indicada.</returns>
        private static BitmapSource WithDpi(BitmapSource source, double dpiX, double dpiY)
        {
            int stride = (source.PixelWidth * source.Format.BitsPerPixel + 7) / 8;
            byte[] pixels = new byte[checked(stride * source.PixelHeight)];
            source.CopyPixels(pixels, stride, 0);
            return Freeze(BitmapSource.Create(source.PixelWidth, source.PixelHeight, dpiX, dpiY,
                source.Format, source.Palette, pixels, stride));
        }

        #endregion Private Static Methods

        #region Public Static Methods

        /// <summary>Aplica ajustos de llum i color a tots els píxels de la imatge.</summary>
        /// <param name="source">Imatge a la qual s’apliquen els ajustos.</param>
        /// <param name="settings">Valors de lluminositat, contrast, saturació, temperatura i tint.</param>
        /// <param name="token">Testimoni que permet cancel·lar el processament entre files.</param>
        /// <returns>Imatge ajustada o la mateixa imatge d’entrada si els ajustos són neutres.</returns>
        /// <remarks>Es conserva el canal alfa dels píxels.</remarks>
        public static BitmapSource Adjust(BitmapSource source, Adjustments settings, CancellationToken token = default)
        {
            if (settings.IsNeutral)
                return source;

            FormatConvertedBitmap bgra = new(source, PixelFormats.Bgra32, null, 0);
            int width = source.PixelWidth;
            int height = source.PixelHeight;
            int stride = checked(width * 4);
            byte[] pixels = new byte[checked(stride * height)];
            bgra.CopyPixels(pixels, stride, 0);

            double brightness = settings.Brightness * 1.8;
            double contrast = Math.Pow(2, settings.Contrast / 50);
            double saturation = 1 + settings.Saturation / 100;
            double warmth = settings.Warmth * 0.55;
            double tint = settings.Tint * 0.55;
            for (int y = 0; y < height; y++)
            {
                token.ThrowIfCancellationRequested();
                for (int i = y * stride; i < (y + 1) * stride; i += 4)
                {
                    double b = pixels[i];
                    double g = pixels[i + 1];
                    double r = pixels[i + 2];
                    double luma = 0.2126 * r + 0.7152 * g + 0.0722 * b;

                    pixels[i] = Channel(b, luma, -warmth + tint / 2);
                    pixels[i + 1] = Channel(g, luma, -tint);
                    pixels[i + 2] = Channel(r, luma, warmth + tint / 2);
                }
            }

            return Freeze(BitmapSource.Create(width, height, source.DpiX, source.DpiY, PixelFormats.Bgra32, null, pixels, stride));

            // Transforma el valor del canal a partir de la luminància i del desplaçament de color.
            // Retorna la intensitat arrodonida i limitada a l’interval de 0 a 255.
            byte Channel(double value, double luma, double shift) =>
                (byte)Math.Max(0, Math.Min(255, Math.Round((luma + (value - luma) * saturation - 127.5) * contrast + 127.5 + brightness + shift)));
        }

        /// <summary>Comprova si hi ha un codificador disponible per a l’extensió del fitxer.</summary>
        /// <param name="path">Camí amb l’extensió que es vol comprovar.</param>
        /// <returns><see langword="true"/> si l’aplicació pot desar en el format indicat per l’extensió.</returns>
        public static bool CanEncode(string path) => Encoder(path) is not null;

        /// <summary>Retalla la imatge i, si escau, la redreça abans d’extreure el rectangle.</summary>
        /// <param name="source">Imatge d’entrada.</param>
        /// <param name="rect">Rectangle de sortida en píxels enters respecte de la imatge redreçada.</param>
        /// <param name="angle">Angle de redreçament, en graus.</param>
        /// <returns>Imatge retallada o la imatge d’entrada si es conserva tot el marc i l’angle és zero.</returns>
        public static BitmapSource Crop(BitmapSource source, Int32Rect rect, double angle)
        {
            if (angle == 0)
            {
                if (rect.X == 0 && rect.Y == 0 && rect.Width == source.PixelWidth && rect.Height == source.PixelHeight)
                    return source;

                return Freeze(new CroppedBitmap(source, rect));
            }

            double width = source.PixelWidth;
            double height = source.PixelHeight;
            double fill = StraightenScale(width, height, angle);
            DrawingVisual visual = new();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.PushTransform(new TranslateTransform(-rect.X, -rect.Y));
                dc.PushTransform(new RotateTransform(angle, width / 2, height / 2));
                dc.PushTransform(new ScaleTransform(fill, fill, width / 2, height / 2));
                dc.DrawImage(source, new Rect(0, 0, width, height));
            }

            RenderTargetBitmap target = new(rect.Width, rect.Height, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            return WithDpi(target, source.DpiX, source.DpiY);
        }

        /// <summary>Identifica els formats que ofereixen opcions de codificació.</summary>
        /// <param name="path">Camí o extensió que determina el format.</param>
        /// <returns>Format configurable o <see langword="null"/> si no té opcions.</returns>
        public static ConfigurableImageFormat? GetConfigurableFormat(string path) => Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" or ".jpe" or ".jfif" => ConfigurableImageFormat.Jpeg,
            ".jxr" or ".wdp" => ConfigurableImageFormat.JpegXr,
            ".png" => ConfigurableImageFormat.Png,
            ".tiff" or ".tif" => ConfigurableImageFormat.Tiff,
            _ => null
        };

        /// <summary>Carrega el primer fotograma o pàgina d’un fitxer d’imatge.</summary>
        /// <param name="path">Camí del fitxer d’entrada.</param>
        /// <returns>Imatge amb l’orientació corregida i informació del fitxer original.</returns>
        /// <remarks>Aplica el perfil de color incrustat quan es pot convertir.</remarks>
        public static (BitmapSource Image, ImageDetails Details) Load(string path)
        {
            using FileStream stream = File.OpenRead(path);
            int webpFrames = 0;
            if (string.Equals(Path.GetExtension(path), ".webp", StringComparison.OrdinalIgnoreCase))
            {
                webpFrames = CountWebpFrames(stream);
                stream.Position = 0;
            }

            BitmapDecoder decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            BitmapFrame frame = decoder.Frames[0];
            BitmapMetadata? metadata = ReadMetadata(frame);
            string? taken = ReadTaken(metadata);
            bool hasProfile = frame.ColorContexts?.Count > 0;
            ImageDetails details = new(decoder.CodecInfo?.FriendlyName ?? Path.GetExtension(path).ToUpperInvariant(),
                frame.Format.ToString(), frame.PixelWidth, frame.PixelHeight, frame.DpiX, frame.DpiY, Math.Max(decoder.Frames.Count, webpFrames), taken, hasProfile);

            BitmapSource bitmap = frame;
            if (hasProfile)
            {
                try
                {
                    bitmap = new ColorConvertedBitmap(frame, frame.ColorContexts![0], new ColorContext(PixelFormats.Bgra32), PixelFormats.Bgra32);
                }
                catch (Exception ex) when (ex is NotSupportedException or ArgumentException or FileFormatException or InvalidOperationException)
                {
                    bitmap = frame;
                }
            }

            return (Orient(Freeze(bitmap), ReadOrientation(metadata)), details);
        }

        /// <summary>Canvia les dimensions en píxels de la imatge amb interpolació d’alta qualitat.</summary>
        /// <param name="source">Imatge que s’ha de redimensionar.</param>
        /// <param name="width">Amplada de sortida, en píxels.</param>
        /// <param name="height">Alçada de sortida, en píxels.</param>
        /// <returns>Imatge amb les dimensions indicades i la resolució original, o la imatge d’entrada si les dimensions coincideixen.</returns>
        public static BitmapSource Resize(BitmapSource source, int width, int height)
        {
            if (source.PixelWidth == width && source.PixelHeight == height)
                return source;

            DrawingVisual visual = new();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (DrawingContext dc = visual.RenderOpen())
                dc.DrawImage(source, new Rect(0, 0, width, height));

            RenderTargetBitmap target = new(width, height, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            return WithDpi(target, source.DpiX, source.DpiY);
        }

        /// <summary>Codifica i desa la imatge en el format corresponent a l’extensió de destinació.</summary>
        /// <param name="image">Imatge que s’ha de desar.</param>
        /// <param name="path">Camí del fitxer de sortida.</param>
        /// <param name="options">Valors de codificació o <see langword="null"/> per usar els valors per defecte.</param>
        /// <remarks>La imatge s’escriu en un fitxer temporal abans de substituir la destinació. L’exportació genera un fotograma sense les metadades d’origen.</remarks>
        public static void Save(BitmapSource image, string path, ImageSaveOptions? options = null)
        {
            BitmapEncoder encoder = Encoder(path, options) ?? throw new NotSupportedException(
                string.Equals(Path.GetExtension(path), ".webp", StringComparison.OrdinalIgnoreCase)
                    ? "El Windows no té cap codificador WebP compatible."
                    : "Tria un format de desament compatible.");
            BitmapSource output = encoder is JpegBitmapEncoder or BmpBitmapEncoder ? Flatten(image) : image;
            encoder.Frames.Add(BitmapFrame.Create(output, null, null, null));
            string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
            string temporary = Path.Combine(directory, $".llenc-{Guid.NewGuid():N}.tmp");
            try
            {
                using (FileStream stream = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    encoder.Save(stream);
                    stream.Flush(flushToDisk: true);
                }

                if (File.Exists(path))
                    File.Replace(temporary, path, null);
                else
                    File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }

        /// <summary>Calcula l’escala necessària perquè la imatge redreçada cobreixi tot el marc.</summary>
        /// <param name="width">Amplada de la imatge.</param>
        /// <param name="height">Alçada de la imatge, en la mateixa unitat que l’amplada.</param>
        /// <param name="angle">Angle de redreçament, en graus.</param>
        /// <returns>Factor d’ampliació que evita els cantons buits després de la rotació.</returns>
        public static double StraightenScale(double width, double height, double angle)
        {
            double radians = Math.Abs(angle) * Math.PI / 180;
            return Math.Cos(radians) + Math.Sin(radians) * Math.Max(width / height, height / width);
        }

        /// <summary>Gira la imatge 90 graus o hi aplica una reflexió.</summary>
        /// <param name="source">Imatge que s’ha de transformar.</param>
        /// <param name="action">Acció: <c>left</c>, <c>right</c>, <c>horizontal</c> o <c>vertical</c>.</param>
        /// <returns>Imatge transformada i congelada.</returns>
        public static BitmapSource Transform(BitmapSource source, string action)
        {
            Transform transform = action switch
            {
                "left" => new RotateTransform(-90),
                "right" => new RotateTransform(90),
                "horizontal" => new ScaleTransform(-1, 1),
                "vertical" => new ScaleTransform(1, -1),
                _ => throw new ArgumentOutOfRangeException(nameof(action))
            };
            return Freeze(new TransformedBitmap(source, transform));
        }

        #endregion Public Static Methods
    }
}
