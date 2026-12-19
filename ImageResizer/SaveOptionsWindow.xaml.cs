using System.Windows;
using System.Windows.Media.Imaging;

namespace ImageResizer
{
    /// <summary>Mostra els ajustos de codificació del format seleccionat.</summary>
    internal partial class SaveOptionsWindow : Window
    {
        #region Private Constant/Read-Only Fields

        private readonly ConfigurableImageFormat format;

        #endregion Private Constant/Read-Only Fields

        #region Constructors

        /// <summary>Inicialitza els controls amb els valors de la sessió de desament.</summary>
        /// <param name="pFormat">Format les opcions del qual s’han de mostrar.</param>
        /// <param name="options">Valors actuals del format.</param>
        public SaveOptionsWindow(ConfigurableImageFormat pFormat, ImageSaveOptions options)
        {
            this.format = pFormat;
            InitializeComponent();
            string label = pFormat switch
            {
                ConfigurableImageFormat.JpegXr => "JPEG XR",
                ConfigurableImageFormat.Webp => "WebP",
                _ => pFormat.ToString().ToUpperInvariant()
            };
            Title = $"Opcions de {label}";
            switch (pFormat)
            {
                case ConfigurableImageFormat.Jpeg:
                    QualityPanel.Visibility = Visibility.Visible;
                    Quality.Value = options.JpegQuality;
                    break;
                case ConfigurableImageFormat.JpegXr:
                case ConfigurableImageFormat.Webp:
                    bool webp = pFormat == ConfigurableImageFormat.Webp;
                    QualityPanel.Visibility = Visibility.Visible;
                    Lossless.Visibility = Visibility.Visible;
                    Lossless.IsChecked = webp ? options.WebpLossless : options.JpegXrLossless;
                    Quality.Value = webp ? options.WebpQuality : options.JpegXrQuality;
                    Quality.IsEnabled = Lossless.IsChecked != true;
                    Lossless.Checked += (_, _) => Quality.IsEnabled = false;
                    Lossless.Unchecked += (_, _) => Quality.IsEnabled = true;
                    break;
                case ConfigurableImageFormat.Png:
                    InterlacePanel.Visibility = Visibility.Visible;
                    Interlace.SelectedIndex = options.PngInterlace switch
                    {
                        PngInterlaceOption.On => 1,
                        PngInterlaceOption.Off => 2,
                        _ => 0
                    };
                    break;
                case ConfigurableImageFormat.Tiff:
                    CompressionPanel.Visibility = Visibility.Visible;
                    Compression.SelectedIndex = options.TiffCompression switch
                    {
                        TiffCompressOption.Lzw => 1,
                        TiffCompressOption.None => 2,
                        _ => 0
                    };
                    break;
            }
        }

        #endregion Constructors

        #region Public Properties

        /// <summary>Obtén els valors introduïts per a la codificació.</summary>
        /// <value>Configuració del format actiu, amb els valors per defecte per als altres formats.</value>
        public ImageSaveOptions Options => format switch
        {
            ConfigurableImageFormat.Jpeg => new ImageSaveOptions(JpegQuality: (int)Quality.Value),
            ConfigurableImageFormat.JpegXr => new ImageSaveOptions(JpegXrLossless: Lossless.IsChecked == true,
                JpegXrQuality: (int)Quality.Value),
            ConfigurableImageFormat.Png => new ImageSaveOptions(PngInterlace: Interlace.SelectedIndex switch
            {
                1 => PngInterlaceOption.On,
                2 => PngInterlaceOption.Off,
                _ => PngInterlaceOption.Default
            }),
            ConfigurableImageFormat.Tiff => new ImageSaveOptions(TiffCompression: Compression.SelectedIndex switch
            {
                1 => TiffCompressOption.Lzw,
                2 => TiffCompressOption.None,
                _ => TiffCompressOption.Zip
            }),
            ConfigurableImageFormat.Webp => new ImageSaveOptions(WebpLossless: Lossless.IsChecked == true,
                WebpQuality: (int)Quality.Value),
            _ => new ImageSaveOptions()
        };

        #endregion Public Properties

        #region Private Methods

        /// <summary>Confirma els canvis i tanca el diàleg d’opcions.</summary>
        /// <param name="sender">Botó que confirma les opcions.</param>
        /// <param name="e">Dades de l’activació del botó.</param>
        private void ApplyClick(object sender, RoutedEventArgs e) => DialogResult = true;

        #endregion Private Methods
    }
}
