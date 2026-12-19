using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ImageResizer
{
    /// <summary>Prepara la selecció per al model i integra la reconstrucció a la fotografia.</summary>
    internal static class ObjectRemoval
    {
        #region Private Nested Types

        /// <summary>Conté l’entrada del model i la transformació entre el context i la fotografia.</summary>
        /// <param name="Input">Píxels BGR seguits de la màscara binària.</param>
        /// <param name="Context">Rectangle de context en coordenades originals.</param>
        /// <param name="Fit">Rectangle de context dins la imatge del model.</param>
        private sealed record InpaintingInput(byte[] Input, Int32Rect Context, Int32Rect Fit);

        #endregion Private Nested Types

        #region Private Static Methods

        /// <summary>Insereix el resultat a la resolució original i el limita al contorn seleccionat.</summary>
        /// <param name="source">Fotografia original.</param>
        /// <param name="selection">Àrea exacta que es pot substituir.</param>
        /// <param name="sample">Entrada del model i la seva transformació de coordenades.</param>
        /// <param name="output">Píxels BGR reconstruïts.</param>
        /// <returns>Fotografia editada amb les dimensions i la resolució originals.</returns>
        private static BitmapSource Compose(BitmapSource source, RepairSelection selection, InpaintingInput sample, byte[] output)
        {
            int size = InpaintingModel.Size;
            BitmapSource reconstructed = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgr24, null, output, size * 3);
            CroppedBitmap context = new(reconstructed, sample.Fit);
            Int32Rect area = selection.Bounds;
            Int32Rect frame = sample.Context;
            DrawingVisual visual = new();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (DrawingContext drawing = visual.RenderOpen())
                drawing.DrawImage(context, new Rect(frame.X - area.X, frame.Y - area.Y, frame.Width, frame.Height));

            RenderTargetBitmap patch = new(area.Width, area.Height, 96, 96, PixelFormats.Pbgra32);
            patch.Render(visual);
            Geometry geometry = selection.Mask ?? new RectangleGeometry(new Rect(area.X, area.Y, area.Width, area.Height));
            return ImageOperations.ApplyRepairSelection(source, selection with { Mask = geometry }, (_, _) => patch);
        }

        /// <summary>Tria un context quadrat al voltant de la selecció i l’ajusta als límits de la fotografia.</summary>
        /// <param name="source">Fotografia que s’ha de reconstruir.</param>
        /// <param name="bounds">Límits de la selecció.</param>
        /// <returns>Context en coordenades de píxels originals.</returns>
        private static Int32Rect GetContext(BitmapSource source, Int32Rect bounds)
        {
            int span = Math.Max(bounds.Width, bounds.Height);
            int side = span + 2 * Math.Max(32, span / 2);
            int width = Math.Min(source.PixelWidth, side);
            int height = Math.Min(source.PixelHeight, side);
            int left = Math.Max(0, Math.Min(source.PixelWidth - width, bounds.X + (bounds.Width - width) / 2));
            int top = Math.Max(0, Math.Min(source.PixelHeight - height, bounds.Y + (bounds.Height - height) / 2));
            return new Int32Rect(left, top, width, height);
        }

        /// <summary>Reescala el context i rasteritza el contorn sense deformar la fotografia.</summary>
        /// <param name="source">Fotografia original.</param>
        /// <param name="selection">Contorn que el model ha de reconstruir.</param>
        /// <returns>Entrada BGR quadrada, màscara i coordenades per compondre el resultat.</returns>
        private static InpaintingInput Prepare(BitmapSource source, RepairSelection selection)
        {
            Int32Rect frame = GetContext(source, selection.Bounds);
            int size = InpaintingModel.Size;
            double scale = (double)size / Math.Max(frame.Width, frame.Height);
            int width = Math.Max(1, (int)Math.Round(frame.Width * scale));
            int height = Math.Max(1, (int)Math.Round(frame.Height * scale));
            Int32Rect fit = new((size - width) / 2, (size - height) / 2, width, height);
            BitmapSource resized = ImageOperations.Resize(new CroppedBitmap(source, frame), width, height);
            FormatConvertedBitmap bgr = new(resized, PixelFormats.Bgr24, null, 0);
            int stride = width * 3;
            byte[] image = new byte[stride * height];
            bgr.CopyPixels(image, stride, 0);

            Int32Rect bounds = selection.Bounds;
            Geometry geometry = selection.Mask ?? new RectangleGeometry(new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height));
            double scaleX = (double)width / frame.Width, scaleY = (double)height / frame.Height;
            DrawingVisual visual = new();
            using (DrawingContext drawing = visual.RenderOpen())
            {
                drawing.PushTransform(new MatrixTransform(scaleX, 0, 0, scaleY,
                    fit.X - frame.X * scaleX, fit.Y - frame.Y * scaleY));
                drawing.DrawGeometry(Brushes.White, null, geometry);
            }

            RenderTargetBitmap raster = new(size, size, 96, 96, PixelFormats.Pbgra32);
            raster.Render(visual);
            int plane = size * size;
            byte[] coverage = new byte[plane * 4];
            raster.CopyPixels(coverage, size * 4, 0);
            byte[] input = new byte[plane * 4];
            int selected = 0;
            for (int y = 0; y < size; y++)
            {
                int sourceY = Math.Max(0, Math.Min(height - 1, y - fit.Y));
                for (int x = 0; x < size; x++)
                {
                    int sourceX = Math.Max(0, Math.Min(width - 1, x - fit.X));
                    int from = sourceY * stride + sourceX * 3;
                    int to = y * size + x;
                    input[to * 3] = image[from];
                    input[to * 3 + 1] = image[from + 1];
                    input[to * 3 + 2] = image[from + 2];
                    if (coverage[((sourceY + fit.Y) * size + sourceX + fit.X) * 4 + 3] == 0)
                        continue;

                    input[plane * 3 + to] = 255;
                    if (x == sourceX + fit.X && y == sourceY + fit.Y)
                        selected++;
                }
            }

            if (selected == 0 || selected == width * height)
                throw new InvalidOperationException("Marca una zona que deixi part de la fotografia disponible com a referència.");

            return new InpaintingInput(input, frame, fit);
        }

        #endregion Private Static Methods

        #region Public Static Methods

        /// <summary>Reconstrueix la selecció amb el model local i retorna una previsualització.</summary>
        /// <param name="source">Fotografia original congelada.</param>
        /// <param name="selection">Selecció que ha dibuixat l’usuari.</param>
        /// <param name="model">Model de reconstrucció triat.</param>
        /// <param name="token">Senyal que permet cancel·lar el procés.</param>
        /// <returns>Imatge amb la zona seleccionada reconstruïda.</returns>
        public static async Task<BitmapSource> ApplyAsync(BitmapSource source, RepairSelection selection,
            InpaintingModel model, CancellationToken token)
        {
            RepairSelection frozen = selection.Mask is { IsFrozen: false } mask
                ? selection with { Mask = (Geometry)mask.GetAsFrozen() }
                : selection;
            InpaintingInput sample = await Task.Run(() => Prepare(source, frozen), token).ConfigureAwait(false);
            (int exitCode, byte[] output) = await BackgroundSegmentation.RunAsync($"inpaint {model.Id}", sample.Input, 120_000, token)
                .ConfigureAwait(false);
            if (exitCode != 0)
                throw new InvalidOperationException($"El model {model.Label} no ha pogut reconstruir la zona.");
            if (output.Length != InpaintingModel.Size * InpaintingModel.Size * 3)
                throw new InvalidDataException("La reconstrucció retornada té una mida incorrecta.");

            return await Task.Run(() => Compose(source, frozen, sample, output), token).ConfigureAwait(false);
        }

        /// <summary>Retorna els models de reconstrucció que s’han distribuït amb el connector.</summary>
        /// <returns>Models disponibles, amb MI-GAN al davant si és present.</returns>
        public static InpaintingModel[] GetAvailableModels() =>
            new[] { InpaintingModel.MiGan, InpaintingModel.LaMa }
                .Where(model => BackgroundSegmentation.HasModelFile(model.FileName)).ToArray();

        #endregion Public Static Methods
    }
}
