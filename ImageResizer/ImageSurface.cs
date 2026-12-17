using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ImageResizer
{

    /// <summary>Mostra la imatge i gestiona el zoom, el desplaçament i el retall amb el ratolí.</summary>
    public sealed class ImageSurface : FrameworkElement
    {

        #region Private Constant/Read-Only Fields

        private static readonly Pen GridLine = new(new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), 0.8);
        private static readonly Brush HandleFill = new SolidColorBrush(Color.FromRgb(184, 237, 214));
        private static readonly Pen HandleOutline = new(Brushes.Black, 1);
        private static readonly Pen Outline = new(Brushes.White, 1.2);
        private static readonly Brush Shade = new SolidColorBrush(Color.FromArgb(155, 12, 8, 18));

        #endregion Private Constant/Read-Only Fields

        #region Private Fields

        private Rect dragCrop;
        private DragMode dragMode;
        private Point dragStart;
        private int edgeX;
        private int edgeY;
        private bool fit = true;
        private double height;
        private BitmapSource? image;
        private Vector pan;
        private double ratio;
        private double scale = 1;
        private double width;

        #endregion Private Fields

        #region Private Nested Types

        /// <summary>Identifica la interacció activa durant un arrossegament del ratolí.</summary>
        private enum DragMode { None, Pan, Move, Resize }

        #endregion Private Nested Types

        #region Private Properties

        /// <summary>Obtén el centre de la superfície de visualització.</summary>
        /// <value>Punt central en coordenades del control.</value>
        private Point Center => new(ActualWidth / 2, ActualHeight / 2);

        /// <summary>Obtén la posició del cantó superior esquerre de la imatge a la vista.</summary>
        /// <value>Punt en coordenades del control després de tenir en compte l’escala i el desplaçament.</value>
        private Point Origin => Center + pan - new Vector(width * scale / 2, height * scale / 2);

        #endregion Private Properties

        #region Public Properties

        /// <summary>Obtén o assigna l’angle de redreçament de la vista.</summary>
        /// <value>Angle, en graus, aplicat al voltant del centre de la imatge.</value>
        public double Angle { get; set; }

        /// <summary>Obtén el marc de retall actual.</summary>
        /// <value>Rectangle en coordenades de la imatge, abans d’arrodonir-lo a píxels enters.</value>
        public Rect Crop { get; private set; }

        /// <summary>Obtén o assigna la visibilitat del marc de retall.</summary>
        /// <value><see langword="true"/> si s’han de mostrar el marc, la quadrícula i els tiradors.</value>
        public bool CropVisible { get; set; }

        /// <summary>Obtén el factor de zoom visible.</summary>
        /// <value>Relació entre els píxels físics de la pantalla i els píxels de la imatge. El valor 1 equival al 100 %.</value>
        public double Zoom => scale * VisualTreeHelper.GetDpi(this).DpiScaleX;

        #endregion Public Properties

        #region Public Events

        /// <summary>Es produeix quan canvia la vista o el marc de retall.</summary>
        public event EventHandler? ViewChanged;

        #endregion Public Events

        #region Private Static Methods

        /// <summary>Limita un valor a un interval tancat.</summary>
        /// <param name="value">Valor que s’ha de limitar.</param>
        /// <param name="minimum">Límit inferior inclòs.</param>
        /// <param name="maximum">Límit superior inclòs.</param>
        /// <returns>El valor si és dins de l’interval o el límit més proper si en queda fora.</returns>
        private static int Clamp(int value, int minimum, int maximum) =>
            Math.Max(minimum, Math.Min(value, maximum));

        /// <summary>Limita un valor a un interval tancat.</summary>
        /// <param name="value">Valor que s’ha de limitar.</param>
        /// <param name="minimum">Límit inferior inclòs.</param>
        /// <param name="maximum">Límit superior inclòs.</param>
        /// <returns>El valor si és dins de l’interval o el límit més proper si en queda fora.</returns>
        private static double Clamp(double value, double minimum, double maximum) =>
            Math.Max(minimum, Math.Min(value, maximum));

        /// <summary>Limita la mida d’un costat del retall a l’espai disponible.</summary>
        /// <param name="value">Mida sol·licitada.</param>
        /// <param name="minimum">Mida mínima preferida.</param>
        /// <param name="maximum">Mida màxima que permet la imatge.</param>
        /// <returns>Mida ajustada als límits. La mida màxima preval si és inferior a la mínima preferida.</returns>
        private static double ClampSize(double value, double minimum, double maximum) =>
            Clamp(value, Math.Min(minimum, maximum), maximum);

        /// <summary>Calcula la posició d’un tirador o del centre del marc.</summary>
        /// <param name="frame">Rectangle que serveix de referència.</param>
        /// <param name="x">Posició horitzontal relativa: −1 a l’esquerra, 0 al centre i 1 a la dreta.</param>
        /// <param name="y">Posició vertical relativa: −1 a dalt, 0 al centre i 1 a baix.</param>
        /// <returns>Punt del rectangle que correspon a la posició indicada.</returns>
        private static Point Handle(Rect frame, int x, int y) =>
            new(frame.Left + (x + 1) * frame.Width / 2, frame.Top + (y + 1) * frame.Height / 2);

        /// <summary>Calcula la mida màxima d’un costat del retall a partir del seu punt fix.</summary>
        /// <param name="anchor">Coordenada del punt fix en l’eix del costat.</param>
        /// <param name="size">Longitud total de la imatge en aquest eix.</param>
        /// <param name="edge">Sentit del tirador: −1 cap al principi, 1 cap al final i 0 per variar la mida simètricament.</param>
        /// <returns>Longitud màxima que hi cap sense sortir de la imatge.</returns>
        private static double Limit(double anchor, double size, int edge) =>
            edge < 0 ? anchor : edge > 0 ? size - anchor : 2 * Math.Min(anchor, size - anchor);

        /// <summary>Calcula la coordenada inicial d’un costat a partir del seu punt fix i de la nova mida.</summary>
        /// <param name="anchor">Coordenada del punt fix en l’eix del costat.</param>
        /// <param name="size">Nova longitud del costat.</param>
        /// <param name="edge">Sentit del tirador: −1, 0 o 1.</param>
        /// <returns>Coordenada de l’extrem superior o esquerre del costat, segons l’eix.</returns>
        private static double Start(double anchor, double size, int edge) =>
            edge < 0 ? anchor - size : edge > 0 ? anchor : anchor - size / 2;

        #endregion Private Static Methods

        #region Private Methods

        /// <summary>Identifica la part del marc de retall que hi ha sota el punter.</summary>
        /// <param name="point">Posició del punter en coordenades del control.</param>
        /// <returns>Mode d’arrossegament i components horitzontal i vertical del tirador detectat. Els components valen zero si no s’ha detectat cap tirador.</returns>
        private (DragMode Mode, int X, int Y) HitTestCrop(Point point)
        {
            Rect frame = new Rect(ToView(Crop.TopLeft), ToView(Crop.BottomRight));
            double nearest = 100;
            (DragMode None, int, int) hit = (DragMode.None, 0, 0);
            for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                {
                    if (x == 0 && y == 0)
                        continue;

                    double distance = (point - Handle(frame, x, y)).LengthSquared;
                    if (distance < nearest)
                    {
                        nearest = distance;
                        hit = (DragMode.Resize, x, y);
                    }
                }

            return hit.Item1 == DragMode.None && frame.Contains(point) ? (DragMode.Move, 0, 0) : hit;
        }

        /// <summary>Redimensiona el marc des del tirador actiu i el limita a la imatge.</summary>
        /// <param name="delta">Desplaçament del punter des de l’inici de l’arrossegament, en coordenades de la imatge.</param>
        /// <remarks>Si hi ha una relació d’aspecte fixada, s’aplica a les dues dimensions durant tot l’arrossegament.</remarks>
        private void ResizeCrop(Vector delta)
        {
            Point anchor = Handle(dragCrop, -edgeX, -edgeY);
            double w = dragCrop.Width + edgeX * delta.X;
            double h = dragCrop.Height + edgeY * delta.Y;
            double maxW = Limit(anchor.X, width, edgeX);
            double maxH = Limit(anchor.Y, height, edgeY);

            if (ratio > 0)
            {
                double desiredHeight = edgeY == 0 ? w / ratio : edgeX == 0 ? h : (w * ratio + h) / (ratio * ratio + 1);
                double maxHeight = Math.Min(maxW / ratio, maxH);
                h = ClampSize(desiredHeight, Math.Max(1, 1 / ratio), maxHeight);
                w = h * ratio;
            }
            else
            {
                w = edgeX == 0 ? dragCrop.Width : ClampSize(w, 1, maxW);
                h = edgeY == 0 ? dragCrop.Height : ClampSize(h, 1, maxH);
            }

            Crop = new Rect(Start(anchor.X, w, edgeX), Start(anchor.Y, h, edgeY), w, h);
        }

        /// <summary>Converteix un punt del control a coordenades de la imatge.</summary>
        /// <param name="p">Punt en coordenades del control.</param>
        /// <returns>Punt corresponent en coordenades de la imatge.</returns>
        private Point ToImage(Point p) => (Point)((p - Origin) / scale);

        /// <summary>Converteix un punt de la imatge a coordenades del control.</summary>
        /// <param name="p">Punt en coordenades de la imatge.</param>
        /// <returns>Punt corresponent en coordenades del control.</returns>
        private Point ToView(Point p) => Origin + new Vector(p.X * scale, p.Y * scale);

        /// <summary>Recalcula l’escala si l’encaix automàtic és actiu i actualitza la vista.</summary>
        private void UpdateFit()
        {
            if (fit && width > 0 && height > 0)
                scale = Math.Min(Math.Max(1, ActualWidth - 40) / width, Math.Max(1, ActualHeight - 40) / height);

            Refresh();
        }

        /// <summary>Canvia l’escala mantenint el punt d’ancoratge a la mateixa posició del control.</summary>
        /// <param name="anchor">Punt fix en coordenades del control.</param>
        /// <param name="target">Escala sol·licitada abans d’aplicar-hi els límits de zoom.</param>
        private void ZoomAt(Point anchor, double target)
        {
            if (image is null)
                return;

            Point pixel = ToImage(anchor);
            double fitScale = Math.Min(Math.Max(1, ActualWidth - 40) / width, Math.Max(1, ActualHeight - 40) / height);
            scale = Clamp(target, Math.Min(0.01, fitScale / 2), 32);
            fit = false;
            pan = anchor - Center - new Vector((pixel.X - width / 2) * scale, (pixel.Y - height / 2) * scale);
            Refresh();
        }

        #endregion Private Methods

        #region Protected Methods

        /// <summary>Acaba l’arrossegament i restableix el cursor quan es perd la captura del ratolí.</summary>
        /// <param name="e">Dades de l’esdeveniment de pèrdua de captura.</param>
        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            dragMode = DragMode.None;
            Cursor = Cursors.Arrow;
            base.OnLostMouseCapture(e);
        }

        /// <summary>Inicia el desplaçament del llenç o la manipulació del marc de retall.</summary>
        /// <param name="e">Dades de la pulsació del ratolí, inclosos el botó i la posició.</param>
        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            if (image is null || dragMode != DragMode.None)
                return;

            Point p = e.GetPosition(this);
            if (e.ChangedButton == MouseButton.Middle ||
                (e.ChangedButton == MouseButton.Left && Keyboard.IsKeyDown(Key.Space)))
            {
                dragMode = DragMode.Pan;
                dragStart = p;
                Cursor = Cursors.Hand;
            }
            else if (e.ChangedButton == MouseButton.Left && CropVisible)
            {
                (DragMode Mode, int X, int Y) hit = HitTestCrop(p);
                dragMode = hit.Mode;
                edgeX = hit.X;
                edgeY = hit.Y;
                dragCrop = Crop;
                dragStart = ToImage(p);
            }

            if (dragMode != DragMode.None)
            {
                Focus();
                CaptureMouse();
                e.Handled = true;
            }
        }

        /// <summary>Actualitza l’arrossegament en curs o adapta el cursor a la zona que assenyala.</summary>
        /// <param name="e">Dades del moviment del ratolí que permeten obtenir la posició del punter.</param>
        protected override void OnMouseMove(MouseEventArgs e)
        {
            Point p = e.GetPosition(this);
            if (dragMode == DragMode.Pan)
            {
                fit = false;
                pan += p - dragStart;
                dragStart = p;
                Refresh();
                return;
            }

            Vector delta = ToImage(p) - dragStart;
            if (dragMode == DragMode.Move)
            {
                Crop = new Rect(Clamp(dragCrop.X + delta.X, 0, Math.Max(0, width - dragCrop.Width)),
                    Clamp(dragCrop.Y + delta.Y, 0, Math.Max(0, height - dragCrop.Height)),
                    dragCrop.Width, dragCrop.Height);
                Refresh();
            }
            else if (dragMode == DragMode.Resize)
            {
                ResizeCrop(delta);
                Refresh();
            }
            else if (image is not null && CropVisible)
            {
                (DragMode Mode, int X, int Y) hit = HitTestCrop(p);
                Cursor = hit.Mode switch
                {
                    DragMode.Move => Cursors.SizeAll,
                    DragMode.Resize when hit.X == 0 => Cursors.SizeNS,
                    DragMode.Resize when hit.Y == 0 => Cursors.SizeWE,
                    DragMode.Resize when hit.X == hit.Y => Cursors.SizeNWSE,
                    DragMode.Resize => Cursors.SizeNESW,
                    _ => Cursors.Arrow
                };
            }
            else
            {
                Cursor = Cursors.Arrow;
            }
        }

        /// <summary>Allibera la captura del ratolí quan s’acaba l’arrossegament.</summary>
        /// <param name="e">Dades de l’alliberament del botó del ratolí.</param>
        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            if (dragMode != DragMode.None && e.ChangedButton is MouseButton.Left or MouseButton.Middle)
            {
                ReleaseMouseCapture();
                e.Handled = true;
            }
        }

        /// <summary>Canvia el zoom mantenint fix el punt sota el punter.</summary>
        /// <param name="e">Dades de la roda del ratolí, inclosos el desplaçament i la posició.</param>
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (image is null)
                return;

            ZoomAt(e.GetPosition(this), scale * Math.Pow(1.2, e.Delta / 120.0));
            e.Handled = true;
        }

        /// <summary>Dibuixa la imatge i, si escau, l’ombra, la quadrícula i els tiradors del retall.</summary>
        /// <param name="dc">Context de dibuix que proporciona WPF.</param>
        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            if (image is null)
                return;

            Rect imageRect = new Rect(Origin, new Size(width * scale, height * scale));
            dc.PushClip(new RectangleGeometry(imageRect));
            if (Angle != 0)
            {
                Point center = imageRect.Location + new Vector(imageRect.Width / 2, imageRect.Height / 2);
                double fill = ImageOperations.StraightenScale(width, height, Angle);
                dc.PushTransform(new RotateTransform(Angle, center.X, center.Y));
                dc.PushTransform(new ScaleTransform(fill, fill, center.X, center.Y));
            }

            dc.DrawImage(image, imageRect);
            if (Angle != 0)
            {
                dc.Pop();
                dc.Pop();
            }
            dc.Pop();

            if (!CropVisible || Crop.IsEmpty)
                return;

            Rect frame = new Rect(ToView(Crop.TopLeft), ToView(Crop.BottomRight));
            dc.DrawGeometry(Shade, null, new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(imageRect), new RectangleGeometry(frame)));
            dc.DrawRectangle(null, Outline, frame);
            for (int i = 1; i < 3; i++)
            {
                double x = frame.Left + frame.Width * i / 3;
                double y = frame.Top + frame.Height * i / 3;
                dc.DrawLine(GridLine, new Point(x, frame.Top), new Point(x, frame.Bottom));
                dc.DrawLine(GridLine, new Point(frame.Left, y), new Point(frame.Right, y));
            }

            for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                {
                    if (x != 0 || y != 0)
                        dc.DrawEllipse(HandleFill, HandleOutline, Handle(frame, x, y), 4.5, 4.5);
                }

            Int32Rect pixels = PixelCrop();
            FormattedText label = new FormattedText($"{pixels.Width} × {pixels.Height} px", CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            if (frame.Width > label.Width + 22 && frame.Height > 40)
            {
                double x = frame.Left + (frame.Width - label.Width) / 2;
                double y = frame.Top + 10;
                dc.DrawRoundedRectangle(Shade, null, new Rect(x - 7, y - 3, label.Width + 14, label.Height + 6), 4, 4);
                dc.DrawText(label, new Point(x, y));
            }
        }

        /// <summary>Recalcula l’encaix de la imatge quan canvia la mida del control.</summary>
        /// <param name="sizeInfo">Dades del canvi de mida del control.</param>
        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            UpdateFit();
        }

        #endregion Protected Methods

        #region Public Methods

        /// <summary>Mostra cada píxel de la imatge amb un píxel físic de la pantalla.</summary>
        public void ActualSize() => ZoomAt(Center, 1 / VisualTreeHelper.GetDpi(this).DpiScaleX);

        /// <summary>Centra la imatge i l’encaixa dins de la superfície de visualització.</summary>
        public void Fit()
        {
            fit = true;
            pan = default;
            UpdateFit();
        }

        /// <summary>Converteix el marc de retall a un rectangle de píxels vàlid.</summary>
        /// <returns>Rectangle de píxels enters, contingut dins de la imatge i amb una amplada i una alçada mínimes d’un píxel.</returns>
        /// <remarks>Requereix que el control tingui una imatge carregada.</remarks>
        public Int32Rect PixelCrop()
        {
            int left = Clamp((int)Math.Round(Crop.Left), 0, (int)width - 1);
            int top = Clamp((int)Math.Round(Crop.Top), 0, (int)height - 1);
            int right = Clamp((int)Math.Round(Crop.Right), left + 1, (int)width);
            int bottom = Clamp((int)Math.Round(Crop.Bottom), top + 1, (int)height);
            return new Int32Rect(left, top, right - left, bottom - top);
        }

        /// <summary>Sol·licita el redibuix del control i notifica el canvi de vista.</summary>
        public void Refresh()
        {
            InvalidateVisual();
            ViewChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Recupera un marc de retall calculat prèviament i actualitza la vista.</summary>
        /// <param name="rectangle">Rectangle de retall en coordenades de la imatge.</param>
        public void RestoreCrop(Rect rectangle)
        {
            Crop = rectangle;
            Refresh();
        }

        /// <summary>Estableix la relació d’aspecte del retall i centra el marc més gran que hi cap.</summary>
        /// <param name="value">Quocient entre l’amplada i l’alçada. Un valor igual o inferior a zero deixa el retall lliure.</param>
        public void SetAspect(double value)
        {
            ratio = value;
            if (image is null)
                return;

            double cropWidth = ratio > 0 ? Math.Min(width, height * ratio) : width;
            double cropHeight = ratio > 0 ? Math.Min(height, width / ratio) : height;
            Crop = new Rect((width - cropWidth) / 2, (height - cropHeight) / 2, cropWidth, cropHeight);
            Refresh();
        }

        /// <summary>Assigna la imatge que ha de mostrar el control.</summary>
        /// <param name="source">Imatge que s’ha de mostrar o <see langword="null"/> per buidar el llenç.</param>
        /// <param name="reset">Indica si s’han de reiniciar l’angle, el marc i l’encaix de la vista.</param>
        /// <param name="logicalWidth">Amplada de la imatge original quan es mostra una previsualització reduïda. Amb zero es pren l’amplada de la imatge assignada.</param>
        /// <param name="logicalHeight">Alçada de la imatge original quan es mostra una previsualització reduïda. Amb zero es pren l’alçada de la imatge assignada.</param>
        public void SetImage(BitmapSource? source, bool reset, int logicalWidth = 0, int logicalHeight = 0)
        {
            image = source;
            width = logicalWidth > 0 ? logicalWidth : source?.PixelWidth ?? 0;
            height = logicalHeight > 0 ? logicalHeight : source?.PixelHeight ?? 0;
            if (reset)
            {
                Angle = 0;
                SetAspect(ratio);
                Fit();
            }
            else
            {
                Refresh();
            }
        }

        /// <summary>Multiplica el zoom actual mantenint el centre del control com a punt d’ancoratge.</summary>
        /// <param name="factor">Factor pel qual es multiplica l’escala actual.</param>
        public void ZoomBy(double factor) => ZoomAt(Center, scale * factor);

        #endregion Public Methods
    }
}