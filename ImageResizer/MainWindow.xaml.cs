using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

using Microsoft.Win32;

namespace ImageResizer
{
    /// <summary>Coordina les eines d’edició, l’historial de canvis i l’obertura i el desament d’imatges.</summary>
    public partial class MainWindow : Window
    {

        #region Private Constant/Read-Only Fields

        private const double WebAspect = 16d / 9;
        private const int WebMinimumWidth = 1000;
        private const int WebPreferredWidth = 1600;
        // Tools. Han de tenir el matix ordre que al desplegable definit a MainWindow.xaml.
        private const int CropToolIndex = 0;
        private const int ResizeToolIndex = 1;
        private const int WebToolIndex = 2;
        private const int AdjustToolIndex = 3;
        private const int StyleToolIndex = 4;
        private const int RepairToolIndex = 5;
        private const int InfoToolIndex = 6;

        /// <summary>Opcions de relació d’aspecte en l’ordre en què apareixen al selector.</summary>
        private static readonly AspectChoice[] AspectChoices = 
        [
            new("Lliure", 0), new("Original", -1), new("16:9", 16d / 9), new("9:16", 9d / 16),
            new("1:1", 1), new("4:5", 4d / 5), new("5:4", 5d / 4), new("4:3", 4d / 3),
            new("3:4", 3d / 4), new("3:2", 3d / 2), new("2:3", 2d / 3), new("5:7", 5d / 7),
            new("7:5", 7d / 5), new("1:2", 0.5), new("2:1", 2), new("21:9", 21d / 9)
        ];

        private const int MaxDimension = 32767;

        private const long MaxResizePixels = 100_000_000;

        private readonly DispatcherTimer previewTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };

        private readonly Stack<BitmapSource> redo = new();
        private readonly InpaintingModel[] repairModels = ObjectRemoval.GetAvailableModels();

        /// <summary>Estils disponibles i valors que s’apliquen al 100 % d’intensitat.</summary>
        private static readonly (string Label, Adjustments Settings)[] StylePresets =
        [
            ("Original", default),
            ("Natural", new Adjustments(2, 5, 7, 0, 0)),
            ("Càlid suau", new Adjustments(4, 3, 7, 18, 0)),
            ("Blanc i negre", new Adjustments(0, 8, -100, 0, 0)),
            ("Llum suau", new Adjustments(7, -4, 0, 0, 0, Highlights: -9, Shadows: 18)),
            ("Contrast", new Adjustments(0, 14, 4, 0, 0, Highlights: 4, Shadows: -5)),
            ("Colors vius", new Adjustments(1, 5, 26, 0, 0)),
            ("Fred suau", new Adjustments(2, 2, 3, -18, 0))
        ];

        private readonly Stack<BitmapSource> undo = new();

        #endregion Private Constant/Read-Only Fields

        #region Private Fields

        private int activeTool;
        private SegmentationModel[] backgroundModels = [];
        private BitmapSource? current;
        private int fileFrames = 1;
        private BitmapSource? original;
        private ImageDetails? originalDetails;
        private string? originalPath;
        private (int AspectIndex, Rect Frame, double Angle)? parkedCrop;
        private string? path;
        private BitmapSource? previewBase;
        private CancellationTokenSource? previewCancellation;
        private readonly bool ready;
        private bool resizePending;
        private BitmapSource? saved;
        private bool updating;
        private bool widthWasEdited = true;

        #endregion Private Fields

        #region Private Nested Types

        /// <summary>Representa una opció del selector de relació d’aspecte.</summary>
        /// <param name="Label">Etiqueta que veu l’usuari al selector.</param>
        /// <param name="Ratio">Quocient entre l’amplada i l’alçada. Zero indica un retall lliure i −1 conserva la proporció original.</param>
        private sealed record AspectChoice(string Label, double Ratio)
        {
            #region Public Methods

            /// <summary>Obté l’etiqueta que es mostra al selector de proporcions.</summary>
            /// <returns>Etiqueta visible de l’opció d’aspecte.</returns>
            public override string ToString() => Label;

            #endregion Public Methods

        }

        /// <summary>Exposa la finestra WPF com a propietària del diàleg de color de Windows.</summary>
        private sealed class RepairColorDialogOwner : Forms.IWin32Window
        {
            #region Constructors

            /// <summary>Associa el diàleg a la finestra principal.</summary>
            /// <param name="pHandle">Identificador natiu de la finestra WPF.</param>
            public RepairColorDialogOwner(IntPtr pHandle) => Handle = pHandle;

            #endregion Constructors

            #region Public Properties

            /// <summary>Obtén l’identificador natiu de la finestra propietària.</summary>
            /// <value>Identificador que fa servir el diàleg de Windows.</value>
            public IntPtr Handle { get; }

            #endregion Public Properties
        }

        /// <summary>Representa una opció d’estil a la quadrícula de previsualitzacions.</summary>
        /// <param name="Label">Nom de l’estil que veu l’usuari.</param>
        /// <param name="Thumbnail">Mostra de l’estil aplicada a la imatge actual.</param>
        private sealed record StyleThumbnail(string Label, BitmapSource Thumbnail);

        #endregion Private Nested Types

        #region Constructors

        /// <summary>Inicialitza una nova instància de la finestra principal.</summary>
        public MainWindow()
        {
            InitializeComponent();
            Version version = typeof(MainWindow).Assembly.GetName().Version!;
            ProgramVersion.Text = $"v{version.ToString(3)}";
            Aspects.ItemsSource = AspectChoices;
            Aspects.SelectedIndex = 0;
            SizePresets.SelectedIndex = 0;
            CanvasView.RedactionSelected += CoverArea;
            RepairEraseOption.IsEnabled = repairModels.Length > 0;
            CanvasView.ViewChanged += (_, _) => UpdateStatus();
            previewTimer.Tick += RenderPreview;
            ready = true;
            UpdateUi();
        }

        #endregion Constructors

        #region Private Properties

        /// <summary>Indica si el llenç ha de mostrar la comparació amb l’abans a l’esquerra.</summary>
        /// <value><see langword="true"/> si s’ha activat la comparació a l’eina actual.</value>
        private bool ComparingAdjustments => activeTool == StyleToolIndex
            ? StyleBefore.IsChecked == true
            : activeTool == AdjustToolIndex && AdjustBefore.IsChecked == true;

        /// <summary>Indica si el marc de retall o l’angle de redreçament difereixen de la imatge actual.</summary>
        /// <value><see langword="true"/> quan s’ha carregat una imatge i el retall o l’angle n’alteraria el resultat.</value>
        private bool CropPending
        {
            get
            {
                if (current is null)
                    return false;

                Int32Rect crop = CanvasView.PixelCrop();
                return Angle.Value != 0 || crop.Width != current.PixelWidth || crop.Height != current.PixelHeight;
            }
        }

        /// <summary>Indica si hi ha canvis pendents de desar.</summary>
        /// <value><see langword="true"/> quan la imatge difereix de la desada o té ajustos pendents d’aplicar.</value>
        private bool Dirty => current is not null && (current != saved || Pending);

        /// <summary>Obtén els camps descriptius que es poden conservar a l’exportació.</summary>
        /// <value>Metadades descriptives o <see langword="null"/> quan s’han d’ometre.</value>
        private ImageExportMetadata? MetadataToSave => OmitMetadata.IsChecked == false ? originalDetails?.Metadata : null;

