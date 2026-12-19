using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ImageResizer
{

    /// <summary>Permet seleccionar el color d’un píxel de la pantalla amb el ratolí.</summary>
    public static class ScreenColorPicker
    {
        #region Private Nested Types

        /// <summary>Representa un punt amb les coordenades que retorna Windows.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            /// <summary>Coordenada horitzontal del punt a la pantalla.</summary>
            public int X;

            /// <summary>Coordenada vertical del punt a la pantalla.</summary>
            public int Y;
        }

        #endregion Private Nested Types

        #region Private Constant/Read-Only Fields

        private const uint CLR_INVALID = 0xFFFFFFFF;
        private const int VK_ESCAPE = 0x1B;
        private const int VK_LBUTTON = 0x01;

        #endregion Private Constant/Read-Only Fields

        #region Private Static Fields

        private static bool picking;

        #endregion Private Static Fields

        #region Private Static Methods

        /// <summary>Consulta l’estat actual d’una tecla o d’un botó del ratolí.</summary>
        /// <param name="virtualKey">Codi de tecla virtual de Windows.</param>
        /// <returns>Estat de la tecla. El bit més significatiu indica si està premuda.</returns>
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);

        /// <summary>Consulta la posició del punter a la pantalla.</summary>
        /// <param name="point">Coordenades del punter retornades per Windows.</param>
        /// <returns><see langword="true"/> si s’ha obtingut la posició.</returns>
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out POINT point);

        /// <summary>Obté el context de dispositiu d’una finestra o de tota la pantalla.</summary>
        /// <param name="window">Identificador de la finestra o <see cref="IntPtr.Zero"/> per a tota la pantalla.</param>
        /// <returns>Identificador del context, o <see cref="IntPtr.Zero"/> si no s’ha pogut obtenir.</returns>
        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr window);

        /// <summary>Llegeix el color d’un píxel d’un context de dispositiu.</summary>
        /// <param name="dc">Context de dispositiu del qual es llegeix el píxel.</param>
        /// <param name="x">Coordenada horitzontal del píxel dins del context.</param>
        /// <param name="y">Coordenada vertical del píxel dins del context.</param>
        /// <returns>Color en format COLORREF, o <see cref="CLR_INVALID"/> si no s’ha pogut llegir.</returns>
        [DllImport("gdi32.dll")]
        private static extern uint GetPixel(IntPtr dc, int x, int y);

        /// <summary>Determina si la tecla o el botó indicat està premut.</summary>
        /// <param name="key">Codi de tecla virtual de Windows.</param>
        /// <returns><see langword="true"/> si la tecla o el botó està premut.</returns>
        private static bool IsPressed(int key)
        {
            return (GetAsyncKeyState(key) & 0x8000) != 0;
        }

        /// <summary>Llegeix el color del píxel situat sota el punter.</summary>
        /// <returns>Color RGB opac del píxel de la pantalla.</returns>
        /// <exception cref="InvalidOperationException">No s’ha pogut obtenir la posició, el context de pantalla o el color.</exception>
        private static Color ReadColorAtCursor()
        {

            if (!GetCursorPos(out POINT point))
                throw new InvalidOperationException("No s'ha pogut obtenir la posició del ratolí.");

            IntPtr dc = GetDC(IntPtr.Zero);

            if (dc == IntPtr.Zero)
                throw new InvalidOperationException("No s'ha pogut accedir a la pantalla.");

            try
            {
                uint pixel = GetPixel(dc, point.X, point.Y);

                if (pixel == CLR_INVALID)
                    throw new InvalidOperationException("No s'ha pogut llegir el color d'aquest punt.");

                // GetPixel retorna el color en format 0x00BBGGRR.
                return Color.FromRgb(
                    (byte)(pixel & 0xFF),
                    (byte)((pixel >> 8) & 0xFF),
                    (byte)((pixel >> 16) & 0xFF));
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, dc);
            }
        }

        /// <summary>Allibera el context de dispositiu obtingut amb <see cref="GetDC"/>.</summary>
        /// <param name="window">Identificador de la finestra que es va passar a <see cref="GetDC"/>.</param>
        /// <param name="dc">Context de dispositiu que s’ha d’alliberar.</param>
        /// <returns>Un valor diferent de zero si s’ha alliberat correctament.</returns>
        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr window, IntPtr dc);

        #endregion Private Static Methods

        #region Public Static Methods

        /// <summary>Espera el clic esquerre que selecciona un color de la pantalla.</summary>
        /// <returns>Tasca amb el color seleccionat o <see langword="null"/> si es cancel·la amb Esc.</returns>
        /// <remarks>Cal invocar el mètode des del fil de la interfície WPF. El selector espera que s’alliberi el clic d’activació abans d’acceptar la selecció.</remarks>
        /// <exception cref="InvalidOperationException">Ja hi ha una captura en curs o Windows no permet llegir el píxel.</exception>
        public static async Task<Color?> PickAsync()
        {
            if (picking)
                throw new InvalidOperationException("Ja hi ha una captura de color en curs.");

            picking = true;

            Cursor? previousCursor = Mouse.OverrideCursor;
            Mouse.OverrideCursor = Cursors.Cross;

            TaskCompletionSource<Color?> completion = new();
            DispatcherTimer timer = new()
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };

            // Espera que s'alliberi el clic que ha activat el botó.
            bool ready = false;

            void tick(object sender, EventArgs args)
            {
                try
                {
                    if (IsPressed(VK_ESCAPE))
                    {
                        completion.TrySetResult(null);
                        return;
                    }

                    bool mousePressed = IsPressed(VK_LBUTTON);

                    if (!ready)
                    {
                        ready = !mousePressed;
                        return;
                    }

                    if (mousePressed)
                        completion.TrySetResult(ReadColorAtCursor());
                }
                catch (Exception ex)
                {
                    completion.TrySetException(ex);
                }
            }

            timer.Tick += tick;

            try
            {
                timer.Start();
                return await completion.Task;
            }
            finally
            {
                timer.Stop();
                timer.Tick -= tick;
                Mouse.OverrideCursor = previousCursor;
                picking = false;
            }
        }

        #endregion Public Static Methods
    }
}
