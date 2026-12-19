using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ImageResizer
{

    /// <summary>Mostra la imatge i gestiona el zoom, el desplaçament, el retall i les seleccions de reparació amb el ratolí.</summary>
    public sealed class ImageSurface : FrameworkElement
    {

        #region Private Constant/Read-Only Fields

        private static readonly Pen GridLine = new(new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), 0.8);
        private static readonly Brush HandleFill = new SolidColorBrush(Color.FromRgb(184, 237, 214));
        private static readonly Pen HandleOutline = new(Brushes.Black, 1);
        private static readonly Pen Outline = new(Brushes.White, 1.2);
        private readonly List<Point> redactionPoints = [];
        private static readonly Brush Shade = new SolidColorBrush(Color.FromArgb(155, 12, 8, 18));

        #endregion Private Constant/Read-Only Fields

        #region Private Fields

        private BitmapSource? comparisonImage;
        private Rect dragCrop;
        private DragMode dragMode;
        private Point dragOrigin;
        private double dragScale;
        private Point dragStart;
        private int edgeX;
        private int edgeY;
        private bool fit = true;
        private double height;
        private BitmapSource? image;
        private Vector pan;
        private double ratio;
        private RepairSelection? redaction;
        private double scale = 1;
        private double width;

        #endregion Private Fields

        #region Private Nested Types

        /// <summary>Identifica la interacció activa durant un arrossegament del ratolí.</summary>
        private enum DragMode { None, Pan, Redact, Resize }

        #endregion Private Nested Types

        #region Private Properties

        /// <summary>Obtén el centre de la superfície de visualització.</summary>
        /// <value>Punt central en coordenades del control.</value>
        private Point Center => new(ActualWidth / 2, ActualHeight / 2);

        /// <summary>Obtén el rectangle de retall en coordenades del control.</summary>
        /// <value>Marc visible amb l’escala i el desplaçament actuals.</value>
        private Rect Frame => new(ToView(Crop.TopLeft), ToView(Crop.BottomRight));

        /// <summary>Obtén la posició del cantó superior esquerre de la imatge a la vista.</summary>
        /// <value>Punt en coordenades del control després de tenir en compte l’escala i el desplaçament.</value>
        private Point Origin => Center + pan - new Vector(width * scale / 2, height * scale / 2);

        /// <summary>Obtén l’espai útil per mostrar la imatge i els tiradors.</summary>
        /// <value>Rectangle centrat al control amb un marge visual al voltant.</value>
        private Rect Viewport
        {
            get
            {
                double usableWidth = Math.Max(1, ActualWidth - 40);
                double usableHeight = Math.Max(1, ActualHeight - 40);
                return new Rect(Center.X - usableWidth / 2, Center.Y - usableHeight / 2, usableWidth, usableHeight);
            }
        }

        #endregion Private Properties

        #region Internal Properties

        /// <summary>Obtén o assigna la forma de la selecció de reparació.</summary>
        /// <value>Rectangle, el·lipse o contorn a mà alçada.</value>
        internal RepairShape RedactionShape { get; set; }

        #endregion Internal Properties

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

        /// <summary>Obtén o assigna el color de la zona durant l’arrossegament.</summary>
        /// <value>Color triat o <see langword="null"/> per mostrar només el contorn mentre es dibuixa.</value>
        public Color? RedactionColor { get; set; } = Colors.Black;

        /// <summary>Obtén o assigna si es pot dibuixar una zona per aplicar-hi un efecte.</summary>
        /// <value><see langword="true"/> quan la selecció de zones està activa.</value>
        public bool RedactionEnabled { get; set; }

        /// <summary>Obtén el factor de zoom visible.</summary>
        /// <value>Relació entre els píxels físics de la pantalla i els píxels de la imatge. El valor 1 equival al 100 %.</value>
        public double Zoom => scale * VisualTreeHelper.GetDpi(this).DpiScaleX;

        #endregion Public Properties

        #region Internal Events

        /// <summary>Es produeix en confirmar una selecció per aplicar-hi un efecte de reparació.</summary>
        internal event Action<RepairSelection>? RedactionSelected;

        #endregion Internal Events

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

        /// <summary>Limita la posició de la imatge perquè cobreixi un interval.</summary>
        /// <param name="origin">Posició sol·licitada del cantó de la imatge.</param>
        /// <param name="start">Inici de l’interval que ha de quedar cobert.</param>
        /// <param name="end">Final de l’interval que ha de quedar cobert.</param>
        /// <param name="size">Longitud visible de la imatge en aquest eix.</param>
        /// <returns>Posició limitada o centrada si la imatge és més curta que l’interval.</returns>
        private static double ClampOrigin(double origin, double start, double end, double size) =>
            size < end - start ? (start + end - size) / 2 : Clamp(origin, end - size, start);

        /// <summary>Limita la mida d’un costat del retall a l’espai disponible.</summary>
        /// <param name="value">Mida sol·licitada.</param>
        /// <param name="minimum">Mida mínima preferida.</param>
        /// <param name="maximum">Mida màxima que permet la imatge.</param>
        /// <returns>Mida ajustada als límits. La mida màxima preval si és inferior a la mínima preferida.</returns>
        private static double ClampSize(double value, double minimum, double maximum) =>
            Clamp(value, Math.Min(minimum, maximum), maximum);

        /// <summary>Dibuixa l’abans a la meitat esquerra i el resultat a la dreta.</summary>
        /// <param name="dc">Context de dibuix de WPF.</param>
        /// <param name="imageRect">Rectangle que comparteixen les dues imatges a la vista.</param>
        /// <param name="before">Imatge abans dels ajustos.</param>
        /// <param name="after">Imatge amb els ajustos previsualitzats.</param>
        private static void DrawComparison(DrawingContext dc, Rect imageRect, BitmapSource before, BitmapSource after)
        {
            double middle = imageRect.Left + imageRect.Width / 2;
            dc.PushClip(new RectangleGeometry(new Rect(imageRect.Left, imageRect.Top, middle - imageRect.Left, imageRect.Height)));
            dc.DrawImage(before, imageRect);
            dc.Pop();

            dc.PushClip(new RectangleGeometry(new Rect(middle, imageRect.Top, imageRect.Right - middle, imageRect.Height)));
            dc.DrawImage(after, imageRect);
            dc.Pop();

            dc.DrawLine(Outline, new Point(middle, imageRect.Top), new Point(middle, imageRect.Bottom));
        }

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

        /// <summary>Centra el retall i l’amplia fins que ocupa el màxim espai disponible.</summary>
        private void FrameCrop()
        {
            fit = false;
            scale = ScaleToFit(Crop.Width, Crop.Height);
            Point cropCenter = Handle(Crop, 0, 0);
            pan = new Vector((width / 2 - cropCenter.X) * scale, (height / 2 - cropCenter.Y) * scale);
            Refresh();
        }

        /// <summary>Afegeix la posició del punter al contorn a mà alçada i tanca la forma.</summary>
        /// <param name="point">Posició actual del punter al control.</param>
        /// <returns>Selecció delimitada pel contorn o <see langword="null"/> si encara no es pot tancar.</returns>
        private RepairSelection? GetFreehandRedaction(Point point)
        {
            Point pixel = ToImage(point);
            pixel = new Point(Clamp(pixel.X, 0, width), Clamp(pixel.Y, 0, height));
            if (redactionPoints.Count == 0 || (pixel - redactionPoints[redactionPoints.Count - 1]).LengthSquared * scale * scale >= 1)
                redactionPoints.Add(pixel);

            if (redactionPoints.Count < 3)
                return null;

            StreamGeometry path = new() { FillRule = FillRule.EvenOdd };
            using (StreamGeometryContext context = path.Open())
            {
                context.BeginFigure(redactionPoints[0], isFilled: true, isClosed: true);
                for (int i = 1; i < redactionPoints.Count; i++)
                    context.LineTo(redactionPoints[i], isStroked: true, isSmoothJoin: false);
            }

            path.Freeze();
            Int32Rect bounds = GetPixelBounds(path.Bounds);
            return bounds.IsEmpty ? null : new RepairSelection(bounds, path);
        }

        /// <summary>Ajusta els límits d’una selecció als píxels de la imatge.</summary>
        /// <param name="area">Límits de la selecció en coordenades de la imatge.</param>
        /// <returns>Rectangle enter que cobreix la selecció o buit si no n’hi ha.</returns>
        private Int32Rect GetPixelBounds(Rect area)
        {
            if (area.IsEmpty || area.Width <= 0 || area.Height <= 0)
                return Int32Rect.Empty;

            int left = Clamp((int)Math.Floor(area.Left), 0, (int)width);
            int top = Clamp((int)Math.Floor(area.Top), 0, (int)height);
            int right = Clamp((int)Math.Ceiling(area.Right), 0, (int)width);
            int bottom = Clamp((int)Math.Ceiling(area.Bottom), 0, (int)height);
            return right > left && bottom > top ? new Int32Rect(left, top, right - left, bottom - top) : Int32Rect.Empty;
        }

        /// <summary>Converteix l’arrossegament del ratolí en la selecció de reparació activa.</summary>
        /// <param name="point">Posició actual del punter al control.</param>
        /// <returns>Forma seleccionada, o <see langword="null"/> si no hi ha prou recorregut.</returns>
        private RepairSelection? GetRedaction(Point point)
        {
            if (RedactionShape == RepairShape.Freehand)
                return GetFreehandRedaction(point);

            if (Math.Abs(point.X - dragStart.X) < 2 || Math.Abs(point.Y - dragStart.Y) < 2)
                return null;

            Int32Rect area = GetPixelBounds(new Rect(ToImage(dragStart), ToImage(point)));
            if (area.IsEmpty)
                return null;

            Geometry? mask = RedactionShape == RepairShape.Ellipse
                ? new EllipseGeometry(new Rect(area.X, area.Y, area.Width, area.Height))
                : null;
            return new RepairSelection(area, mask);
        }

        /// <summary>Identifica la part del marc de retall que hi ha sota el punter.</summary>
        /// <param name="point">Posició del punter en coordenades del control.</param>
        /// <returns>Mode d’arrossegament i components horitzontal i vertical del tirador detectat. Els components valen zero si no s’ha detectat cap tirador.</returns>
        private (DragMode Mode, int X, int Y) HitTestCrop(Point point)
        {
            Rect frame = Frame;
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

            return hit.None == DragMode.None && frame.Contains(point) ? (DragMode.Pan, 0, 0) : hit;
        }

        /// <summary>Desplaça la imatge mantenint visible el marc del retall.</summary>
        /// <param name="origin">Cantó superior esquerre sol·licitat per a la imatge.</param>
        /// <param name="frame">Marc fix del retall, en coordenades del control, o un rectangle buit si no hi ha retall actiu.</param>
        private void PositionImage(Point origin, Rect frame)
        {
            Rect bounds = frame.IsEmpty ? Viewport : frame;
            Point bounded = new(
                ClampOrigin(origin.X, bounds.Left, bounds.Right, width * scale),
                ClampOrigin(origin.Y, bounds.Top, bounds.Bottom, height * scale));
            pan += bounded - Origin;
            if (!frame.IsEmpty)
            {
                double cropWidth = Math.Min(width, frame.Width / scale);
                double cropHeight = Math.Min(height, frame.Height / scale);
                Point start = ToImage(frame.TopLeft);
                Crop = new Rect(Clamp(start.X, 0, width - cropWidth), Clamp(start.Y, 0, height - cropHeight),
                    cropWidth, cropHeight);
            }
        }

        /// <summary>Redimensiona el marc des del tirador actiu i el limita a la imatge.</summary>
        /// <param name="point">Posició actual del punter en coordenades del control.</param>
        /// <remarks>La referència del gest es manté fixa encara que el zoom variï mentre creix el marc.</remarks>
        private void ResizeCrop(Point point)
        {
            Vector delta = (point - dragStart) / dragScale;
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
            Rect bounds = Viewport;
            scale = Math.Min(dragScale, ScaleToFit(w, h));
            Point fixedHandle = dragOrigin + (Vector)anchor * dragScale;
            double left = Clamp(fixedHandle.X + (Crop.X - anchor.X) * scale, bounds.Left, bounds.Right - w * scale);
            double top = Clamp(fixedHandle.Y + (Crop.Y - anchor.Y) * scale, bounds.Top, bounds.Bottom - h * scale);
            Point origin = new(left - Crop.X * scale, top - Crop.Y * scale);
            pan += origin - Origin;
        }

        /// <summary>Calcula l’escala màxima que permet mostrar un rectangle sencer.</summary>
        /// <param name="rectWidth">Amplada del rectangle en píxels de la imatge.</param>
        /// <param name="rectHeight">Alçada del rectangle en píxels de la imatge.</param>
        /// <returns>Factor d’escala que encaixa el rectangle a la zona visible.</returns>
        private double ScaleToFit(double rectWidth, double rectHeight) =>
            Math.Min(Viewport.Width / rectWidth, Viewport.Height / rectHeight);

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
            if (image is not null)
            {
                double minimum = ScaleToFit(width, height);
                scale = fit ? minimum : Math.Max(scale, minimum);
                PositionImage(Origin, Rect.Empty);
            }

            Refresh();
        }

        /// <summary>Canvia l’escala mantenint el punt d’ancoratge a la mateixa posició del control.</summary>
        /// <param name="anchor">Punt fix en coordenades del control.</param>
        /// <param name="target">Escala sol·licitada abans d’aplicar-hi els límits de zoom.</param>
        private void ZoomAt(Point anchor, double target)
        {
            if (image is null)
                return;

            Rect frame = CropVisible ? Frame : Rect.Empty;
            double fitScale = ScaleToFit(width, height);
            double limit = Math.Max(32, Math.Max(fitScale, scale));
            if (CropVisible)
                limit = Math.Max(limit, Math.Min(frame.Width, frame.Height));

            double next = Clamp(target, fitScale, limit);
            if (next == scale)
                return;

            Point pixel = ToImage(anchor);
            scale = next;
            fit = !CropVisible && scale == fitScale;
            if (CropVisible)
            {
                double factor = Math.Min(1, Math.Min(width * scale / frame.Width, height * scale / frame.Height));
                Point center = Handle(frame, 0, 0);
                frame = new Rect(center.X - frame.Width * factor / 2, center.Y - frame.Height * factor / 2,
                    frame.Width * factor, frame.Height * factor);
            }

            PositionImage(anchor - (Vector)pixel * scale, frame);
            Refresh();
        }

        #endregion Private Methods

        #region Protected Methods

        /// <summary>Acaba l’arrossegament i restableix el cursor quan es perd la captura del ratolí.</summary>
        /// <param name="e">Dades de l’esdeveniment de pèrdua de captura.</param>
        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            bool resized = dragMode == DragMode.Resize && Crop != dragCrop;
            bool redacting = dragMode == DragMode.Redact;
            dragMode = DragMode.None;
            Cursor = Cursors.Arrow;
            if (resized)
                FrameCrop();
            if (redacting)
            {
                redaction = null;
                redactionPoints.Clear();
                InvalidateVisual();
            }
            base.OnLostMouseCapture(e);
        }

        /// <summary>Inicia el desplaçament del llenç, la manipulació del retall o una selecció de reparació.</summary>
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
            }
            else if (e.ChangedButton == MouseButton.Left && CropVisible)
            {
                (DragMode Mode, int X, int Y) = HitTestCrop(p);
                dragMode = Mode;
                edgeX = X;
                edgeY = Y;
            }
            else if (e.ChangedButton == MouseButton.Left && RedactionEnabled &&
                     new Rect(0, 0, width, height).Contains(ToImage(p)))
            {
                dragMode = DragMode.Redact;
                Cursor = Cursors.Cross;
                redactionPoints.Clear();
                if (RedactionShape == RepairShape.Freehand)
                    redactionPoints.Add(ToImage(p));
            }

            if (dragMode != DragMode.None)
            {
                dragCrop = Crop;
                dragOrigin = Origin;
                dragScale = scale;
                dragStart = p;
                if (dragMode == DragMode.Pan)
                    Cursor = Cursors.Hand;

                Focus();
                if (!CaptureMouse())
                    dragMode = DragMode.None;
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
                PositionImage(Origin + (p - dragStart), CropVisible ? Frame : Rect.Empty);
                dragStart = p;
                Refresh();
                return;
            }

            if (dragMode == DragMode.Redact)
            {
                redaction = GetRedaction(p);
                InvalidateVisual();
            }
            else if (dragMode == DragMode.Resize)
            {
                ResizeCrop(p);
                Refresh();
            }
            else if (image is not null && CropVisible)
            {
                (DragMode Mode, int X, int Y) = HitTestCrop(p);
                Cursor = Mode switch
                {
                    DragMode.Pan => Cursors.Hand,
                    DragMode.Resize when X == 0 => Cursors.SizeNS,
                    DragMode.Resize when Y == 0 => Cursors.SizeWE,
                    DragMode.Resize when X == Y => Cursors.SizeNWSE,
                    DragMode.Resize => Cursors.SizeNESW,
                    _ => Cursors.Arrow
                };
            }
            else
            {
                Cursor = RedactionEnabled ? Cursors.Cross : Cursors.Arrow;
            }
        }

        /// <summary>Allibera la captura del ratolí quan s’acaba l’arrossegament.</summary>
        /// <param name="e">Dades de l’alliberament del botó del ratolí.</param>
        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            if (dragMode == DragMode.Redact && e.ChangedButton == MouseButton.Left)
            {
                RepairSelection? selection = GetRedaction(e.GetPosition(this));
                ReleaseMouseCapture();
                if (RedactionEnabled && selection is not null)
                    RedactionSelected?.Invoke(selection);

                e.Handled = true;
            }
            else if (dragMode != DragMode.None && dragMode != DragMode.Redact &&
                     e.ChangedButton is MouseButton.Left or MouseButton.Middle)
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

            if (dragMode == DragMode.None)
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

            Rect imageRect = new(Origin, new Size(width * scale, height * scale));
            dc.PushClip(new RectangleGeometry(imageRect));
            if (Angle != 0)
            {
                Point center = imageRect.Location + new Vector(imageRect.Width / 2, imageRect.Height / 2);
                double fill = ImageOperations.StraightenScale(width, height, Angle);
                dc.PushTransform(new RotateTransform(Angle, center.X, center.Y));
                dc.PushTransform(new ScaleTransform(fill, fill, center.X, center.Y));
            }

            if (comparisonImage is BitmapSource before)
                DrawComparison(dc, imageRect, before, image);
            else
                dc.DrawImage(image, imageRect);
            if (Angle != 0)
            {
                dc.Pop();
                dc.Pop();
            }
            dc.Pop();

            if (redaction is RepairSelection selection)
            {
                Int32Rect area = selection.Bounds;
                Geometry outline = new GeometryGroup
                {
                    Transform = new MatrixTransform(scale, 0, 0, scale, Origin.X, Origin.Y),
                    Children = { selection.Mask ?? new RectangleGeometry(new Rect(area.X, area.Y, area.Width, area.Height)) }
                };
                dc.DrawGeometry(RedactionColor is Color color ? new SolidColorBrush(color) : null, Outline, outline);
            }

            if (!CropVisible || Crop.IsEmpty)
                return;

            Rect frame = Frame;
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
            FormattedText label = new($"{pixels.Width} × {pixels.Height} px", CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            if (frame.Width > label.Width + 22 && frame.Height > 40)
            {
                double x = frame.Left + (frame.Width - label.Width) / 2;
                double y = frame.Top + 10;
                dc.DrawRoundedRectangle(Shade, null, new Rect(x - 7, y - 3, label.Width + 14, label.Height + 6), 4, 4);
                dc.DrawText(label, new Point(x, y));
            }
        }

        /// <summary>Reencaixa el retall o actualitza la vista quan canvia la mida del control.</summary>
        /// <param name="sizeInfo">Dades del canvi de mida del control.</param>
        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            if (image is not null && CropVisible && !fit && dragMode == DragMode.None)
                FrameCrop();
            else
                UpdateFit();
        }

        #endregion Protected Methods

        #region Internal Methods

        /// <summary>Assigna o treu la imatge que es mostra a la meitat esquerra de la comparació.</summary>
        /// <param name="source">Imatge abans dels ajustos o <see langword="null"/> per mostrar només el resultat.</param>
        internal void SetComparisonImage(BitmapSource? source)
        {
            comparisonImage = source;
            InvalidateVisual();
        }

        #endregion Internal Methods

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
            FrameCrop();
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
            if (CropVisible)
                FrameCrop();
            else
                Refresh();
        }

        /// <summary>Assigna la imatge que ha de mostrar el control.</summary>
        /// <param name="source">Imatge que s’ha de mostrar o <see langword="null"/> per buidar el llenç.</param>
        /// <param name="reset">Indica si s’han de reiniciar l’angle, el marc i l’encaix de la vista.</param>
        /// <param name="logicalWidth">Amplada de la imatge original quan es mostra una previsualització reduïda. Amb zero es pren l’amplada de la imatge assignada.</param>
        /// <param name="logicalHeight">Alçada de la imatge original quan es mostra una previsualització reduïda. Amb zero es pren l’alçada de la imatge assignada.</param>
        /// <param name="comparison">Imatge que es mostra a la meitat esquerra o <see langword="null"/> si no hi ha comparació.</param>
        public void SetImage(BitmapSource? source, bool reset, int logicalWidth = 0, int logicalHeight = 0, BitmapSource? comparison = null)
        {
            image = source;
            comparisonImage = comparison;
            width = logicalWidth > 0 ? logicalWidth : source?.PixelWidth ?? 0;
            height = logicalHeight > 0 ? logicalHeight : source?.PixelHeight ?? 0;
            if (reset)
            {
                Angle = 0;
                SetAspect(ratio);
                if (!CropVisible)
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