        /// <summary>Indica si hi ha un canvi pendent a l’eina activa.</summary>
        /// <value><see langword="true"/> quan el retall, la millora o la mida que s’està editant encara s’ha d’aplicar.</value>
        private bool Pending => activeTool switch
        {
            CropToolIndex => CropPending,
            AdjustToolIndex => !Settings.IsNeutral,
            ResizeToolIndex => resizePending,
            StyleToolIndex => !Settings.IsNeutral,
            _ => false
        };

        /// <summary>Obtén els valors actuals dels controls d’ajust de la imatge.</summary>
        /// <value>Conjunt de valors de lluminositat, contrast, saturació, temperatura i tint.</value>
        private Adjustments Settings => activeTool == StyleToolIndex
            ? StyleSettings(StyleSelector.SelectedIndex, StyleIntensity.Value / 100)
            : new Adjustments(Brightness.Value, Contrast.Value, Saturation.Value, Warmth.Value, Tint.Value,
                Highlights.Value, Shadows.Value);

        /// <summary>Indica si el format de la còpia per a la web és WebP.</summary>
        /// <value><see langword="true"/> quan l’usuari ha triat WebP.</value>
        private bool WebUsesWebp => WebFormat.SelectedItem == WebFormatWebpOption;

        #endregion Private Properties

        #region Private Static Methods

        /// <summary>Comprova si les dimensions són compatibles amb els límits de redimensionament.</summary>
        /// <param name="width">Amplada de sortida en píxels.</param>
        /// <param name="height">Alçada de sortida en píxels.</param>
        /// <returns><see langword="true"/> si les dimensions i el nombre total de píxels són vàlids.</returns>
        private static bool CanResize(int width, long height) =>
            width > 0 && width <= MaxDimension && height > 0 && height <= MaxDimension && width * height <= MaxResizePixels;

        /// <summary>Determina si l’excepció es pot tractar com un error d’edició o de fitxer.</summary>
        /// <param name="ex">Excepció que s’ha de comprovar.</param>
        /// <returns><see langword="true"/> si és un error que es pot presentar a l’usuari.</returns>
        private static bool IsOperationError(Exception ex) => ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
                or InvalidOperationException or FileFormatException or OutOfMemoryException or OverflowException or System.Runtime.InteropServices.COMException
                or System.Security.SecurityException or System.ComponentModel.Win32Exception or TimeoutException;

        /// <summary>Calcula els ajustos de color i llum d’un estil.</summary>
        /// <param name="style">Índex de l’estil triat.</param>
        /// <param name="strength">Intensitat entre zero i u.</param>
        /// <returns>Ajustos escalats segons la intensitat.</returns>
        private static Adjustments StyleSettings(int style, double strength)
        {
            if (style < 0 || style >= StylePresets.Length)
                return default;

            Adjustments settings = StylePresets[style].Settings;
            return new Adjustments(settings.Brightness * strength, settings.Contrast * strength,
                settings.Saturation * strength, settings.Warmth * strength, settings.Tint * strength,
                settings.Highlights * strength, settings.Shadows * strength);
        }

        /// <summary>Converteix un codi hexadecimal en un color RGB opac.</summary>
        /// <param name="text">Codi de color en format #RRGGBB.</param>
        /// <param name="color">Color opac resultant si el codi és vàlid.</param>
        /// <returns><see langword="true"/> si el codi té un format vàlid.</returns>
        private static bool TryParseRepairColor(string text, out Color color)
        {
            string hex = text.Trim();
            if (hex.Length == 7 && hex[0] == '#' &&
                uint.TryParse(hex.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgb))
            {
                color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
                return true;
            }

            color = default;
            return false;
        }

        #endregion Private Static Methods

        #region Private Methods

        /// <summary>Afegeix un fons 16:9 mantenint tota la imatge a la mida original.</summary>
        /// <param name="sender">Botó que afegeix el fons.</param>
        /// <param name="e">Dades de l’activació del botó.</param>
        private void AddBackgroundClick(object sender, RoutedEventArgs e)
        {
            if (current is not BitmapSource source || !TryReadRepairColor(BackgroundColor, out Color color))
                return;

            long units = Math.Max((source.PixelWidth + 15L) / 16, (source.PixelHeight + 8L) / 9);
            long width = units * 16;
            long height = units * 9;
            if (width > MaxDimension || !CanResize((int)width, height))
            {
                MessageBox.Show(this, "El fons 16:9 superaria el límit de mida. Redimensiona la imatge abans d’afegir-lo.",
                    Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            Run(() => Commit(ImageOperations.AddSolidBackground(source, (int)width, (int)height, color), resetView: true),
                "No s’ha pogut afegir el fons a la imatge.");
        }

        /// <summary>Mostra la imatge a mida real.</summary>
        /// <param name="sender">Control o enllaç d’ordre que origina l’esdeveniment.</param>
        /// <param name="e">Dades de l’activació del botó de mida real.</param>
        private void ActualSizeClick(object sender, RoutedEventArgs e) => CanvasView.ActualSize();

        /// <summary>Gestiona el canvi de valor d’un ajust.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void AdjustmentChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!ready || updating || current is null)
                return;

            QueueAdjustmentPreview();
        }

        /// <summary>Gestiona el canvi d'angle seleccionat.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void AngleChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!ready)
                return;

            AngleLabel.Text = $"{e.NewValue:0.0}°";
            if (!updating)
            {
                CanvasView.Angle = e.NewValue;
                CanvasView.Refresh();
            }
        }

        /// <summary>Gestiona el clic al botó d'aplicar ajustos.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void ApplyAdjustClick(object sender, RoutedEventArgs e) => ApplyAdjustments();

        /// <summary>Aplica els ajustos pendents a la imatge actual.</summary>
        /// <returns><see langword="true"/> si els ajustos s’han aplicat o no n’hi havia de pendents.</returns>
        private bool ApplyAdjustments()
        {
            if (current is null || Settings.IsNeutral)
                return true;

            return Run(() => Commit(ImageOperations.Adjust(current, Settings)), "No s’han pogut aplicar els ajustos.");
        }

        /// <summary>Aplica el retall i el redreçament pendents a la imatge actual.</summary>
        /// <returns><see langword="true"/> si el retall s’ha aplicat o no n’hi havia cap de pendent.</returns>
        private bool ApplyCrop()
        {
            if (current is null || !CropPending)
                return true;

            Int32Rect rect = CanvasView.PixelCrop();
            return Run(() =>
            {
                BitmapSource result = ImageOperations.Crop(current, rect, Angle.Value);
                updating = true;
                Aspects.SelectedIndex = 2; // Per defecte 16:9
                updating = false;
                Commit(result, resetView: true);
            }, "No s’ha pogut aplicar el retall.");
        }

        /// <summary>Gestiona el clic al botó d'aplicar retall.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void ApplyCropClick(object sender, RoutedEventArgs e) => ApplyCrop();

        /// <summary>Aplica el canvi pendent de l’eina activa.</summary>
        /// <returns><see langword="true"/> si el canvi s’ha aplicat o no hi havia cap canvi pendent.</returns>
        private bool ApplyPending() => !Pending || (activeTool switch
        {
            CropToolIndex => ApplyCrop(),
            AdjustToolIndex => ApplyAdjustments(),
            ResizeToolIndex => ApplyResize(),
            StyleToolIndex => ApplyAdjustments(),
            _ => true
        });

