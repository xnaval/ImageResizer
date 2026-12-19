using System.IO;
using System.Runtime.InteropServices;

using Microsoft.Win32;

namespace ImageResizer
{
    /// <summary>Configura l’obertura d’imatges amb Llenç des de l’Explorador de Windows.</summary>
    internal static class ExplorerIntegration
    {

        #region Private Constant/Read-Only Fields

        private const string ApplicationName = "ImageResizer.exe";
        private const string Classes = @"Software\Classes";
        private const string Verb = "Llenc.Edita";

        #endregion Private Constant/Read-Only Fields

        #region Public Static Properties

        /// <summary>Indica si Llenç està registrat a l’Explorador de Windows per a l’usuari actual.</summary>
        /// <value><see langword="true"/> si el registre conté una ordre d’obertura per a Llenç.</value>
        public static bool IsInstalled
        {
            get
            {
                using RegistryKey key = Registry.CurrentUser.OpenSubKey($@"{Classes}\Applications\{ApplicationName}\shell\open\command");
                return key?.GetValue(null) is string;
            }
        }

        /// <summary>Indica si l’instal·lador ha registrat la còpia actual per a tots els usuaris.</summary>
        /// <value><see langword="true"/> si l’ordre del registre de l’equip apunta a l’executable actual.</value>
        public static bool IsRegisteredByInstaller
        {
            get
            {
                using RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using RegistryKey? key = machine.OpenSubKey($@"{Classes}\Applications\{ApplicationName}\shell\open\command");
                string executable = typeof(ExplorerIntegration).Assembly.Location;
                return string.Equals(key?.GetValue(null) as string, $"\"{executable}\" \"%1\"", StringComparison.OrdinalIgnoreCase);
            }
        }

        #endregion Public Static Properties

        #region Private Static Methods

        /// <summary>Notifica a l’Explorador un canvi en la configuració del sistema.</summary>
        /// <param name="eventId">Identificador de l’esdeveniment que es notifica.</param>
        /// <param name="flags">Indicadors que determinen com s’interpreten els elements associats.</param>
        /// <param name="item1">Punter al primer element afectat o <see cref="IntPtr.Zero"/> si no escau.</param>
        /// <param name="item2">Punter al segon element afectat o <see cref="IntPtr.Zero"/> si no escau.</param>
        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);

        /// <summary>Construeix el camí de registre de l’acció d’edició per a una extensió.</summary>
        /// <param name="extension">Extensió del fitxer, inclòs el punt inicial.</param>
        /// <returns>Camí de la clau relativa a l’arrel del registre de l’usuari actual.</returns>
        private static string VerbKey(string extension) => $@"{Classes}\SystemFileAssociations\{extension}\shell\{Verb}";

        #endregion Private Static Methods

        #region Public Static Methods

        /// <summary>Registra o retira Llenç del menú contextual de l’Explorador de Windows.</summary>
        /// <param name="enable"><see langword="true"/> per afegir la integració o <see langword="false"/> per retirar-la.</param>
        /// <remarks>La configuració s’aplica a l’usuari actual. Els canvis es notifiquen a l’Explorador perquè actualitzi les associacions.</remarks>
        public static void SetInstalled(bool enable)
        {
            string[] extensions = ImageOperations.Extensions.Split(';');
            string appKey = $@"{Classes}\Applications\{ApplicationName}";
            if (enable)
            {
                string executable = typeof(ExplorerIntegration).Assembly.Location;
                if (!string.Equals(Path.GetFileName(executable), ApplicationName, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Executa ImageResizer.exe des de la seva ubicació definitiva.");

                string command = $"\"{executable}\" \"%1\"";
                string iconLocation = $"\"{executable}\",0";
                using (RegistryKey app = Registry.CurrentUser.CreateSubKey(appKey))
                {
                    app.SetValue("FriendlyAppName", "Llenç");
                    using RegistryKey icon = app.CreateSubKey("DefaultIcon");
                    icon.SetValue(null, iconLocation);
                    using RegistryKey types = app.CreateSubKey("SupportedTypes");
                    foreach (string extension in extensions)
                        types.SetValue(extension, "");
                    using RegistryKey open = app.CreateSubKey(@"shell\open\command");
                    open.SetValue(null, command);
                }

                foreach (string extension in extensions)
                {
                    using RegistryKey verb = Registry.CurrentUser.CreateSubKey(VerbKey(extension));
                    verb.SetValue("MUIVerb", "Edita amb Llenç");
                    verb.SetValue("MultiSelectModel", "Single");
                    verb.SetValue("Icon", iconLocation);
                    using RegistryKey verbCommand = verb.CreateSubKey("command");
                    verbCommand.SetValue(null, command);
                }
            }
            else
            {
                foreach (string extension in extensions)
                    Registry.CurrentUser.DeleteSubKeyTree(VerbKey(extension), throwOnMissingSubKey: false);
                Registry.CurrentUser.DeleteSubKeyTree(appKey, throwOnMissingSubKey: false);
            }

            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        }

        #endregion Public Static Methods
    }
}
