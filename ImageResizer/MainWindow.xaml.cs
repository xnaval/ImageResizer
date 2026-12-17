using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

using Microsoft.Win32;

namespace ImageResizer
{
    /// <summary>Coordina les eines d’edició, l’historial de canvis i l’obertura i el desament d’imatges.</summary>
    public partial class MainWindow : Window
    {

        #region Private Constant/Read-Only Fields

        /// <summary>Opcions de relació d’aspecte en l’ordre en què apareixen al selector.</summary>
        private static readonly AspectChoice[] AspectChoices = 
        [
            new("Lliure", 0), new("Original", -1), new("1:1", 1), new("4:5", 4d / 5),
            new("5:4", 5d / 4), new("16:9", 16d / 9), new("9:16", 9d / 16), new("4:3", 4d / 3),
            new("3:4", 3d / 4), new("3:2", 3d / 2), new("2:3", 2d / 3), new("5:7", 5d / 7),
            new("7:5", 7d / 5), new("1:2", 0.5), new("2:1", 2), new("21:9", 21d / 9)
        ];

        private const int MaxDimension = 32767;

        private const long MaxResizePixels = 100_000_000;

        private readonly DispatcherTimer previewTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };

        private readonly Stack<BitmapSource> redo = new();

        private readonly Stack<BitmapSource> undo = new();

        #endregion Private Constant/Read-Only Fields

        #region Private Fields