        /// <summary>Aplica la mida predefinida i, si es manté la proporció, calcula l’alçada a partir de l’amplada.</summary>
        private void ApplyPreset()
        {
            if (current is null || SizePresets.SelectedItem is not ComboBoxItem { Tag: string size })
                return;

            string[] pieces = size.Split(',');
            updating = true;
            PixelWidth.Text = pieces[0];
            if (KeepAspect.IsChecked == true)
            {
                widthWasEdited = true;
                RecalculateLinkedDimension();
            }
            else
            {
                PixelHeight.Text = pieces[1];
            }

            updating = false;
            CheckResizeDraft();
        }

        /// <summary>Valida i aplica les dimensions introduïdes.</summary>
        /// <returns><see langword="true"/> si el redimensionament s’ha aplicat o no calia fer-lo.</returns>
        private bool ApplyResize()
        {
            if (current is null || !resizePending)
                return true;

            if (!int.TryParse(PixelWidth.Text, out int width) || !int.TryParse(PixelHeight.Text, out int height)
                || !CanResize(width, height))
            {
                MessageBox.Show(this, "Introdueix dimensions enteres entre 1 i 32.767 px, amb un màxim de 100 milions de píxels totals.",
                    Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }

            return Run(() => Commit(ImageOperations.Resize(current, width, height), resetView: true), "No s’ha pogut redimensionar la imatge.");
        }

        /// <summary>Gestiona el clic al botó d'aplicar redimensionament.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void ApplyResizeClick(object sender, RoutedEventArgs e) => ApplyResize();

        /// <summary>Gestiona el canvi d'aspecte seleccionat.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void AspectChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!ready || updating)
                return;

            ResetAspect();
            UpdateUi();
        }

        /// <summary>Calcula i previsualitza una millora automàtica de la llum de la imatge.</summary>
        /// <param name="sender">Botó que sol·licita la millora.</param>
        /// <param name="e">Dades de l’activació del botó.</param>
        private void AutoEnhanceClick(object sender, RoutedEventArgs e)
        {
            if (current is not BitmapSource source)
                return;

            Run(() =>
            {
                Adjustments settings = ImageOperations.AnalyzeEnhancement(source);
                updating = true;
                Brightness.Value = settings.Brightness;
                Contrast.Value = settings.Contrast;
                Highlights.Value = settings.Highlights;
                Shadows.Value = settings.Shadows;
                updating = false;
                QueueAdjustmentPreview();
            }, "No s’ha pogut calcular la millora automàtica.");
        }

        /// <summary>Cancel·la la previsualització pendent.</summary>
        private void CancelPreview()
        {
            previewTimer.Stop();
            previewCancellation?.Cancel();
            previewCancellation = null;
        }

        /// <summary>Actualitza l’indicador de redimensionament pendent a partir dels valors introduïts.</summary>
        private void CheckResizeDraft()
        {
            resizePending = current is not null &&
                (!int.TryParse(PixelWidth.Text, out int width) || !int.TryParse(PixelHeight.Text, out int height)
                 || width != current.PixelWidth || height != current.PixelHeight);
            UpdateUi();
        }

        /// <summary>Gestiona el clic al botó de restaurar ajustos.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void ClearAdjustClick(object sender, RoutedEventArgs e)
        {
            CancelPreview();
            updating = true;
            ResetAdjustmentValues();
            updating = false;
            CanvasView.SetImage(current, reset: false);
            UpdateUi();
        }

        /// <summary>Gestiona el clic al botó de netejar retall.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void ClearCropClick(object sender, RoutedEventArgs e)
        {
            Aspects.SelectedIndex = 0;
            Angle.Value = 0;
            ResetAspect();
            UpdateUi();
        }

        /// <summary>Esborra els canvis pendents sense aplicar-los.</summary>
        private void ClearDrafts()
        {
            updating = true;
            Aspects.SelectedIndex = 0;
            updating = false;
            RefreshImage(resetView: false);
        }

        /// <summary>Aplica els canvis a la imatge actual i desa l’estat per poder desfer.</summary>
        /// <param name="bitmap">La nova imatge a aplicar.</param>
        /// <param name="resetView">Indica si s’ha de restablir la vista després d’aplicar els canvis.</param>
        private void Commit(BitmapSource bitmap, bool resetView = false)
        {
            if (current is null || current == bitmap)
                return;

            undo.Push(current);
            redo.Clear();
            if (bitmap.PixelWidth != current.PixelWidth || bitmap.PixelHeight != current.PixelHeight)
                parkedCrop = null;

            current = bitmap;
            RefreshImage(resetView);
        }

        /// <summary>Activa o desactiva la comparació sense recalcular la previsualització.</summary>
        /// <param name="sender">Casella que activa la comparació.</param>
        /// <param name="e">Dades del canvi d’estat de la casella.</param>
        private void ComparisonChanged(object sender, RoutedEventArgs e)
        {
            if (!ready || updating)
                return;

            BitmapSource? before = Settings.IsNeutral ? current : previewBase ?? current;
            CanvasView.SetComparisonImage(ComparingAdjustments ? before : null);
        }

        /// <summary>Aplica l’efecte dins del contorn seleccionat i registra el canvi a l’historial.</summary>
        /// <param name="selection">Selecció en coordenades de píxels de la imatge.</param>
        private void CoverArea(RepairSelection selection)
        {
            if (activeTool != RepairToolIndex || current is not BitmapSource source)
                return;

            if (RepairEffect.SelectedItem == RepairPixelateOption)
                Run(() => Commit(ImageOperations.ApplyRepairSelection(source, selection,
                    (image, area) => ImageOperations.Pixelate(image, area, (int)PixelateBlockSize.Value))),
                    "No s’ha pogut pixelar la zona seleccionada.");
            else if (RepairEffect.SelectedItem == RepairBlurOption)
                Run(() => Commit(ImageOperations.ApplyRepairSelection(source, selection,
                    (image, area) => ImageOperations.Blur(image, area, (int)BlurRadius.Value))),
                    "No s’ha pogut desenfocar la zona seleccionada.");
            else if (RepairEffect.SelectedItem == RepairEraseOption)
            {
                if (repairModels.Length == 0)
                    return;

                Run(() =>
                {
                    BackgroundWindow dialog = new(source, selection, repairModels) { Owner = this };
                    if (dialog.ShowDialog() == true && dialog.Result is BitmapSource reconstructed)
                        Commit(reconstructed);
                }, "No s’ha pogut reconstruir la zona seleccionada.");
            }
            else if (TryReadRepairColor(CoverColor, out Color color))
                Run(() => Commit(ImageOperations.ApplyRepairSelection(source, selection,
                    (image, area) => ImageOperations.Redact(image, area, color))),
                    "No s’ha pogut tapar la zona seleccionada.");
        }

        /// <summary>Activa o desactiva la selecció de zones al llenç.</summary>
        /// <param name="sender">Casella que habilita l’eina.</param>
        /// <param name="e">Dades del canvi d’estat de la casella.</param>
        private void CoverDataChanged(object sender, RoutedEventArgs e)
        {
            if (!ready || updating || activeTool != RepairToolIndex)
                return;

            CanvasView.RedactionEnabled = CoverData.IsChecked == true;
            CanvasView.Cursor = CanvasView.RedactionEnabled ? Cursors.Cross : Cursors.Arrow;
        }

