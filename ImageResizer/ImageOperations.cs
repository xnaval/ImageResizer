using System.Collections.ObjectModel;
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
    /// <param name="Metadata">Camps descriptius que es poden tornar a desar.</param>
    internal sealed record ImageDetails(string Format, string PixelFormat, int Width, int Height,
        double DpiX, double DpiY, int Frames, string? Taken, bool HasColorProfile, ImageExportMetadata? Metadata = null);

    /// <summary>Conté els valors dels ajustos de llum i de color aplicables a una imatge.</summary>
    /// <param name="Brightness">Ajust de lluminositat.</param>
    /// <param name="Contrast">Ajust de contrast.</param>
    /// <param name="Saturation">Ajust de saturació.</param>
    /// <param name="Warmth">Ajust de temperatura de color, del blau al vermell.</param>
    /// <param name="Tint">Ajust del tint, del verd al magenta.</param>
    /// <param name="Highlights">Ajust de les llums altes.</param>
    /// <param name="Shadows">Ajust de les ombres.</param>
    internal readonly record struct Adjustments(double Brightness, double Contrast, double Saturation, double Warmth, double Tint,
        double Highlights = 0, double Shadows = 0)
    {

        #region Public Properties

        /// <summary>Indica si els ajustos deixen la imatge intacta.</summary>
        /// <value><see langword="true"/> quan tots els ajustos valen zero.</value>
        public bool IsNeutral => this == default;

        #endregion Public Properties
    }

    /// <summary>Conté els camps descriptius que es poden tornar a desar quan l’usuari ho demana.</summary>
    /// <param name="Title">Títol de la imatge.</param>
    /// <param name="Author">Autoria de la imatge.</param>
    /// <param name="Copyright">Avís de drets d’autor.</param>
    /// <param name="DateTaken">Data de captura.</param>
    internal sealed record ImageExportMetadata(string? Title, ReadOnlyCollection<string>? Author, string? Copyright, string? DateTaken);

    /// <summary>Carrega, transforma i desa imatges amb els còdecs i les operacions gràfiques de WPF.</summary>
    internal static partial class ImageOperations
    {

        #region Private Constant/Read-Only Fields

        private const string NativeSaveFilter = "PNG (*.png)|*.png|JPEG (*.jpg)|*.jpg|BMP (*.bmp)|*.bmp|TIFF (*.tiff)|*.tiff|GIF (*.gif)|*.gif|JPEG XR (*.jxr)|*.jxr";
        private static readonly Lazy<bool> SkiaWebpAvailable = new(ProbeSkiaWebp);
        private static readonly Guid WebpContainerFormat = new("E094B0E2-67F2-45B3-B0EA-115337CA7CF3");

        #endregion Private Constant/Read-Only Fields

        #region Public Constant/Read-Only Fields

        public const string Extensions = ".jpg;.jpeg;.jpe;.jfif;.png;.bmp;.dib;.gif;.tif;.tiff;.ico;.wdp;.jxr;.webp;.heic;.heif;.avif";

        #endregion Public Constant/Read-Only Fields

        #region Public Static Properties

        /// <summary>Obtén els formats disponibles al diàleg de desament.</summary>
        /// <value>Filtre amb els formats disponibles, inclòs WebP si hi ha un codificador WIC o SkiaSharp.</value>
        public static string SaveFilter => CanEncode(".webp") ? NativeSaveFilter + "|WebP (*.webp)|*.webp" : NativeSaveFilter;

        #endregion Public Static Properties

        #region Private Static Methods

        /// <summary>Aplica una passada de desenfocament de caixa als píxels de la selecció.</summary>
        /// <param name="input">Array de píxels d’entrada.</param>
        /// <param name="output">Array de píxels de sortida.</param>
        /// <param name="width">Amplada de la imatge.</param>
        /// <param name="height">Alçada de la imatge.</param>
        /// <param name="radius">Radi del desenfocament.</param>
        /// <param name="horizontal">Indica si la passada és horitzontal o vertical.</param>
        private static void BlurPass(byte[] input, byte[] output, int width, int height, int radius, bool horizontal)
        {
            int length = horizontal ? width : height;
            int lines = horizontal ? height : width;

            int step = horizontal ? 4 : checked(width * 4);
            int lineStep = horizontal ? checked(width * 4) : 4;

            int effectiveRadius = Math.Min(radius, length - 1);

            for (int line = 0; line < lines; line++)
            {
                int lineStart = line * lineStep;

                for (int channel = 0; channel < 4; channel++)
                {
                    long sum = 0;
                    int left = 0;
                    int right = effectiveRadius;

                    for (int i = left; i <= right; i++)
                        sum += input[lineStart + i * step + channel];

                    for (int position = 0; position < length; position++)
                    {
                        int count = right - left + 1;
                        int index = lineStart + position * step + channel;

                        output[index] = (byte)((sum + count / 2) / count);

                        if (position == length - 1)
                            break;

                        int nextLeft = Math.Max(0, position + 1 - effectiveRadius);
                        int nextRight = (int)Math.Min(
                            length - 1L,
                            (long)position + 1 + effectiveRadius);

                        while (left < nextLeft)
                        {
                            sum -= input[lineStart + left * step + channel];
                            left++;
                        }

                        while (right < nextRight)
                        {
                            right++;
                            sum += input[lineStart + right * step + channel];
                        }
                    }
                }
            }
        }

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

        /// <summary>Crea un conjunt nou de metadades només amb els camps descriptius admesos.</summary>
        /// <param name="encoder">Codificador de destinació.</param>
        /// <param name="metadata">Camps d’origen que es poden conservar.</param>
        /// <returns>Metadades noves per a JPEG o TIFF, o <see langword="null"/> si no escau.</returns>
        private static BitmapMetadata? CreateExportMetadata(BitmapEncoder encoder, ImageExportMetadata? metadata)
        {
            if (metadata is null || encoder is not (JpegBitmapEncoder or TiffBitmapEncoder))
                return null;

            BitmapMetadata result = new(encoder is JpegBitmapEncoder ? "jpg" : "tiff");
            if (!string.IsNullOrEmpty(metadata.Title))
                SetMetadata(() => result.Title = metadata.Title);
            if (metadata.Author is { Count: > 0 })
                SetMetadata(() => result.Author = metadata.Author);
            if (!string.IsNullOrEmpty(metadata.Copyright))
                SetMetadata(() => result.Copyright = metadata.Copyright);
            if (!string.IsNullOrEmpty(metadata.DateTaken))
                SetMetadata(() => result.DateTaken = metadata.DateTaken);
            return result;
        }

        /// <summary>Obre el codificador WebP de Windows si està disponible.</summary>
        /// <returns>Codificador WIC o <see langword="null"/> si Windows no el pot crear.</returns>
        private static BitmapEncoder? CreateWebpEncoder()
        {
            try
            {
                BitmapEncoder encoder = BitmapEncoder.Create(WebpContainerFormat);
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

        /// <summary>Calcula la luminància d’un píxel a partir dels canals RGB.</summary>
        /// <param name="red">Valor del canal vermell.</param>
        /// <param name="green">Valor del canal verd.</param>
        /// <param name="blue">Valor del canal blau.</param>
        /// <returns>Luminància en la mateixa escala que els canals.</returns>
        private static double Luminance(double red, double green, double blue) =>
            0.2126 * red + 0.7152 * green + 0.0722 * blue;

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

        /// <summary>Troba la luminància que correspon a un percentatge dels píxels visibles.</summary>
        /// <param name="histogram">Recompte per nivell de luminància.</param>
        /// <param name="count">Nombre de píxels visibles.</param>
        /// <param name="fraction">Fracció de píxels que s’ha d’acumular.</param>
        /// <returns>Nivell de luminància del percentil sol·licitat.</returns>
        private static int Percentile(int[] histogram, int count, double fraction)
        {
            int target = (int)Math.Ceiling(count * fraction);
            int accumulated = 0;
            for (int i = 0; i < histogram.Length; i++)
            {
                accumulated += histogram[i];
                if (accumulated >= target)
                    return i;
            }

            return 255;
        }

        /// <summary>Comprova si es pot carregar el codificador WebP de SkiaSharp.</summary>
        /// <returns><see langword="true"/> si el codificador es pot utilitzar.</returns>
        private static bool ProbeSkiaWebp()
        {
            try
            {
                return SkiaWebp.Probe();
            }
            catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException or
                TypeInitializationException or DllNotFoundException or EntryPointNotFoundException)
            {
                return false;
            }
        }

        /// <summary>Llegeix només els camps de metadades que es poden tornar a desar.</summary>
        /// <param name="metadata">Metadades del fotograma d’origen.</param>
        /// <param name="taken">Data de captura llegida prèviament.</param>
        /// <returns>Camps descriptius, o <see langword="null"/> si no hi ha metadades.</returns>
        private static ImageExportMetadata? ReadExportMetadata(BitmapMetadata? metadata, string? taken)
        {
            if (metadata is null)
                return null;

            return new ImageExportMetadata(ReadMetadataValue(() => metadata.Title),
                ReadMetadataValue(() => metadata.Author), ReadMetadataValue(() => metadata.Copyright), taken);
        }

        /// <summary>Llegeix les metadades del fotograma.</summary>
        /// <param name="frame">Fotograma que proporciona les metadades.</param>
        /// <returns>Metadades del fotograma o <see langword="null"/> si no estan disponibles.</returns>
        private static BitmapMetadata? ReadMetadata(BitmapFrame frame)
        {
            try { return frame.Metadata as BitmapMetadata; }
            catch (NotSupportedException) { return null; }
        }

        /// <summary>Llegeix un camp de metadades si el còdec l’ofereix.</summary>
        /// <typeparam name="T">Tipus del camp.</typeparam>
        /// <param name="read">Funció que llegeix el camp.</param>
        /// <returns>Valor del camp o <see langword="null"/> si no està disponible.</returns>
        private static T? ReadMetadataValue<T>(Func<T?> read) where T : class
        {
            try { return read(); }
            catch (Exception ex) when (ex is NotSupportedException or COMException or ArgumentException) { return null; }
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

        /// <summary>Assigna un camp si el codificador permet escriure’l.</summary>
        /// <param name="write">Acció que assigna el valor.</param>
        private static void SetMetadata(Action write)
        {
            try { write(); }
            catch (Exception ex) when (ex is NotSupportedException or COMException or ArgumentException) { }
        }

        /// <summary>Converteix la imatge a format Pbgra32 si cal.</summary>
        /// <param name="source">Imatge que s’ha de convertir.</param>
        /// <returns>Imatge en format Pbgra32.</returns>
        private static BitmapSource ToPbgra32(BitmapSource source)
        {
            return source.Format == PixelFormats.Pbgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        }

        /// <summary>Comprova que el rectangle estigui contingut dins la imatge.</summary>
        /// <param name="source">Imatge de la qual es comprova el rectangle.</param>
        /// <param name="area">Rectangle que s’ha de validar.</param>
        private static void ValidateArea(BitmapSource source, Int32Rect area)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));

            if (area.X < 0 || area.Y < 0 ||
                area.Width <= 0 || area.Height <= 0 ||
                area.X > source.PixelWidth ||
                area.Y > source.PixelHeight ||
                area.Width > source.PixelWidth - area.X ||
                area.Height > source.PixelHeight - area.Y)
            {
                throw new ArgumentOutOfRangeException(nameof(area), "El rectangle ha de tenir dimensions positives i estar contingut dins la imatge.");
            }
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

        /// <summary>Escriu un rectangle de píxels dins la imatge.</summary>
        /// <param name="source">Imatge de destinació.</param>
        /// <param name="area">Rectangle dins la imatge on s’han d’escriure els píxels.</param>
        /// <param name="pixels">Array de píxels a escriure.</param>
        /// <param name="stride">Nombre de bytes per fila de píxels.</param>
        /// <returns>Imatge amb els píxels escrits.</returns>
        private static BitmapSource WriteArea(BitmapSource source, Int32Rect area, byte[] pixels, int stride)
        {
            WriteableBitmap result = new(source);
            result.WritePixels(new Int32Rect(0, 0, area.Width, area.Height), pixels, stride, area.X, area.Y);
            return Freeze(result);
        }

        /// <summary>Insereix el resultat d’un filtre sense reconvertir els píxels BGRA de fora del rectangle.</summary>
        /// <param name="source">Imatge original abans de la conversió.</param>
        /// <param name="premultiplied">Font amb alfa premultiplicat usada pel filtre.</param>
        /// <param name="area">Rectangle que s’ha processat.</param>
        /// <param name="pixels">Píxels premultiplicats resultants del filtre.</param>
        /// <param name="stride">Nombre de bytes per fila de la selecció.</param>
        /// <returns>Imatge amb la selecció substituïda.</returns>
        private static BitmapSource WriteFilteredArea(BitmapSource source, BitmapSource premultiplied,
            Int32Rect area, byte[] pixels, int stride)
        {
            if (source.Format != PixelFormats.Bgra32)
                return WriteArea(premultiplied, area, pixels, stride);

            BitmapSource patch = BitmapSource.Create(area.Width, area.Height, source.DpiX, source.DpiY,
                PixelFormats.Pbgra32, null, pixels, stride);
            FormatConvertedBitmap straight = new(patch, PixelFormats.Bgra32, null, 0);
            byte[] converted = new byte[pixels.Length];
            straight.CopyPixels(converted, stride, 0);
            return WriteArea(source, area, converted, stride);
        }

        #endregion Private Static Methods

        #region Public Static Methods

        /// <summary>Centra la imatge sencera sobre un fons opac de les dimensions indicades.</summary>
        /// <param name="source">Imatge que s’ha de centrar.</param>
        /// <param name="width">Amplada del fons en píxels.</param>
        /// <param name="height">Alçada del fons en píxels.</param>
        /// <param name="color">Color del fons.</param>
        /// <returns>Imatge composta amb el fons i la resolució original.</returns>
        public static BitmapSource AddSolidBackground(BitmapSource source, int width, int height, Color color)
        {
            DrawingVisual visual = new();
            using (DrawingContext context = visual.RenderOpen())
            {
                context.DrawRectangle(new SolidColorBrush(color), null, new Rect(0, 0, width, height));
                context.DrawImage(source, new Rect((width - source.PixelWidth) / 2, (height - source.PixelHeight) / 2,
                    source.PixelWidth, source.PixelHeight));
            }

            RenderTargetBitmap output = new(width, height, 96, 96, PixelFormats.Pbgra32);
            output.Render(visual);
            return WithDpi(output, source.DpiX, source.DpiY);
        }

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
                    double luma = Luminance(r, g, b);
                    double light = luma / 255;
                    // Els pesos separen les zones clares i fosques i suavitzen els extrems.
                    double tone = 2.2 * light * (1 - light) *
                        (settings.Shadows * (1 - light) * (1 - light) + settings.Highlights * light * light);

                    pixels[i] = Channel(b, luma, tone - warmth + tint / 2);
                    pixels[i + 1] = Channel(g, luma, tone - tint);
                    pixels[i + 2] = Channel(r, luma, tone + warmth + tint / 2);
                }
            }

            return Freeze(BitmapSource.Create(width, height, source.DpiX, source.DpiY, PixelFormats.Bgra32, null, pixels, stride));

            // Transforma el valor del canal a partir de la luminància i del desplaçament de color.
            // Retorna la intensitat arrodonida i limitada a l’interval de 0 a 255.
            byte Channel(double value, double luma, double shift) =>
                (byte)Math.Max(0, Math.Min(255, Math.Round((luma + (value - luma) * saturation - 127.5) * contrast + 127.5 + brightness + shift)));
        }

        /// <summary>Analitza una mostra de la imatge per proposar una correcció suau.</summary>
        /// <param name="source">Imatge que es vol analitzar.</param>
        /// <returns>Ajustos orientats a equilibrar llum i contrast.</returns>
        public static Adjustments AnalyzeEnhancement(BitmapSource source)
        {
            double factor = Math.Min(1, 320d / Math.Max(source.PixelWidth, source.PixelHeight));
            BitmapSource sample = Resize(source, Math.Max(1, (int)Math.Round(source.PixelWidth * factor)),
                Math.Max(1, (int)Math.Round(source.PixelHeight * factor)));
            FormatConvertedBitmap pixels = new(sample, PixelFormats.Bgra32, null, 0);
            int stride = sample.PixelWidth * 4;
            byte[] data = new byte[stride * sample.PixelHeight];
            pixels.CopyPixels(data, stride, 0);
            int[] histogram = new int[256];
            int count = 0;
            for (int i = 0; i < data.Length; i += 4)
            {
                if (data[i + 3] < 32)
                    continue;

                histogram[(int)Luminance(data[i + 2], data[i + 1], data[i])]++;
                count++;
            }

            if (count == 0)
                return default;

            int low = Percentile(histogram, count, 0.1);
            int middle = Percentile(histogram, count, 0.5);
            int high = Percentile(histogram, count, 0.9);
            double brightness = Math.Round(Math.Max(-13, Math.Min(27, (125 - middle) * 0.24)));
            double contrast = Math.Round(Math.Max(0, Math.Min(10, (165 - high + low) * 0.075)));
            double shadows = Math.Round(Math.Max(0, Math.Min(25, (68 - low) * 0.48)));
            double highlights = Math.Round(Math.Min(0, (229 - high) * 0.65));
            return new Adjustments(brightness, contrast, 0, 0, 0, highlights, shadows);
        }

        /// <summary>Aplica un efecte de reparació dins del contorn seleccionat.</summary>
        /// <param name="source">Imatge original.</param>
        /// <param name="selection">Límits i contorn de la selecció en píxels.</param>
        /// <param name="effect">Funció que aplica l’efecte a un rectangle de la imatge rebuda.</param>
        /// <returns>Imatge editada, o la imatge original si la selecció no cobreix cap píxel.</returns>
        /// <remarks>Els píxels coberts almenys a la meitat se substitueixen completament, inclosos els de la vora.</remarks>
        public static BitmapSource ApplyRepairSelection(BitmapSource source, RepairSelection selection,
            Func<BitmapSource, Int32Rect, BitmapSource> effect)
        {
            Int32Rect bounds = selection.Bounds;
            if (selection.Mask is not Geometry geometry)
                return effect(source, bounds);

            ValidateArea(source, bounds);
            DrawingVisual visual = new();
            using (DrawingContext context = visual.RenderOpen())
            {
                context.PushTransform(new TranslateTransform(-bounds.X, -bounds.Y));
                context.DrawGeometry(Brushes.White, null, geometry);
            }

            RenderTargetBitmap mask = new(bounds.Width, bounds.Height, 96, 96, PixelFormats.Pbgra32);
            mask.Render(visual);

            BitmapSource target = source.Format == PixelFormats.Bgra32 || source.Format == PixelFormats.Pbgra32
                ? source
                : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            CroppedBitmap cropped = new(target, bounds);
            BitmapSource adjusted = effect(cropped, new Int32Rect(0, 0, bounds.Width, bounds.Height));
            if (adjusted.Format != target.Format)
                adjusted = new FormatConvertedBitmap(adjusted, target.Format, null, 0);

            int stride = checked(bounds.Width * 4);
            byte[] pixels = new byte[checked(stride * bounds.Height)];
            target.CopyPixels(bounds, pixels, stride, 0);
            byte[] maskRow = new byte[stride];
            byte[] adjustedRow = new byte[stride];
            bool hasSelectedPixels = false;
            for (int y = 0; y < bounds.Height; y++)
            {
                Int32Rect row = new(0, y, bounds.Width, 1);
                mask.CopyPixels(row, maskRow, stride, 0);
                adjusted.CopyPixels(row, adjustedRow, stride, 0);
                for (int i = 0; i < stride; i += 4)
                {
                    if (maskRow[i + 3] < 128)
                        continue;

                    Buffer.BlockCopy(adjustedRow, i, pixels, y * stride + i, 4);
                    hasSelectedPixels = true;
                }
            }

            return hasSelectedPixels ? WriteArea(target, bounds, pixels, stride) : source;
        }

        /// <summary>Difumina una zona amb un desenfocament de caixa separable.</summary>
        /// <param name="source">Imatge original.</param>
        /// <param name="area">Rectangle en píxels contingut dins la imatge.</param>
        /// <param name="radius">
        /// Radi del desenfocament, en píxels. Mínim 1.
        /// La finestra té una mida de fins a (2 × radius + 1) per eix.
        /// </param>
        /// <returns>Còpia congelada de la imatge amb la zona difuminada.</returns>
        public static BitmapSource Blur(BitmapSource source, Int32Rect area, int radius = 10)
        {
            ValidateArea(source, area);

            if (radius < 1)
                throw new ArgumentOutOfRangeException(nameof(radius));

            BitmapSource bitmap = ToPbgra32(source);

            int stride = checked(area.Width * 4);
            int length = checked(stride * area.Height);

            byte[] pixels = new byte[length];
            byte[] temporary = new byte[length];

            bitmap.CopyPixels(area, pixels, stride, 0);

            // Dues passades amb suma mòbil: horitzontal i vertical.
            BlurPass(pixels, temporary, area.Width, area.Height, radius, true);
            BlurPass(temporary, pixels, area.Width, area.Height, radius, false);

            return WriteFilteredArea(source, bitmap, area, pixels, stride);
        }

        /// <summary>Comprova si hi ha un codificador disponible per a l’extensió del fitxer.</summary>
        /// <param name="path">Camí amb l’extensió que es vol comprovar.</param>
        /// <returns><see langword="true"/> si l’aplicació pot desar en el format indicat per l’extensió.</returns>
        public static bool CanEncode(string path) => Encoder(path) is not null ||
            (string.Equals(Path.GetExtension(path), ".webp", StringComparison.OrdinalIgnoreCase) && SkiaWebpAvailable.Value);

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
            ".webp" when CreateWebpEncoder() is null && SkiaWebpAvailable.Value => ConfigurableImageFormat.Webp,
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
                frame.Format.ToString(), frame.PixelWidth, frame.PixelHeight, frame.DpiX, frame.DpiY,
                Math.Max(decoder.Frames.Count, webpFrames), taken, hasProfile, ReadExportMetadata(metadata, taken));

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

        /// <summary>Pixela una zona mitjançant blocs de color mitjà.</summary>
        /// <param name="source">Imatge original.</param>
        /// <param name="area">Rectangle en píxels contingut dins la imatge.</param>
        /// <param name="blockSize">Costat dels blocs, en píxels. Mínim 1.</param>
        /// <returns>Còpia congelada de la imatge amb la zona pixelada.</returns>
        public static BitmapSource Pixelate(BitmapSource source, Int32Rect area, int blockSize = 12)
        {
            ValidateArea(source, area);

            if (blockSize < 1)
                throw new ArgumentOutOfRangeException(nameof(blockSize));

            BitmapSource bitmap = ToPbgra32(source);

            int stride = checked(area.Width * 4);
            byte[] pixels = new byte[checked(stride * area.Height)];

            bitmap.CopyPixels(area, pixels, stride, 0);

            for (int y = 0; y < area.Height;)
            {
                int height = Math.Min(blockSize, area.Height - y);

                for (int x = 0; x < area.Width;)
                {
                    int width = Math.Min(blockSize, area.Width - x);

                    long blue = 0;
                    long green = 0;
                    long red = 0;
                    long alpha = 0;

                    for (int by = y; by < y + height; by++)
                    {
                        int index = by * stride + x * 4;

                        for (int bx = 0; bx < width; bx++, index += 4)
                        {
                            blue += pixels[index];
                            green += pixels[index + 1];
                            red += pixels[index + 2];
                            alpha += pixels[index + 3];
                        }
                    }

                    long count = (long)width * height;

                    byte b = (byte)((blue + count / 2) / count);
                    byte g = (byte)((green + count / 2) / count);
                    byte r = (byte)((red + count / 2) / count);
                    byte a = (byte)((alpha + count / 2) / count);

                    for (int by = y; by < y + height; by++)
                    {
                        int index = by * stride + x * 4;

                        for (int bx = 0; bx < width; bx++, index += 4)
                        {
                            pixels[index] = b;
                            pixels[index + 1] = g;
                            pixels[index + 2] = r;
                            pixels[index + 3] = a;
                        }
                    }

                    x += width;
                }

                y += height;
            }

            return WriteFilteredArea(source, bitmap, area, pixels, stride);
        }

        /// <summary>Substitueix tots els píxels del rectangle per un color opac.</summary>
        /// <param name="source">Imatge que conté la dada que es vol tapar.</param>
        /// <param name="area">Rectangle en píxels contingut dins la imatge.</param>
        /// <param name="color">Color RGB del rectangle.</param>
        /// <returns>Còpia de la imatge amb els píxels del rectangle substituïts.</returns>
        public static BitmapSource Redact(BitmapSource source, Int32Rect area, Color color)
        {
            ValidateArea(source, area);
            BitmapSource bgra = source.Format == PixelFormats.Bgra32
                ? source
                : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int stride = checked(area.Width * 4);
            byte[] cover = new byte[checked(stride * area.Height)];
            for (int i = 0; i < cover.Length; i += 4)
            {
                cover[i] = color.B;
                cover[i + 1] = color.G;
                cover[i + 2] = color.R;
                cover[i + 3] = 255;
            }

            return WriteArea(bgra, area, cover, stride);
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
        /// <param name="metadata">Camps descriptius que es poden incloure o <see langword="null"/> per ometre’ls.</param>
        /// <remarks>La imatge s’escriu en un fitxer temporal i es genera un fotograma nou sense les metadades, el perfil ni la miniatura originals.</remarks>
        public static void Save(BitmapSource image, string path, ImageSaveOptions? options = null, ImageExportMetadata? metadata = null)
        {
            BitmapEncoder? encoder = Encoder(path, options);
            if (encoder is null && !(string.Equals(Path.GetExtension(path), ".webp", StringComparison.OrdinalIgnoreCase) &&
                SkiaWebpAvailable.Value))
                throw new NotSupportedException("No hi ha cap codificador disponible per al format triat.");
            string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
            string temporary = Path.Combine(directory, $".llenc-{Guid.NewGuid():N}.tmp");
            try
            {
                using (FileStream stream = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    if (encoder is null)
                    {
                        SkiaWebp.Save(stream, image, options);
                    }
                    else
                    {
                        BitmapSource output = encoder is JpegBitmapEncoder or BmpBitmapEncoder ? Flatten(image) : image;
                        encoder.Frames.Add(BitmapFrame.Create(output, null, CreateExportMetadata(encoder, metadata), null));
                        encoder.Save(stream);
                    }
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