        private int activeTool;
        private BitmapSource? current;
        private int fileFrames = 1;
        private BitmapSource? original;
        private ImageDetails? originalDetails;
        private string? path;
        private BitmapSource? previewBase;
        private CancellationTokenSource? previewCancellation;
        private bool ready;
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
            CanvasView.ViewChanged += (_, _) => UpdateStatus();
            previewTimer.Tick += RenderPreview;
            ready = true;
            UpdateUi();
        }

        #endregion Constructors

        #region Private Properties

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

        /// <summary>Indica si hi ha un canvi pendent a l’eina activa.</summary>
        /// <value><see langword="true"/> quan el retall, la millora o la mida que s’està editant encara s’ha d’aplicar.</value>
        private bool Pending => activeTool switch
        {
            0 => CropPending,
            1 => !Settings.IsNeutral,
            2 => resizePending,
            _ => false
        };

        /// <summary>Obtén els valors actuals dels controls d’ajust de la imatge.</summary>
        /// <value>Conjunt de valors de lluminositat, contrast, saturació, temperatura i tint.</value>
        private Adjustments Settings => new(Brightness.Value, Contrast.Value, Saturation.Value, Warmth.Value, Tint.Value);

        #endregion Private Properties

        #region Private Static Methods

        /// <summary>Determina si l’excepció es pot tractar com un error d’edició o de fitxer.</summary>
        /// <param name="ex">Excepció que s’ha de comprovar.</param>
        /// <returns><see langword="true"/> si és un error que es pot presentar a l’usuari.</returns>
        private static bool IsOperationError(Exception ex) => ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
                or InvalidOperationException or FileFormatException or OutOfMemoryException or OverflowException or System.Runtime.InteropServices.COMException
                or System.Security.SecurityException;

        #endregion Private Static Methods

        #region Private Methods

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

            CancelPreview();
            if (Settings.IsNeutral)
                CanvasView.SetImage(current, reset: false);
            else
                previewTimer.Start();

            UpdateUi();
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
                Aspects.SelectedIndex = 0;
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
            0 => ApplyCrop(),
            1 => ApplyAdjustments(),
            2 => ApplyResize(),
            _ => true
        });

        /// <summary>Aplica la predefinició de mida seleccionada.</summary>
        private void ApplyPreset()
        {
            if (current is null || SizePresets.SelectedItem is not ComboBoxItem { Tag: string size })
                return;

            string[] pieces = size.Split(',');
            int width = int.Parse(pieces[0]);
            int height = int.Parse(pieces[1]);
            if (KeepAspect.IsChecked == true)
            {
                double scale = Math.Min((double)width / current.PixelWidth, (double)height / current.PixelHeight);
                width = Math.Max(1, (int)Math.Round(current.PixelWidth * scale));
                height = Math.Max(1, (int)Math.Round(current.PixelHeight * scale));
            }

            updating = true;
            PixelWidth.Text = width.ToString();
            PixelHeight.Text = height.ToString();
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
                || width < 1 || height < 1 || width > MaxDimension || height > MaxDimension || (long)width * height > MaxResizePixels)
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
            current = bitmap;
            RefreshImage(resetView);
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

        /// <summary>Gestiona el clic al botó d'explorador.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void ExplorerClick(object sender, RoutedEventArgs e)
        {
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
            OpenFileDialog dialog = new OpenFileDialog { Filter = $"Imatges|{patterns}|Tots els fitxers|*.*", CheckFileExists = true };
            if (dialog.ShowDialog(this) == true)
                OpenPath(dialog.FileName);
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
            LoadDimensions();
            CanvasView.Angle = 0;
            CanvasView.SetImage(current, resetView);
            ResetAspect();
            updating = false;
            UpdateUi();
        }

        /// <summary>Renderitza la previsualització dels ajustos.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private async void RenderPreview(object? sender, EventArgs e)
        {
            previewTimer.Stop();
            if (current is null)
                return;

            BitmapSource full = current;
            Adjustments settings = Settings;
            using CancellationTokenSource cancellation = new CancellationTokenSource();
            previewCancellation = cancellation;
            try
            {
                double factor = Math.Min(1, 1200d / Math.Max(full.PixelWidth, full.PixelHeight));
                BitmapSource source = previewBase ??= factor == 1 ? full : ImageOperations.Resize(full,
                    Math.Max(1, (int)Math.Round(full.PixelWidth * factor)), Math.Max(1, (int)Math.Round(full.PixelHeight * factor)));
                BitmapSource result = await Task.Run(() => ImageOperations.Adjust(source, settings, cancellation.Token), cancellation.Token);
                if (!cancellation.IsCancellationRequested)
                    CanvasView.SetImage(result, reset: false, full.PixelWidth, full.PixelHeight);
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

        /// <summary>Posa a zero els controls d’ajust de llum i de color.</summary>
        private void ResetAdjustmentValues() => Brightness.Value = Contrast.Value = Saturation.Value = Warmth.Value = Tint.Value = 0;

        /// <summary>Restableix l’aspecte del llenç segons l’opció seleccionada.</summary>
        private void ResetAspect()
        {
            if (current is null)
                return;

            double aspect = (Aspects.SelectedItem as AspectChoice)?.Ratio ?? 0;
            CanvasView.SetAspect(aspect < 0 ? (double)current.PixelWidth / current.PixelHeight : aspect);
        }

        /// <summary>Gestiona el clic al botó de restablir.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void ResetClick(object sender, RoutedEventArgs e)
        {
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
            if (asCopy || !canOverwrite)
            {
                SaveFileDialog dialog = new SaveFileDialog
                {
                    Filter = ImageOperations.SaveFilter,
                    DefaultExt = ".png",
                    AddExtension = true,
                    InitialDirectory = Path.GetDirectoryName(path),
                    FileName = Path.GetFileNameWithoutExtension(path) + " - editada",
                    OverwritePrompt = true,
                    Title = fileFrames > 1 ? "Desa el primer fotograma com a imatge" : "Desa la imatge com a"
                };

                if (dialog.ShowDialog(this) != true)
                    return false;

                destination = dialog.FileName;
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
                ImageOperations.Save(current!, destination);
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

        /// <summary>Mostra l'eina seleccionada.</summary>
        private void ShowTool()
        {
            CropPanel.Visibility = activeTool == 0 ? Visibility.Visible : Visibility.Collapsed;
            AdjustPanel.Visibility = activeTool == 1 ? Visibility.Visible : Visibility.Collapsed;
            ResizePanel.Visibility = activeTool == 2 ? Visibility.Visible : Visibility.Collapsed;
            InfoPanel.Visibility = activeTool == 3 ? Visibility.Visible : Visibility.Collapsed;
            CanvasView.CropVisible = current is not null && activeTool == 0;
        }

        /// <summary>Gestiona el canvi d'eina seleccionada.</summary>
        /// <param name="sender">L’objecte que envia l’esdeveniment.</param>
        /// <param name="e">Arguments de l’esdeveniment.</param>
        private void ToolChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!ready || updating || ToolSelector.SelectedIndex < 0 || ToolSelector.SelectedIndex == activeTool)
                return;

            if (!ApplyPending())
            {
                updating = true;
                ToolSelector.SelectedIndex = activeTool;
                updating = false;
                return;
            }

            activeTool = ToolSelector.SelectedIndex;
            ShowTool();
            RefreshImage(resetView: false);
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
                RefreshImage(resetView: true);
            }
        }

        /// <summary>Actualitza la informació de la imatge actual.</summary>
        private void UpdateInfo()
        {
            if (path is null || current is null || originalDetails is null)
                return;

            FileInfo file = new FileInfo(path);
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
        }

        /// <summary>Actualitza l’estat de la interfície segons l’estat actual de la imatge.</summary>
        private void UpdateUi()
        {
            if (!ready)
                return;

            bool loaded = current is not null;
            Tools.IsEnabled = ZoomTools.IsEnabled = loaded;
            EmptyState.Visibility = loaded ? Visibility.Collapsed : Visibility.Visible;
            if (activeTool == 3)
                UpdateInfo();
            UpdateStatus();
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
                path = fullPath;
                originalDetails = details;
                fileFrames = details.Frames;
                original = current = saved = bitmap;
                undo.Clear();
                redo.Clear();
                updating = true;
                ToolSelector.SelectedIndex = activeTool = 0;
                Aspects.SelectedIndex = 0;
                updating = false;
                ShowTool();
                RefreshImage(resetView: true);
            }, "No s’ha pogut obrir la imatge. Comprova que el fitxer sigui vàlid i que el Windows tingui el còdec del format.");
        }

        #endregion Public Methods
    }
}