        /// <summary>Gestiona el canvi de valor d’una dimensió.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void DimensionChanged(object sender, TextChangedEventArgs e)
        {
            if (!ready || updating || current is null)
                return;

            widthWasEdited = sender == PixelWidth;
            updating = true;
            SizePresets.SelectedIndex = 0;
            RecalculateLinkedDimension();
            updating = false;
            CheckResizeDraft();
        }

        /// <summary>Obre la previsualització del fons i registra l’edició un cop confirmada.</summary>
        /// <param name="sender">Botó de l’efecte de fons triat.</param>
        /// <param name="e">Dades del clic.</param>
        private void EditBackgroundClick(object sender, RoutedEventArgs e)
        {
            if (backgroundModels.Length == 0 || current is not BitmapSource source)
                return;

            BackgroundEffect effect = sender == BlurBackgroundButton ? BackgroundEffect.Blur
                : sender == RemoveBackgroundButton ? BackgroundEffect.Transparent : BackgroundEffect.Solid;
            Run(() =>
            {
                BitmapSource input = Settings.IsNeutral ? source : ImageOperations.Adjust(source, Settings);
                BackgroundWindow dialog = new(input, effect, backgroundModels) { Owner = this };
                if (dialog.ShowDialog() == true && dialog.Result is BitmapSource edited)
                    Commit(edited);
            }, "No s’ha pogut editar el fons.");
        }

        /// <summary>Gestiona el clic al botó d'explorador.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void ExplorerClick(object sender, RoutedEventArgs e)
        {
            if (ExplorerIntegration.IsRegisteredByInstaller)
            {
                MessageBox.Show(this, "La instal·lació de Llenç ja registra les imatges a l’Explorador de Windows.",
                    Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            Run(() =>
            {
                bool installed = ExplorerIntegration.IsInstalled;
                string prompt = installed
                    ? "Vols treure del menú contextual del Windows l’opció «Edita amb Llenç»?"
                    : "Vols afegir «Edita amb Llenç» al menú contextual de les imatges? Al Windows 11 trobaràs l’opció a «Mostra més opcions».";
                if (MessageBox.Show(this, prompt, Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;

                ExplorerIntegration.SetInstalled(!installed);
                MessageBox.Show(this, installed ? "S’ha tret l’opció del menú contextual." : "S’ha afegit l’opció al menú contextual.",
                    Title, MessageBoxButton.OK, MessageBoxImage.Information);
            }, "No s’ha pogut configurar el menú contextual del Windows.");
        }

        /// <summary>Encaixa la imatge al llenç.</summary>
        /// <param name="sender">Control o enllaç d’ordre que origina l’esdeveniment.</param>
        /// <param name="e">Dades de l’activació del botó d’encaix.</param>
        private void FitClick(object sender, RoutedEventArgs e) => CanvasView.Fit();

        /// <summary>Calcula l’àrea de la imatge i les dimensions de la còpia per a la web.</summary>
        /// <returns>Rectangle en píxels de la imatge i dimensions resultants.</returns>
        /// <remarks>Conserva l’amplada del retall si és inferior a la preferida i només amplia si l’usuari ho demana.</remarks>
        private (Int32Rect Crop, int Width, long Height) GetWebExportDimensions()
        {
            bool wholeImage = WebWholeImage.IsChecked == true;
            Int32Rect crop = wholeImage
                ? new Int32Rect(0, 0, current!.PixelWidth, current.PixelHeight)
                : CanvasView.PixelCrop();
            int width = Math.Min(crop.Width, WebPreferredWidth);
            if (width < WebMinimumWidth && WebUpscale.IsChecked == true)
                width = WebMinimumWidth;

            double aspect = wholeImage ? (double)crop.Width / crop.Height : WebAspect;
            long height = Math.Max(1L, (long)Math.Round(width / aspect, MidpointRounding.AwayFromZero));
            return (crop, width, height);
        }

        /// <summary>Habilita l’ordre si s’ha carregat una imatge.</summary>
        /// <param name="sender">Control o enllaç d’ordre que origina l’esdeveniment.</param>
        /// <param name="e">Dades de consulta que reben l’estat d’execució de l’ordre.</param>
        private void ImageCanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = current is not null;

        /// <summary>Gestiona el canvi de l'opció de mantenir la proporció.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void KeepAspectChanged(object sender, RoutedEventArgs e)
        {
            if (!ready || updating || current is null)
                return;

            if (SizePresets.SelectedIndex > 0)
                ApplyPreset();
            else
            {
                updating = true;
                RecalculateLinkedDimension();
                updating = false;
                CheckResizeDraft();
            }
        }

        /// <summary>Carrega les dimensions de la imatge actual.</summary>
        private void LoadDimensions()
        {
            PixelWidth.Text = current?.PixelWidth.ToString() ?? "";
            PixelHeight.Text = current?.PixelHeight.ToString() ?? "";
            SizePresets.SelectedIndex = 0;
            widthWasEdited = true;
            resizePending = false;
        }

        /// <summary>Comprova si es pot carregar el model local després d’obrir la finestra.</summary>
        /// <param name="sender">Finestra principal.</param>
        /// <param name="e">Dades de la càrrega.</param>
        private async void MainWindowLoaded(object sender, RoutedEventArgs e)
        {
            Loaded -= MainWindowLoaded;
            backgroundModels = await BackgroundSegmentation.GetAvailableModelsAsync();
            bool available = backgroundModels.Length > 0;
            BackgroundEffectsPanel.IsEnabled = available;
            BackgroundStatus.Text = available
                ? "Model local (CPU) · Detecció automàtica del subjecte principal."
                : "No s’ha pogut carregar el model local. Comprova que el connector de segmentació i el Microsoft Visual C++ Redistributable estiguin disponibles.";
        }

        /// <summary>Comprova si es pot tancar la finestra o obrir una altra imatge.</summary>
        /// <returns><see langword="true"/> si es pot continuar. Retorna <see langword="false"/> si l’usuari cancel·la l’acció o falla el desament.</returns>
        private bool MayLeave()
        {
            if (!Dirty)
                return true;

            MessageBoxResult choice = MessageBox.Show(this, "Vols desar els canvis abans de continuar?",
                Title, MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            return choice == MessageBoxResult.No || (choice == MessageBoxResult.Yes && Save(asCopy: false));
        }

        /// <summary>Gestiona l’esdeveniment de tancament de la finestra.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            e.Cancel = !MayLeave();
            if (!e.Cancel)
                CancelPreview();
        }

        /// <summary>Indica si es pot deixar anar un únic fitxer sobre la finestra.</summary>
        /// <param name="sender">Control o enllaç d’ordre que origina l’esdeveniment.</param>
        /// <param name="e">Dades de l’arrossegament, inclosos els fitxers i l’efecte permès.</param>
        private void OnDragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 }
                ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        /// <summary>Gestiona l’esdeveniment de deixar anar un fitxer sobre la finestra.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void OnDrop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files)
                OpenPath(files[0]);
        }

        /// <summary>Gestiona el clic al botó d’obrir fitxer.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void OpenClick(object sender, RoutedEventArgs e)
        {
            string patterns = string.Join(";", ImageOperations.Extensions.Split(';').Select(extension => "*" + extension));
            OpenFileDialog dialog = new() { Filter = $"Imatges|{patterns}|Tots els fitxers|*.*", CheckFileExists = true };
            if (dialog.ShowDialog(this) == true)
                OpenPath(dialog.FileName);
        }

        /// <summary>Obre el diàleg de Windows amb el color del camp associat al botó.</summary>
        /// <param name="sender">Botó que té associat el camp del color.</param>
        /// <param name="e">Dades de l’activació del botó.</param>
        private void SelectRepairColorClick(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: TextBox input })
                return;

            if (!TryParseRepairColor(input.Text, out Color color))
                color = input == CoverColor ? Colors.Black : Colors.White;

            using Forms.ColorDialog picker = new()
            {
                Color = System.Drawing.Color.FromArgb(color.R, color.G, color.B),
                FullOpen = true
            };
            RepairColorDialogOwner owner = new(new WindowInteropHelper(this).EnsureHandle());
            if (picker.ShowDialog(owner) == Forms.DialogResult.OK)
                input.Text = $"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}";
        }

