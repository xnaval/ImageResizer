using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace ImageResizer
{
    /// <summary>Permet revisar un tractament del fons o una reconstrucció abans d’aplicar-lo.</summary>
    internal partial class BackgroundWindow : Window, Forms.IWin32Window
    {
        #region Private Constant/Read-Only Fields

        private readonly BackgroundEffect effect;
        private readonly CancellationTokenSource lifetime = new();
        private readonly Dictionary<SegmentationModel, BackgroundMask> masks = new();
        private readonly RepairSelection? repairSelection;
        private readonly BitmapSource source;

        #endregion Private Constant/Read-Only Fields

        #region Private Fields

        private bool busy;
        private bool closed;
        private Color color = Colors.White;
        private bool started;

        #endregion Private Fields

        #region Constructors

        /// <summary>Prepara el diàleg i mostra la imatge original.</summary>
        /// <param name="pSource">Imatge que s’ha d’editar.</param>
        /// <param name="pEffect">Tractament triat per al fons.</param>
        /// <param name="pModels">Models locals disponibles, ordenats amb el predeterminat al davant.</param>
        public BackgroundWindow(BitmapSource pSource, BackgroundEffect pEffect, SegmentationModel[] pModels)
            : this(pSource, pEffect switch
            {
                BackgroundEffect.Blur => "Desenfoca el fons",
                BackgroundEffect.Transparent => "Fes transparent el fons",
                _ => "Pinta el fons"
            }, pEffect == BackgroundEffect.Solid, pModels)
        {
            effect = pEffect;
        }

        /// <summary>Prepara la previsualització de l’eliminació d’un objecte.</summary>
        /// <param name="pSource">Imatge que s’ha d’editar.</param>
        /// <param name="pSelection">Zona que s’ha de reconstruir.</param>
        /// <param name="pModels">Models locals de reconstrucció disponibles.</param>
        public BackgroundWindow(BitmapSource pSource, RepairSelection pSelection, InpaintingModel[] pModels)
            : this(pSource, "Elimina l’objecte", false, pModels)
        {
            repairSelection = pSelection;
        }

        /// <summary>Configura els controls comuns de la previsualització.</summary>
        /// <param name="pSource">Imatge original.</param>
        /// <param name="pTitle">Títol del diàleg.</param>
        /// <param name="pShowColor">Indica si cal mostrar el selector de color.</param>
        /// <param name="pModels">Models que es poden triar.</param>
        private BackgroundWindow(BitmapSource pSource, string pTitle, bool pShowColor, Array pModels)
        {
            source = pSource;
            InitializeComponent();
            Title = pTitle;
            ColorButton.Visibility = pShowColor ? Visibility.Visible : Visibility.Collapsed;
            Photo.Width = source.PixelWidth;
            Photo.Height = source.PixelHeight;
            Photo.Source = source;
            ModelPicker.ItemsSource = pModels;
            ModelPicker.SelectedIndex = 0;
            ModelPicker.IsEnabled = pModels.Length > 1;
        }

        #endregion Constructors

        #region Public Properties

        /// <summary>Obté el mànec del diàleg per obrir el selector de color de Windows.</summary>
        /// <value>Identificador natiu de la finestra.</value>
        public IntPtr Handle => new WindowInteropHelper(this).Handle;

        /// <summary>Obté la imatge que s’ha previsualitzat.</summary>
        /// <value>Imatge editada o <see langword="null"/> si encara no hi ha una previsualització.</value>
        public BitmapSource? Result { get; private set; }

        #endregion Public Properties

        #region Private Methods

        /// <summary>Accepta la previsualització actual i tanca el diàleg.</summary>
        /// <param name="sender">Botó d’aplicar.</param>
        /// <param name="e">Dades del clic.</param>
        private void ApplyClick(object sender, RoutedEventArgs e)
        {
            if (Result is not null && !busy)
                DialogResult = true;
        }

        /// <summary>Demana un color i torna a calcular la previsualització si ja hi ha màscara.</summary>
        /// <param name="sender">Botó que obre el selector de color.</param>
        /// <param name="e">Dades del clic.</param>
        private async void ColorClick(object sender, RoutedEventArgs e)
        {
            using Forms.ColorDialog picker = new()
            {
                Color = System.Drawing.Color.FromArgb(color.R, color.G, color.B),
                FullOpen = true
            };
            if (picker.ShowDialog(this) != Forms.DialogResult.OK)
                return;

            color = Color.FromRgb(picker.Color.R, picker.Color.G, picker.Color.B);
            await RenderAsync();
        }

        /// <summary>Actualitza la previsualització amb el model seleccionat.</summary>
        /// <param name="sender">Selector del model.</param>
        /// <param name="e">Dades del canvi de selecció.</param>
        private async void ModelChanged(object sender, SelectionChangedEventArgs e)
        {
            if (started && !busy)
                await RenderAsync();
        }

        /// <summary>Alterna la vista entre la foto original i el resultat.</summary>
        /// <param name="sender">Botó de comparació.</param>
        /// <param name="e">Dades del clic.</param>
        private void OriginalClick(object sender, RoutedEventArgs e)
        {
            bool showOriginal = Photo.Source != source;
            Photo.Source = showOriginal ? source : Result;
            OriginalButton.Content = showOriginal ? "Mostra el resultat" : "Mostra l’original";
        }

        /// <summary>Executa el model triat i mostra el resultat de l’efecte.</summary>
        /// <returns>Tasca que acaba quan s’ha actualitzat la previsualització.</returns>
        private async Task RenderAsync()
        {
            busy = true;
            ApplyButton.IsEnabled = OriginalButton.IsEnabled = ColorButton.IsEnabled = ModelPicker.IsEnabled = false;
            Result = null;
            Photo.Source = source;
            Photo.Cursor = Cursors.Wait;
            try
            {
                BitmapSource edited;
                if (repairSelection is not null && ModelPicker.SelectedItem is InpaintingModel inpainter)
                {
                    Status.Text = $"Reconstruint la zona amb {inpainter.Label}…";
                    edited = await ObjectRemoval.ApplyAsync(source, repairSelection, inpainter, lifetime.Token);
                }
                else if (ModelPicker.SelectedItem is SegmentationModel segmenter)
                {
                    edited = await RenderBackgroundAsync(segmenter);
                }
                else
                {
                    return;
                }

                if (closed)
                    return;

                Photo.Source = Result = edited;
                OriginalButton.Content = "Mostra l’original";
                Status.Text = "Revisa el resultat abans d’aplicar-lo.";
                if (repairSelection is null && effect == BackgroundEffect.Transparent)
                    Status.Text += " Desa en PNG per conservar la transparència.";
            }
            catch (OperationCanceledException) when (closed)
            {
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or ArgumentException or
                System.ComponentModel.Win32Exception or TimeoutException or NotSupportedException or OutOfMemoryException or OverflowException)
            {
                if (!closed)
                    Status.Text = error.Message;
            }
            finally
            {
                busy = false;
                if (!closed)
                {
                    ApplyButton.IsEnabled = OriginalButton.IsEnabled = Result is not null;
                    ColorButton.IsEnabled = true;
                    ModelPicker.IsEnabled = ModelPicker.Items.Count > 1;
                    Photo.Cursor = Cursors.Arrow;
                }
                else
                {
                    lifetime.Dispose();
                }
            }
        }

        /// <summary>Detecta el subjecte si cal i composa l’efecte de fons.</summary>
        /// <param name="model">Model que produeix la màscara de segmentació.</param>
        /// <returns>Imatge amb l’efecte de fons aplicat.</returns>
        private async Task<BitmapSource> RenderBackgroundAsync(SegmentationModel model)
        {
            bool cached = masks.TryGetValue(model, out BackgroundMask? mask);
            Status.Text = cached ? "Actualitzant el fons…" : $"Detectant el subjecte amb {model.Label}…";
            BackgroundMask selection = mask ?? await BackgroundSegmentation.ExtractAsync(source, model, lifetime.Token);
            lifetime.Token.ThrowIfCancellationRequested();
            masks[model] = selection;
            Color chosen = color;
            return await Task.Run(() => BackgroundEffects.Apply(source, selection, effect, chosen), lifetime.Token);
        }

        #endregion Private Methods

        #region Protected Methods

        /// <summary>Evita actualitzacions de la interfície quan ja s’ha tancat el diàleg.</summary>
        /// <param name="e">Dades del tancament de la finestra.</param>
        protected override void OnClosed(EventArgs e)
        {
            closed = true;
            lifetime.Cancel();
            if (!busy)
                lifetime.Dispose();
            base.OnClosed(e);
        }

        /// <summary>Inicia la detecció automàtica amb CPU quan la foto ja és visible.</summary>
        /// <param name="e">Dades de la primera presentació del diàleg.</param>
        protected override async void OnContentRendered(EventArgs e)
        {
            base.OnContentRendered(e);
            if (!started && ModelPicker.SelectedItem is not null)
            {
                started = true;
                await RenderAsync();
            }
        }

        #endregion Protected Methods
    }
}
