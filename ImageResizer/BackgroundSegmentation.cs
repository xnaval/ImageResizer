using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ImageResizer
{
    /// <summary>Conté una màscara del subjecte amb un byte de cobertura per píxel.</summary>
    /// <param name="Width">Amplada de la màscara.</param>
    /// <param name="Height">Alçada de la màscara.</param>
    /// <param name="Coverage">Cobertura del subjecte en ordre de lectura, de 0 a 255.</param>
    internal sealed record BackgroundMask(int Width, int Height, byte[] Coverage);

    /// <summary>Executa la detecció del fons i comunica l’editor amb el connector dels models locals.</summary>
    internal static class BackgroundSegmentation
    {
        #region Private Constant/Read-Only Fields

        private static readonly string ConnectorDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Segmentation");

        #endregion Private Constant/Read-Only Fields

        #region Private Static Methods

        /// <summary>Llegeix la màscara retornada pel model local.</summary>
        /// <param name="output">Dimensions seguides de la cobertura del subjecte.</param>
        /// <returns>Màscara comprovada amb píxels de fons i de primer pla.</returns>
        private static BackgroundMask ReadMask(byte[] output)
        {
            if (output.Length < 8)
                throw new InvalidDataException("La màscara de detecció és incompleta.");

            using BinaryReader reader = new(new MemoryStream(output));
            int width = reader.ReadInt32();
            int height = reader.ReadInt32();
            if (width <= 0 || height <= 0 || (long)width * height != output.Length - 8)
                throw new InvalidDataException("La màscara de detecció no és vàlida.");

            byte[] coverage = reader.ReadBytes(output.Length - 8);
            if (!coverage.Any(value => value >= 128) || !coverage.Any(value => value < 64))
                throw new InvalidOperationException("No s’ha pogut separar el subjecte del fons.");

            return new BackgroundMask(width, height, coverage);
        }

        /// <summary>Envia la imatge i tanca el canal d’entrada per indicar que ja és completa.</summary>
        /// <param name="process">Procés receptor.</param>
        /// <param name="input">Imatge codificada, si l’ordre en requereix.</param>
        /// <returns>Tasca que acaba quan s’ha tancat el canal.</returns>
        private static async Task SendInputAsync(Process process, byte[]? input)
        {
            using Stream pipe = process.StandardInput.BaseStream;
            if (input is not null)
                await pipe.WriteAsync(input, 0, input.Length).ConfigureAwait(false);
        }

        /// <summary>Atura el connector si encara s’està executant.</summary>
        /// <param name="process">Procés que s’ha d’aturar.</param>
        private static void StopProcess(Process process)
        {
            try { process.Kill(); }
            catch (InvalidOperationException) { }
            catch (Win32Exception error) { Debug.WriteLine(error); }
        }

        #endregion Private Static Methods

        #region Public Static Methods

        /// <summary>Detecta automàticament el subjecte principal amb el model local.</summary>
        /// <param name="source">Imatge congelada que s’ha de segmentar.</param>
        /// <param name="model">Model seleccionat al diàleg de fons.</param>
        /// <param name="token">Senyal de cancel·lació de la detecció.</param>
        /// <returns>Màscara del subjecte.</returns>
        public static async Task<BackgroundMask> ExtractAsync(BitmapSource source, SegmentationModel model, CancellationToken token)
        {
            byte[] pixels = await Task.Run(() =>
            {
                int size = model.InputSize;
                BitmapSource sample = ImageOperations.Resize(source, size, size);
                FormatConvertedBitmap bgr = new(sample, PixelFormats.Bgr24, null, 0);
                int stride = size * 3;
                byte[] result = new byte[size * stride];
                bgr.CopyPixels(result, stride, 0);
                return result;
            }, token).ConfigureAwait(false);

            (int localExitCode, byte[] localOutput) = await RunAsync($"extract {model.Id}", pixels, 120_000, token).ConfigureAwait(false);
            if (localExitCode != 0)
                throw new InvalidOperationException("El model local no ha pogut detectar el subjecte.");

            return ReadMask(localOutput);
        }

        /// <summary>Comprova que el connector s’executa i obté els models presents, començant pel ràpid.</summary>
        /// <returns>Models que es poden triar al diàleg, o una llista buida si el connector no funciona.</returns>
        public static async Task<SegmentationModel[]> GetAvailableModelsAsync()
        {
            try
            {
                SegmentationModel detailed = SegmentationModel.Detailed;
                bool hasDetailed = File.Exists(Path.Combine(ConnectorDirectory, "Models", detailed.FileName));
                (int quickExitCode, _) = await RunAsync($"probe {SegmentationModel.Quick.Id}", null, 15_000).ConfigureAwait(false);
                if (quickExitCode == 0)
                    return hasDetailed ? [SegmentationModel.Quick, detailed] : [SegmentationModel.Quick];

                if (hasDetailed)
                {
                    (int detailedExitCode, _) = await RunAsync($"probe {detailed.Id}", null, 15_000).ConfigureAwait(false);
                    if (detailedExitCode == 0)
                        return [detailed];
                }

                return [];
            }
            catch (Exception error) when (error is IOException or Win32Exception or InvalidOperationException or TimeoutException)
            {
                return [];
            }
        }

        /// <summary>Indica si el connector i el fitxer de pesos són a la carpeta d’execució.</summary>
        /// <param name="fileName">Nom del fitxer de pesos.</param>
        /// <returns><see langword="true"/> si tots dos fitxers són presents.</returns>
        public static bool HasModelFile(string fileName) =>
            File.Exists(Path.Combine(ConnectorDirectory, "ImageResizer.Segmentation.exe")) &&
            File.Exists(Path.Combine(ConnectorDirectory, "Models", fileName));

        /// <summary>Executa una ordre i transfereix les dades pels canals estàndard del procés.</summary>
        /// <param name="arguments">Ordre i identificador del model.</param>
        /// <param name="input">Dades binàries de la imatge o <see langword="null"/> per a les consultes.</param>
        /// <param name="timeout">Temps màxim d’espera en mil·lisegons.</param>
        /// <param name="token">Senyal que permet aturar el procés.</param>
        /// <returns>Codi de sortida i dades escrites pel procés.</returns>
        public static async Task<(int ExitCode, byte[] Output)> RunAsync(string arguments, byte[]? input, int timeout,
            CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            string executable = Path.Combine(ConnectorDirectory, "ImageResizer.Segmentation.exe");
            if (!File.Exists(executable))
                return (3, []);

            using Process process = Process.Start(new ProcessStartInfo(executable, arguments)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }) ?? throw new InvalidOperationException("No s’ha pogut iniciar el connector dels models locals.");
            using CancellationTokenRegistration registration = token.Register(() => StopProcess(process));
            using MemoryStream output = new();
            Task<string> errors = process.StandardError.ReadToEndAsync();
            Task transfer = Task.WhenAll(process.StandardOutput.BaseStream.CopyToAsync(output),
                errors, SendInputAsync(process, input));
            if (!await Task.Run(() => process.WaitForExit(timeout)).ConfigureAwait(false))
            {
                StopProcess(process);
                try { await transfer.ConfigureAwait(false); }
                catch (IOException) { }
                throw new TimeoutException("El model local ha superat el temps d’espera.");
            }

            try { await transfer.ConfigureAwait(false); }
            catch (IOException) when (process.ExitCode != 0) { }
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
                Debug.WriteLine(await errors.ConfigureAwait(false));
            return (process.ExitCode, output.ToArray());
        }

        #endregion Public Static Methods
    }
}