        /// <summary>Gestiona el clic al botó de captura de color de pantalla.</summary>
        /// <param name="sender">Botó que té associat el camp del color.</param>
        /// <param name="e">Dades de l’activació del botó.</param>
        private async void PickRepairColorClick(object sender, System.Windows.RoutedEventArgs e)
        {
            if (sender is not Button { Tag: TextBox input })
                return;

            ((Button)sender).IsEnabled = false;

            try
            {
                System.Windows.Media.Color? selected = await ScreenColorPicker.PickAsync();
                if (!selected.HasValue)
                    return; // Cancel·lat amb Esc.
                Color color = selected.Value;
                input.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
            }
            catch (System.Exception ex)
            {
                System.Windows.MessageBox.Show(this, ex.Message, "Captura de color", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
            finally
            {
                ((Button)sender).IsEnabled = true;
            }
        }

        /// <summary>Gestiona el canvi de l'opció de predefinició de mida.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void PresetChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ready && !updating)
                ApplyPreset();
        }

        /// <summary>Recalcula la dimensió vinculada segons l'opció de mantenir la proporció.</summary>
        private void RecalculateLinkedDimension()
        {
            if (KeepAspect.IsChecked != true || current is null)
                return;

            TextBox first = widthWasEdited ? PixelWidth : PixelHeight;
            TextBox second = widthWasEdited ? PixelHeight : PixelWidth;
            double factor = widthWasEdited ? (double)current.PixelHeight / current.PixelWidth : (double)current.PixelWidth / current.PixelHeight;
            second.Text = int.TryParse(first.Text, out int value) && value > 0 && value <= MaxDimension
                ? Math.Max(1, (long)Math.Round(value * factor)).ToString()
                : "";
        }

        /// <summary>Mostra la imatge base o programa el processament de la previsualització actual.</summary>
        private void QueueAdjustmentPreview()
        {
            if (current is null)
                return;

            CancelPreview();
            if (Settings.IsNeutral)
                CanvasView.SetImage(current, reset: false, comparison: ComparingAdjustments ? current : null);
            else
                previewTimer.Start();

            UpdateUi();
        }

        /// <summary>Habilita l’ordre de refer si l’historial ho permet i no hi ha cap canvi pendent.</summary>
        /// <param name="sender">Control o enllaç d’ordre que origina l’esdeveniment.</param>
        /// <param name="e">Dades de consulta que reben l’estat de l’ordre de refer.</param>
        private void RedoCanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = redo.Count > 0 && !Pending;

        /// <summary>Gestiona el clic al botó de refer.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void RedoClick(object sender, RoutedEventArgs e)
        {
            if (current is not null && redo.Count > 0)
            {
                undo.Push(current);
                current = redo.Pop();
                parkedCrop = null;
                RefreshImage(resetView: true);
            }
        }

        /// <summary>Actualitza la imatge mostrada al llenç amb l’estat actual.</summary>
        /// <param name="resetView">Indica si s’ha de restablir la vista després d’actualitzar la imatge.</param>
        private void RefreshImage(bool resetView)
        {
            CancelPreview();
            previewBase = null;
            updating = true;
            Angle.Value = 0;
            ResetAdjustmentValues();
            StyleBefore.IsChecked = false;
            StyleSelector.SelectedIndex = 0;
            StyleIntensity.Value = 100;
            LoadDimensions();
            CanvasView.Angle = 0;
            CanvasView.SetImage(current, resetView);
            if (activeTool == CropToolIndex && parkedCrop is { } draft)
            {
                parkedCrop = null;
                Aspects.SelectedIndex = draft.AspectIndex;
                ResetAspect();
                Angle.Value = CanvasView.Angle = draft.Angle;
                CanvasView.RestoreCrop(draft.Frame);
            }
            else
            {
                ResetAspect();
            }

            if (activeTool == StyleToolIndex && current is not null)
                UpdateStyleThumbnails(current);
            updating = false;
            UpdateUi();
        }

        /// <summary>Renderitza la previsualització dels ajustos.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private async void RenderPreview(object? sender, EventArgs e)
        {
            previewTimer.Stop();
            if (current is null || Settings.IsNeutral)
                return;

            BitmapSource full = current;
            Adjustments settings = Settings;
            using CancellationTokenSource cancellation = new();
            previewCancellation = cancellation;
            try
            {
                double factor = Math.Min(1, 1200d / Math.Max(full.PixelWidth, full.PixelHeight));
                BitmapSource source = previewBase ??= factor == 1 ? full : ImageOperations.Resize(full,
                    Math.Max(1, (int)Math.Round(full.PixelWidth * factor)), Math.Max(1, (int)Math.Round(full.PixelHeight * factor)));
                BitmapSource result = await Task.Run(() => ImageOperations.Adjust(source, settings, cancellation.Token), cancellation.Token);
                if (!cancellation.IsCancellationRequested)
                    CanvasView.SetImage(result, reset: false, full.PixelWidth, full.PixelHeight, ComparingAdjustments ? source : null);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (IsOperationError(ex))
            {
                StatusLine.Text = "No s’ha pogut actualitzar la previsualització.";
            }
            finally
            {
                if (previewCancellation == cancellation)
                    previewCancellation = null;
            }
        }

        /// <summary>Actualitza la mostra de color i el rectangle de la previsualització.</summary>
        /// <param name="sender">Camp de color que s’ha editat.</param>
        /// <param name="e">Dades del canvi de text.</param>
        private void RepairColorChanged(object sender, TextChangedEventArgs e)
        {
            if (!ready || sender is not TextBox input || !TryParseRepairColor(input.Text, out Color color))
                return;

            SolidColorBrush brush = new(color);
            if (input == CoverColor)
            {
                CoverColorSample.Background = brush;
                if (RepairEffect.SelectedIndex == 0)
                {
                    CanvasView.RedactionColor = color;
                    CanvasView.InvalidateVisual();
                }
            }
            else
            {
                BackgroundColorSample.Background = brush;
            }
        }

        /// <summary>Mostra els controls de l’efecte triat per a la zona.</summary>
        /// <param name="sender">Selector de l’efecte de reparació.</param>
        /// <param name="e">Dades del canvi de selecció.</param>
        private void RepairEffectChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!ready)
                return;

            bool pixelate = RepairEffect.SelectedItem == RepairPixelateOption;
            bool blur = RepairEffect.SelectedItem == RepairBlurOption;
            bool erase = RepairEffect.SelectedItem == RepairEraseOption;
            bool solid = !pixelate && !blur && !erase;
            RepairColorControls.Visibility = solid ? Visibility.Visible : Visibility.Collapsed;
            RepairPixelateControls.Visibility = pixelate ? Visibility.Visible : Visibility.Collapsed;
            RepairBlurControls.Visibility = blur ? Visibility.Visible : Visibility.Collapsed;
            RepairObscureHint.Visibility = pixelate || blur ? Visibility.Visible : Visibility.Collapsed;
            RepairEraseHint.Visibility = erase ? Visibility.Visible : Visibility.Collapsed;
            CanvasView.RedactionColor = solid && CoverColorSample.Background is SolidColorBrush brush ? brush.Color : null;
            CanvasView.InvalidateVisual();
        }

        /// <summary>Configura la forma que l’eina Repara mostra en arrossegar sobre la imatge.</summary>
        /// <param name="sender">Selector de la forma.</param>
        /// <param name="e">Dades del canvi de selecció.</param>
        private void RepairShapeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!ready)
                return;

            CanvasView.RedactionShape = RepairShapeSelector.SelectedItem == RepairEllipseOption ? RepairShape.Ellipse
                : RepairShapeSelector.SelectedItem == RepairFreehandOption ? RepairShape.Freehand
                : RepairShape.Rectangle;
        }

        /// <summary>Posa a zero els controls d’ajust de llum i de color.</summary>
        private void ResetAdjustmentValues()
        {
            Brightness.Value = Contrast.Value = Saturation.Value = Warmth.Value = Tint.Value = Highlights.Value = Shadows.Value = 0;
            AdjustBefore.IsChecked = false;
        }

        /// <summary>Restableix l’aspecte del llenç segons l’opció seleccionada.</summary>
        private void ResetAspect()
        {
            if (current is null)
                return;

            double aspect = activeTool == WebToolIndex
                ? (WebWholeImage.IsChecked == true ? 0 : WebAspect)
                : (Aspects.SelectedItem as AspectChoice)?.Ratio ?? 0;
            CanvasView.SetAspect(aspect < 0 ? (double)current.PixelWidth / current.PixelHeight : aspect);
        }

        /// <summary>Gestiona el clic al botó de restablir.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void ResetClick(object sender, RoutedEventArgs e)
        {
            parkedCrop = null;
            ClearDrafts();
            if (original is not null)
                Commit(original, resetView: true);
        }

        /// <summary>Executa una acció i mostra un missatge si es produeix un error conegut.</summary>
        /// <param name="action">Acció que s’ha d’executar.</param>
        /// <param name="error">Text introductori del missatge si falla l’acció.</param>
        /// <returns><see langword="true"/> si l’acció s’ha completat.</returns>
        private bool Run(Action action, string error)
        {
            try
            {
                action();
                return true;
            }
            catch (Exception ex) when (IsOperationError(ex))
            {
                MessageBox.Show(this, $"{error}\n\n{ex.Message}", Title, MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        /// <summary>Desa la imatge actual i, si cal, demana a l’usuari una destinació.</summary>
        /// <param name="asCopy">Indica si s’ha de demanar un fitxer de destinació encara que es pugui substituir l’actual.</param>
        /// <returns><see langword="true"/> si la imatge s’ha desat correctament.</returns>
        private bool Save(bool asCopy)
        {
            if (current is null || path is null)
                return false;

            bool canOverwrite = fileFrames == 1 && ImageOperations.CanEncode(path);
            string destination = path;
            ImageSaveOptions? options = null;
            if (asCopy || !canOverwrite)
            {
                (string Path, ImageSaveOptions? Options)? selection = null;
                string title = fileFrames > 1 ? "Desa el primer fotograma com a imatge" : "Desa la imatge com a";
                if (!Run(() => selection = ImageSaveDialog.Show(this, path, title), "No s’ha pogut obrir el diàleg de desament.")
                    || !selection.HasValue)
                    return false;

                (destination, options) = selection.Value;
                if (!canOverwrite && string.Equals(Path.GetFullPath(destination), path, StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show(this, "Tria un fitxer diferent per conservar el fitxer original.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
                    return false;
                }

                if (fileFrames > 1 && MessageBox.Show(this,
                        "La còpia contindrà el primer fotograma o pàgina de la imatge. Vols continuar?",
                        Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return false;
            }
            else if (MessageBox.Show(this, $"Vols substituir «{Path.GetFileName(path)}» per la imatge editada?",
                         Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return false;
            }

            if (!ApplyPending())
                return false;

            return Run(() =>
            {
                ImageOperations.Save(current!, destination, options, MetadataToSave);
                path = destination;
                saved = current;
                fileFrames = 1;
                UpdateUi();
            }, "No s’ha pogut desar la imatge.");
        }

        /// <summary>Gestiona el clic al botó de desar com a.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void SaveAsClick(object sender, RoutedEventArgs e) => Save(asCopy: true);

        /// <summary>Habilita l’ordre de desar quan hi ha una imatge amb canvis pendents.</summary>
        /// <param name="sender">Control o enllaç d’ordre que origina l’esdeveniment.</param>
        /// <param name="e">Dades de consulta que reben l’estat de l’ordre de desar.</param>
        private void SaveCanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = current is not null && Dirty;

        /// <summary>Gestiona el clic al botó de desar.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void SaveClick(object sender, RoutedEventArgs e) => Save(asCopy: false);

        /// <summary>Retalla i redimensiona la còpia per a la web, i la desa a la destinació escollida.</summary>
        /// <param name="destination">Camí de la còpia per a la web.</param>
        /// <param name="options">Opcions del codificador o <see langword="null"/> per usar els valors per defecte.</param>
        private void SaveWebCopy(string destination, ImageSaveOptions? options)
        {
            string fullPath = Path.GetFullPath(destination);
            if (string.Equals(fullPath, path, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(fullPath, originalPath, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Tria un nom o una carpeta diferent per conservar la imatge original.");

            string extension = Path.GetExtension(fullPath).ToLowerInvariant();
            if (WebUsesWebp ? extension != ".webp" : extension is not (".jpg" or ".jpeg" or ".jpe" or ".jfif"))
                throw new NotSupportedException(WebUsesWebp
                    ? "Tria un fitxer amb extensió .webp."
                    : "Tria un fitxer amb extensió .jpg o .jpeg.");

            (Int32Rect crop, int width, long height) = GetWebExportDimensions();
            if (!CanResize(width, height))
                throw new NotSupportedException("Les dimensions de la còpia superen el límit d’edició.");

            BitmapSource selected = ImageOperations.Crop(current!, crop, 0);
            ImageOperations.Save(ImageOperations.Resize(selected, width, (int)height), fullPath, options, MetadataToSave);

            WebExportStatus.Text = $"Còpia desada · {Path.GetFileName(fullPath)}";
            WebExportStatus.ToolTip = fullPath;
            WebExportStatus.Visibility = Visibility.Visible;
        }

        /// <summary>Mostra l'eina seleccionada.</summary>
        private void ShowTool()
        {
            CropPanel.Visibility = activeTool == CropToolIndex ? Visibility.Visible : Visibility.Collapsed;
            ResizePanel.Visibility = activeTool == ResizeToolIndex ? Visibility.Visible : Visibility.Collapsed;
            WebPanel.Visibility = activeTool == WebToolIndex ? Visibility.Visible : Visibility.Collapsed;
            if (activeTool == WebToolIndex)
                WebFormatWebpOption.IsEnabled = ImageOperations.CanEncode(".webp");
            AdjustPanel.Visibility = activeTool == AdjustToolIndex ? Visibility.Visible : Visibility.Collapsed;
            StylePanel.Visibility = activeTool == StyleToolIndex ? Visibility.Visible : Visibility.Collapsed;
            RepairPanel.Visibility = activeTool == RepairToolIndex ? Visibility.Visible : Visibility.Collapsed;
            InfoPanel.Visibility = activeTool == InfoToolIndex ? Visibility.Visible : Visibility.Collapsed;
            CanvasView.RedactionEnabled = activeTool == RepairToolIndex && CoverData.IsChecked == true;
            CanvasView.CropVisible = current is not null &&
                (activeTool == CropToolIndex || (activeTool == WebToolIndex && WebWholeImage.IsChecked != true));
        }

        /// <summary>Actualitza la previsualització quan es tria un altre estil.</summary>
        /// <param name="sender">Llista on es tria l’estil.</param>
        /// <param name="e">Dades del canvi de selecció.</param>
        private void StyleSelectionChanged(object sender, RoutedEventArgs e)
        {
            if (ready && !updating)
                QueueAdjustmentPreview();
        }

        /// <summary>Gestiona el canvi d'eina seleccionada.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void ToolChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!ready || updating || ToolSelector.SelectedIndex < 0 || ToolSelector.SelectedIndex == activeTool)
                return;

            if (activeTool == CropToolIndex)
            {
                parkedCrop = CropPending ? (Aspects.SelectedIndex, CanvasView.Crop, Angle.Value) : null;
            }
            else if (!ApplyPending())
            {
                updating = true;
                ToolSelector.SelectedIndex = activeTool;
                updating = false;
                return;
            }

            bool webChanged = activeTool == WebToolIndex || ToolSelector.SelectedIndex == WebToolIndex;
            if (ToolSelector.SelectedIndex == WebToolIndex)
            {
                WebWholeImage.IsChecked = false;
                WebUpscale.IsChecked = false;
                WebExportStatus.Visibility = Visibility.Collapsed;
            }

            activeTool = ToolSelector.SelectedIndex;
            ShowTool();
            RefreshImage(resetView: webChanged);
        }

        /// <summary>Gestiona el clic als botons de transformació.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void TransformClick(object sender, RoutedEventArgs e)
        {
            if (current is null || sender is not Button { Tag: string action })
                return;

            Run(() =>
            {
                BitmapSource transformed = ImageOperations.Transform(current, action);
                Rect crop = CanvasView.Crop;
                double width = current.PixelWidth;
                double height = current.PixelHeight;
                double angle = Angle.Value;
                bool flip = action is "horizontal" or "vertical";
                Rect moved = action switch
                {
                    "left" => new Rect(crop.Top, width - crop.Right, crop.Height, crop.Width),
                    "right" => new Rect(height - crop.Bottom, crop.Left, crop.Height, crop.Width),
                    "horizontal" => new Rect(width - crop.Right, crop.Top, crop.Width, crop.Height),
                    _ => new Rect(crop.Left, height - crop.Bottom, crop.Width, crop.Height)
                };

                if (!flip && Aspects.SelectedItem is AspectChoice { Ratio: > 0 } previous)
                {
                    updating = true;
                    Aspects.SelectedItem = AspectChoices.FirstOrDefault(choice => Math.Abs(choice.Ratio * previous.Ratio - 1) < 0.00001)
                        ?? AspectChoices[0];
                    updating = false;
                }

                Commit(transformed, resetView: !flip);
                CanvasView.RestoreCrop(moved);
                Angle.Value = flip ? -angle : angle;
                UpdateUi();
            }, "No s’ha pogut girar la imatge.");
        }

        /// <summary>Llegeix el color i avisa l’usuari si el codi hexadecimal és invàlid.</summary>
        /// <param name="input">Camp que conté el color.</param>
        /// <param name="color">Color opac resultant si el camp és vàlid.</param>
        /// <returns><see langword="true"/> si és possible aplicar el color.</returns>
        private bool TryReadRepairColor(TextBox input, out Color color)
        {
            if (TryParseRepairColor(input.Text, out color))
                return true;

            MessageBox.Show(this, "Introdueix un color en format #RRGGBB, com ara #FFFFFF.", Title,
                MessageBoxButton.OK, MessageBoxImage.Information);
            input.Focus();
            return false;
        }

        /// <summary>Habilita l’ordre de desfer quan hi ha un canvi pendent o una versió anterior a l’historial.</summary>
        /// <param name="sender">Control o enllaç d’ordre que origina l’esdeveniment.</param>
        /// <param name="e">Dades de consulta que reben l’estat de l’ordre de desfer.</param>
        private void UndoCanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = undo.Count > 0 || (ready && Pending);

        /// <summary>Gestiona el clic al botó de desfer.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void UndoClick(object sender, RoutedEventArgs e)
        {
            if (Pending)
            {
                ClearDrafts();
                return;
            }

            if (current is not null && undo.Count > 0)
            {
                redo.Push(current);
                current = undo.Pop();
                parkedCrop = null;
                RefreshImage(resetView: true);
            }
        }

        /// <summary>Actualitza la informació de la imatge actual.</summary>
        private void UpdateInfo()
        {
            if (path is null || current is null || originalDetails is null)
                return;

            FileInfo file = new(path);
            string properties;
            try
            {
                properties = file.Exists
                    ? $"Mida del fitxer  {file.Length:N0} bytes\nCreació  {file.CreationTime:G}\nModificació  {file.LastWriteTime:G}"
                    : "El fitxer ja no és a la ubicació indicada.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                properties = "Les propietats del fitxer no estan disponibles.";
            }

            ImageDetails source = originalDetails;
            ImageInfo.Text = $"""
            {Path.GetFileName(path)}
            {path}

            {properties}

            Imatge al llenç
            {current.PixelWidth} × {current.PixelHeight} px
            {current.Format} · {current.Format.BitsPerPixel} bits per píxel
            {current.DpiX:0.##} × {current.DpiY:0.##} ppp

            Fitxer en obrir
            {source.Format}
            {source.Width} × {source.Height} px · {source.PixelFormat}
            {source.DpiX:0.##} × {source.DpiY:0.##} ppp
            Fotogrames o pàgines  {source.Frames}
            Data de captura  {source.Taken ?? "—"}
            Perfil de color incrustat  {(source.HasColorProfile ? "Sí" : "—")}
            """;
        }

        /// <summary>Mostra el resum de publicació i l’avís de resolució, si cal.</summary>
        private void UpdateWebPreview()
        {
            (Int32Rect crop, int width, long height) = GetWebExportDimensions();
            bool wholeImage = WebWholeImage.IsChecked == true;
            bool canExport = CanResize(width, height);

            string format = WebUsesWebp ? "WebP" : "JPEG";
            WebSummary.Text = $"{format} · {width:N0} × {height:N0} px" + (wholeImage ? "" : " · 16:9");
            WebUpscale.Visibility = crop.Width < WebMinimumWidth ? Visibility.Visible : Visibility.Collapsed;
            WebExportButton.IsEnabled = canExport;
            WebOmitMetadata.IsEnabled = !WebUsesWebp;

            string notice = "";
            if (!canExport)
                notice = "La mida de sortida supera el límit d’edició. Ajusta el retall o desactiva l’ampliació.";
            else if (crop.Width < WebMinimumWidth)
                notice = width > crop.Width
                    ? $"La selecció té {crop.Width:N0} px d’amplada. S’ampliarà a {WebMinimumWidth:N0} px."
                    : $"La selecció té {crop.Width:N0} px d’amplada i queda per sota del mínim de {WebMinimumWidth:N0} px.";

            if (wholeImage && Math.Abs(crop.Width - crop.Height * WebAspect) > 0.5)
                notice += (notice.Length == 0 ? "" : "\n") + "La imatge sencera conserva la proporció original.";

            if (fileFrames > 1)
                notice += (notice.Length == 0 ? "" : "\n") + "La còpia contindrà el primer fotograma o pàgina.";

            WebNotice.Text = notice;
            WebNotice.Visibility = notice.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>Actualitza la línia d’estat amb informació sobre la imatge actual.</summary>
        private void UpdateStatus()
        {
            if (!ready)
                return;

            CommandManager.InvalidateRequerySuggested();
            ResetButton.IsEnabled = current is not null && (original != current || Pending);
            FileTitle.Text = path is null ? "" : Path.GetFileName(path) + (Dirty ? "  •" : "");
            FileTitle.ToolTip = path;
            ZoomLabel.Text = $"{CanvasView.Zoom:P0}";
            if (current is null)
            {
                StatusLine.Text = "Cap imatge oberta";
                return;
            }

            string selection = CanvasView.CropVisible ? $"   ·   Retall {CanvasView.PixelCrop().Width} × {CanvasView.PixelCrop().Height} px" : "";
            string frames = fileFrames > 1 ? $"   ·   Primer fotograma de {fileFrames}" : "";
            StatusLine.Text = $"{Path.GetExtension(path)?.TrimStart('.').ToUpperInvariant()}   ·   {current.PixelWidth} × {current.PixelHeight} px{selection}{frames}";
            if (activeTool == WebToolIndex && !updating)
                UpdateWebPreview();
        }

        /// <summary>Mostra cada estil amb una miniatura generada a partir de la imatge actual.</summary>
        /// <param name="source">Imatge usada per generar les miniatures.</param>
        private void UpdateStyleThumbnails(BitmapSource source)
        {
            Run(() =>
            {
                double factor = Math.Min(1, 150d / Math.Max(source.PixelWidth, source.PixelHeight));
                BitmapSource sample = ImageOperations.Resize(source, Math.Max(1, (int)Math.Round(source.PixelWidth * factor)),
                    Math.Max(1, (int)Math.Round(source.PixelHeight * factor)));
                StyleThumbnail[] thumbnails = new StyleThumbnail[StylePresets.Length];
                for (int i = 0; i < thumbnails.Length; i++)
                    thumbnails[i] = new StyleThumbnail(StylePresets[i].Label,
                        ImageOperations.Adjust(sample, StylePresets[i].Settings));

                StyleSelector.ItemsSource = thumbnails;
                StyleSelector.SelectedIndex = 0;
            }, "No s’han pogut preparar les miniatures dels estils.");
        }

        /// <summary>Actualitza l’estat de la interfície segons l’estat actual de la imatge.</summary>
        private void UpdateUi()
        {
            if (!ready)
                return;

            bool loaded = current is not null;
            Tools.IsEnabled = ZoomTools.IsEnabled = loaded;
            EmptyState.Visibility = loaded ? Visibility.Collapsed : Visibility.Visible;
            if (activeTool == InfoToolIndex)
                UpdateInfo();
            UpdateStatus();
        }

        /// <summary>Exporta l’enquadrament web en el format triat a una destinació separada.</summary>
        /// <param name="sender">Botó que inicia l’exportació.</param>
        /// <param name="e">Dades de l’activació del botó.</param>
        private void WebExportClick(object sender, RoutedEventArgs e)
        {
            if (current is null || path is not string sourcePath)
                return;

            (string Path, ImageSaveOptions? Options)? selection = null;
            string suggestedName = Path.GetFileNameWithoutExtension(sourcePath) + "-web";
            string filter = WebUsesWebp ? "WebP (*.webp)|*.webp" : "JPEG (*.jpg)|*.jpg";
            if (!Run(() => selection = ImageSaveDialog.Show(this, sourcePath, "Desa una còpia per a la web",
                    suggestedName, filter), "No s’ha pogut obrir el diàleg de desament.")
                || !selection.HasValue)
                return;

            (string destination, ImageSaveOptions? options) = selection.Value;
            Run(() => SaveWebCopy(destination, options), "No s’ha pogut desar la còpia per a la web.");
        }

        /// <summary>Actualitza el resum de publicació amb el nou format de sortida.</summary>
        /// <param name="sender">Selector del format de publicació.</param>
        /// <param name="e">Dades del canvi de selecció.</param>
        private void WebFormatChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ready && activeTool == WebToolIndex && current is not null)
                UpdateWebPreview();
        }

        /// <summary>Actualitza la mida de sortida segons si es permet ampliar una selecció petita.</summary>
        /// <param name="sender">Casella que controla l’ampliació.</param>
        /// <param name="e">Dades del canvi d’estat de la casella.</param>
        private void WebUpscaleChanged(object sender, RoutedEventArgs e)
        {
            if (ready && activeTool == WebToolIndex && current is not null)
                UpdateWebPreview();
        }

        /// <summary>Canvia entre el retall 16:9 i la imatge sencera.</summary>
        /// <param name="sender">Casella que permet conservar tota la imatge.</param>
        /// <param name="e">Dades del canvi d’estat de la casella.</param>
        private void WebWholeImageChanged(object sender, RoutedEventArgs e)
        {
            if (!ready || activeTool != WebToolIndex || current is null)
                return;

            ShowTool();
            ResetAspect();
            if (WebWholeImage.IsChecked == true)
                CanvasView.Fit();
        }

        /// <summary>Augmenta el zoom al voltant del centre del llenç.</summary>
        /// <param name="sender">Control o enllaç d’ordre que origina l’esdeveniment.</param>
        /// <param name="e">Dades de l’activació del botó d’apropar.</param>
        private void ZoomInClick(object sender, RoutedEventArgs e) => CanvasView.ZoomBy(1.2);

        /// <summary>Redueix el zoom al voltant del centre del llenç.</summary>
        /// <param name="sender">Control o enllaç d’ordre que origina l’esdeveniment.</param>
        /// <param name="e">Dades de l’activació del botó d’allunyar.</param>
        private void ZoomOutClick(object sender, RoutedEventArgs e) => CanvasView.ZoomBy(1 / 1.2);

        #endregion Private Methods

        #region Public Methods

        /// <summary>Obre una imatge des del camí especificat.</summary>
        /// <param name="file">El camí del fitxer a obrir.</param>
        public void OpenPath(string file)
        {
            if (!MayLeave())
                return;

            Run(() =>
            {
                string fullPath = Path.GetFullPath(file);
                (BitmapSource bitmap, ImageDetails details) = ImageOperations.Load(fullPath);
                originalPath = path = fullPath;
                parkedCrop = null;
                originalDetails = details;
                fileFrames = details.Frames;
                original = current = saved = bitmap;
                undo.Clear();
                redo.Clear();
                updating = true;
                ToolSelector.SelectedIndex = activeTool = CropToolIndex;
                Aspects.SelectedIndex = 0;
                SizePresets.SelectedIndex = 0;
                CoverData.IsChecked = false;
                updating = false;
                ShowTool();
                RefreshImage(resetView: true);
            }, "No s’ha pogut obrir la imatge. Comprova que el fitxer sigui vàlid i que el Windows tingui el còdec del format.");
        }

        #endregion Public Methods
    }
}
