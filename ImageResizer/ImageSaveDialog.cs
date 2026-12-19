using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ImageResizer
{
    /// <summary>Afegeix les opcions de codificació al diàleg de desament de Windows.</summary>
    internal static class ImageSaveDialog
    {
        #region Private Constant/Read-Only Fields

        private const int Cancelled = unchecked((int)0x800704C7);
        private const uint FileSystemOptions = 0x0000084A; // PathMustExist, ForceFileSystem, NoChangeDir, OverwritePrompt.
        private const int NotImplemented = unchecked((int)0x80004001);
        private const uint OptionsButton = 100;

        #endregion Private Constant/Read-Only Fields

        #region Private Nested Types

        /// <summary>Representa una entrada del selector de tipus de fitxer del diàleg natiu.</summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FileFilter
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string Name;
            [MarshalAs(UnmanagedType.LPWStr)] public string Pattern;
        }

        /// <summary>Identifica la classe COM que crea el diàleg de desament de Windows.</summary>
        [ComImport, Guid("C0B4E2F3-BA21-4773-8DBA-335EC946EB8B")]
        private class FileSaveDialogClass { }

        /// <summary>Gestiona el botó d’opcions i guarda els valors de cada format durant el diàleg.</summary>
        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        private sealed class FormatEvents : IFileDialogEvents, IFileDialogControlEvents
        {
            #region Private Constant/Read-Only Fields

            private readonly IFileDialog dialog;
            private readonly FileFilter[] filters;
            private readonly Dictionary<ConfigurableImageFormat, ImageSaveOptions> settings = [];

            #endregion Private Constant/Read-Only Fields

            #region Constructors

            /// <summary>Associa els esdeveniments amb el diàleg i els seus filtres.</summary>
            /// <param name="pDialog">Diàleg de desament de Windows.</param>
            /// <param name="pFilters">Filtres en el mateix ordre que al diàleg.</param>
            public FormatEvents(IFileDialog pDialog, FileFilter[] pFilters)
            {
                this.dialog = pDialog;
                this.filters = pFilters;
            }

            #endregion Constructors

            #region Private Properties

            /// <summary>Identifica el format seleccionat al desplegable.</summary>
            /// <value>Format configurable o <see langword="null"/> si no té opcions.</value>
            private ConfigurableImageFormat? SelectedFormat
            {
                get
                {
                    uint index = dialog.GetFileTypeIndex();
                    return index > 0 && index <= filters.Length
                        ? ImageOperations.GetConfigurableFormat(filters[index - 1].Pattern)
                        : null;
                }
            }

            #endregion Private Properties

            #region Public Methods

            /// <summary>Recupera els ajustos associats a l’extensió real del fitxer.</summary>
            /// <param name="path">Destinació confirmada al diàleg.</param>
            /// <returns>Opcions acceptades o <see langword="null"/> per usar els valors per defecte.</returns>
            public ImageSaveOptions? GetOptions(string path)
            {
                ConfigurableImageFormat? format = ImageOperations.GetConfigurableFormat(path);
                return format.HasValue && settings.TryGetValue(format.Value, out ImageSaveOptions options) ? options : null;
            }

            /// <summary>Obre i, si es confirmen, desa els ajustos del format seleccionat.</summary>
            /// <param name="controls">Interfície de personalització del diàleg.</param>
            /// <param name="id">Identificador del botó activat.</param>
            /// <returns>Codi HRESULT del tractament del clic.</returns>
            public int OnButtonClicked(IFileDialogCustomize controls, uint id)
            {
                try
                {
                    if (id == OptionsButton && SelectedFormat is ConfigurableImageFormat format)
                    {
                        settings.TryGetValue(format, out ImageSaveOptions options);
                        SaveOptionsWindow window = new(format, options ?? new ImageSaveOptions());
                        new WindowInteropHelper(window).Owner = GetActiveWindow();
                        if (window.ShowDialog() == true)
                            settings[format] = window.Options;
                    }

                    return 0;
                }
                catch (Exception ex) when (ex is COMException or InvalidOperationException)
                {
                    return Marshal.GetHRForException(ex);
                }
            }

            /// <summary>Rep la notificació d’un canvi d’una casella nativa.</summary>
            /// <param name="controls">Interfície de personalització del diàleg.</param>
            /// <param name="id">Identificador de la casella.</param>
            /// <param name="value">Estat nou de la casella.</param>
            /// <returns>Codi HRESULT que indica que l’esdeveniment no es tracta.</returns>
            public int OnCheckButtonToggled(IFileDialogCustomize controls, uint id, bool value) => NotImplemented;

            /// <summary>Rep la notificació que s’activa un desplegable natiu.</summary>
            /// <param name="controls">Interfície de personalització del diàleg.</param>
            /// <param name="id">Identificador del control.</param>
            /// <returns>Codi HRESULT que indica que l’esdeveniment no es tracta.</returns>
            public int OnControlActivating(IFileDialogCustomize controls, uint id) => NotImplemented;

            /// <summary>Deixa que Windows validi el fitxer escollit.</summary>
            /// <param name="dialog">Diàleg que valida la destinació.</param>
            /// <returns>Codi HRESULT que permet confirmar la destinació.</returns>
            public int OnFileOk(IFileDialog dialog) => 0;

            /// <summary>Rep la notificació que ha canviat la carpeta visible.</summary>
            /// <param name="dialog">Diàleg que ha canviat de carpeta.</param>
            /// <returns>Codi HRESULT que indica que l’esdeveniment no es tracta.</returns>
            public int OnFolderChange(IFileDialog dialog) => NotImplemented;

            /// <summary>Deixa que Windows gestioni la navegació a una altra carpeta.</summary>
            /// <param name="dialog">Diàleg que canviarà de carpeta.</param>
            /// <param name="folder">Carpeta de destinació.</param>
            /// <returns>Codi HRESULT que permet el canvi de carpeta.</returns>
            public int OnFolderChanging(IFileDialog dialog, IShellItem folder) => 0;

            /// <summary>Rep la notificació d’una selecció en un control natiu.</summary>
            /// <param name="controls">Interfície de personalització del diàleg.</param>
            /// <param name="id">Identificador del control.</param>
            /// <param name="item">Identificador de l’opció seleccionada.</param>
            /// <returns>Codi HRESULT que indica que l’esdeveniment no es tracta.</returns>
            public int OnItemSelected(IFileDialogCustomize controls, uint id, uint item) => NotImplemented;

            /// <summary>Deixa que Windows mostri la confirmació de substitució.</summary>
            /// <param name="dialog">Diàleg que valida la substitució.</param>
            /// <param name="item">Fitxer de destinació.</param>
            /// <param name="response">Resposta proposada, amb el valor predeterminat de Windows.</param>
            /// <returns>Codi HRESULT que indica que la confirmació és la del sistema.</returns>
            public int OnOverwrite(IFileDialog dialog, IShellItem item, out uint response)
            {
                response = 0;
                return 0;
            }

            /// <summary>Rep la notificació d’un canvi a la selecció de fitxers.</summary>
            /// <param name="dialog">Diàleg que ha canviat la selecció.</param>
            /// <returns>Codi HRESULT que indica que l’esdeveniment no es tracta.</returns>
            public int OnSelectionChange(IFileDialog dialog) => NotImplemented;

            /// <summary>Deixa que Windows gestioni un conflicte d’accés a un fitxer.</summary>
            /// <param name="dialog">Diàleg que ha detectat el conflicte.</param>
            /// <param name="item">Fitxer afectat.</param>
            /// <param name="response">Resposta proposada, amb el valor predeterminat de Windows.</param>
            /// <returns>Codi HRESULT que indica que el conflicte el gestiona el sistema.</returns>
            public int OnShareViolation(IFileDialog dialog, IShellItem item, out uint response)
            {
                response = 0;
                return 0;
            }

            /// <summary>Activa o desactiva el botó d’acord amb el format seleccionat.</summary>
            /// <param name="dialog">Diàleg on s’ha canviat el format.</param>
            /// <returns>Codi HRESULT del canvi d’estat del botó.</returns>
            public int OnTypeChange(IFileDialog dialog)
            {
                try
                {
                    // CDCS_VISIBLE (2) i CDCS_ENABLED (1).
                    ((IFileDialogCustomize)dialog).SetControlState(OptionsButton, SelectedFormat.HasValue ? 3u : 2u);
                    return 0;
                }
                catch (COMException ex)
                {
                    return ex.ErrorCode;
                }
            }

            #endregion Public Methods
        }

        #endregion Private Nested Types

        #region Private Static Methods

        /// <summary>Obté la finestra activa del fil que mostra el diàleg de desament.</summary>
        /// <returns>Identificador natiu de la finestra activa.</returns>
        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        /// <summary>Resol un camí de Windows a un element de l’Explorador.</summary>
        /// <param name="path">Camí del fitxer o de la carpeta.</param>
        /// <param name="binding">Context d’enllaç o zero per usar el predeterminat.</param>
        /// <param name="id">Identificador de la interfície COM sol·licitada.</param>
        /// <param name="item">Element de l’Explorador resolt.</param>
        /// <returns>Codi HRESULT de la resolució.</returns>
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SHCreateItemFromParsingName(string path, IntPtr binding, in Guid id, out IShellItem item);

        #endregion Private Static Methods

        #region Public Static Methods

        /// <summary>Mostra el diàleg de desament i recull la destinació i les opcions seleccionades.</summary>
        /// <param name="owner">Finestra principal que obre el diàleg.</param>
        /// <param name="sourcePath">Camí actual de la imatge, usat per proposar la carpeta i el nom.</param>
        /// <param name="title">Títol del diàleg.</param>
        /// <param name="suggestedName">Nom suggerit sense extensió, si es vol personalitzar.</param>
        /// <param name="filter">Formats permesos o <see langword="null"/> per mostrar tots els disponibles.</param>
        /// <returns>Destinació i opcions acceptades o <see langword="null"/> si s’ha cancel·lat.</returns>
        public static (string Path, ImageSaveOptions? Options)? Show(Window owner, string sourcePath, string title,
            string? suggestedName = null, string? filter = null)
        {
            string[] filterParts = (filter ?? ImageOperations.SaveFilter).Split('|');
            FileFilter[] filters = new FileFilter[filterParts.Length / 2];
            for (int i = 0; i < filters.Length; i++)
                filters[i] = new FileFilter { Name = filterParts[i * 2], Pattern = filterParts[i * 2 + 1] };

            IFileDialog dialog = (IFileDialog)new FileSaveDialogClass();
            try
            {
                dialog.SetFileTypes((uint)filters.Length, filters);
                dialog.SetFileTypeIndex(1);
                dialog.SetDefaultExtension(Path.GetExtension(filters[0].Pattern).TrimStart('.'));
                dialog.SetFileName(suggestedName ?? Path.GetFileNameWithoutExtension(sourcePath) + " - editada");
                dialog.SetTitle(title);
                dialog.SetOptions(dialog.GetOptions() | FileSystemOptions);
                string? directory = Path.GetDirectoryName(sourcePath);
                if (directory is not null &&
                    SHCreateItemFromParsingName(directory, IntPtr.Zero, typeof(IShellItem).GUID, out IShellItem folder) >= 0)
                {
                    try { dialog.SetFolder(folder); }
                    finally { Marshal.ReleaseComObject(folder); }
                }

                ((IFileDialogCustomize)dialog).AddPushButton(OptionsButton, "Opcions del format…");
                FormatEvents events = new(dialog, filters);
                uint cookie = dialog.Advise(events);
                try
                {
                    IntPtr ownerHandle = new WindowInteropHelper(owner).EnsureHandle();
                    int result;
                    ComponentDispatcher.PushModal();
                    try { result = dialog.Show(ownerHandle); }
                    finally { ComponentDispatcher.PopModal(); }

                    if (result == Cancelled)
                        return null;

                    Marshal.ThrowExceptionForHR(result);
                    IShellItem item = dialog.GetResult();
                    try
                    {
                        string path = item.GetDisplayName(0x80058000); // SIGDN_FILESYSPATH
                        return (path, events.GetOptions(path));
                    }
                    finally { Marshal.ReleaseComObject(item); }
                }
                finally { dialog.Unadvise(cookie); }
            }
            finally { Marshal.ReleaseComObject(dialog); }
        }

        #endregion Public Static Methods

        #region Interfícies COM en l’ordre de la taula virtual del Windows

        /// <summary>Interfície del diàleg de fitxers de Windows.</summary>
        [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog
        {
            /// <summary>Mostra el diàleg.</summary>
            /// <param name="owner">Identificador de la finestra propietària.</param>
            /// <returns>Codi HRESULT del diàleg.</returns>
            [PreserveSig] int Show(IntPtr owner);

            /// <summary>Defineix els filtres de tipus de fitxer.</summary>
            /// <param name="count">Nombre de filtres.</param>
            /// <param name="filters">Filtres en ordre de presentació.</param>
            void SetFileTypes(uint count, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] FileFilter[] filters);

            /// <summary>Selecciona el filtre inicial.</summary>
            /// <param name="index">Índex del filtre, començant per 1.</param>
            void SetFileTypeIndex(uint index);

            /// <summary>Consulta el filtre actual.</summary>
            /// <returns>Índex del filtre seleccionat, començant per 1.</returns>
            uint GetFileTypeIndex();

            /// <summary>Subscriu els esdeveniments del diàleg.</summary>
            /// <param name="events">Receptor dels esdeveniments.</param>
            /// <returns>Identificador de la subscripció.</returns>
            uint Advise(IFileDialogEvents events);

            /// <summary>Cancel·la la subscripció als esdeveniments.</summary>
            /// <param name="cookie">Identificador de la subscripció.</param>
            void Unadvise(uint cookie);

            /// <summary>Estableix les opcions del diàleg.</summary>
            /// <param name="options">Indicadors de comportament.</param>
            void SetOptions(uint options);

            /// <summary>Consulta les opcions del diàleg.</summary>
            /// <returns>Indicadors de comportament actius.</returns>
            uint GetOptions();

            /// <summary>Reserva una posició no utilitzada del contracte COM.</summary>
            [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE1006:Naming Styles", Justification = "És una posició no utilitzada en el contracte COM")]
            void _VtblGap1_1();

            /// <summary>Estableix la carpeta inicial.</summary>
            /// <param name="folder">Element de l’Explorador que representa la carpeta.</param>
            void SetFolder(IShellItem folder);

            /// <summary>Reserva 2 posicions no utilitzades del contracte COM.</summary>
            [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE1006:Naming Styles", Justification = "Són dues posicions no utilitzades en el contracte COM")]
            void _VtblGap2_2();

            /// <summary>Proposa el nom del fitxer.</summary>
            /// <param name="name">Nom suggerit.</param>
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);

            /// <summary>Reserva una posició no utilitzada del contracte COM.</summary>
            [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE1006:Naming Styles", Justification = "És una posició no utilitzada en el contracte COM")]
            void _VtblGap3_1();

            /// <summary>Estableix el títol del diàleg.</summary>
            /// <param name="title">Títol que es mostra a la finestra.</param>
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);

            /// <summary>Reserva 2 posicions no utilitzades del contracte COM.</summary>
            [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE1006:Naming Styles", Justification = "Són dues posicions no utilitzades en el contracte COM")]
            void _VtblGap4_2();

            /// <summary>Consulta l’element confirmat.</summary>
            /// <returns>Element de l’Explorador escollit.</returns>
            IShellItem GetResult();

            /// <summary>Reserva una posició no utilitzada del contracte COM.</summary>
            [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE1006:Naming Styles", Justification = "És una posició no utilitzada en el contracte COM")]
            void _VtblGap5_1();

            /// <summary>Estableix l’extensió inicial i permet que Windows l’actualitzi amb el filtre.</summary>
            /// <param name="extension">Extensió sense el punt inicial.</param>
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string extension);
        }

        /// <summary>Permet personalitzar controls del diàleg de fitxers.</summary>
        [ComImport, Guid("E6FDD21A-163F-4975-9C8C-A69F1BA37034"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialogCustomize
        {
            /// <summary>Reserva 2 posicions no utilitzades del contracte COM.</summary>
            [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE1006:Naming Styles", Justification = "Són dues posicions no utilitzades en el contracte COM")]
            void _VtblGap1_2();

            /// <summary>Afegeix un botó al diàleg.</summary>
            /// <param name="id">Identificador del botó.</param>
            /// <param name="label">Text visible del botó.</param>
            void AddPushButton(uint id, [MarshalAs(UnmanagedType.LPWStr)] string label);

            /// <summary>Reserva 8 posicions no utilitzades del contracte COM.</summary>
            [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE1006:Naming Styles", Justification = "Són vuit posicions no utilitzades en el contracte COM")]
            void _VtblGap2_8();

            /// <summary>Canvia l’estat d’un control afegit al diàleg.</summary>
            /// <param name="id">Identificador del control.</param>
            /// <param name="state">Indicadors de visibilitat i disponibilitat.</param>
            void SetControlState(uint id, uint state);
        }

        /// <summary>Contracte natiu de notificacions dels controls afegits al diàleg.</summary>
        [ComImport, Guid("36116642-D713-4B97-9B83-7484A9D00433"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialogControlEvents
        {
            /// <summary>Rep la notificació d’una selecció en un control natiu.</summary>
            /// <param name="controls">Interfície de personalització del diàleg.</param>
            /// <param name="id">Identificador del control.</param>
            /// <param name="item">Identificador de l’opció seleccionada.</param>
            /// <returns>Codi HRESULT que indica que l’esdeveniment no es tracta.</returns>
            [PreserveSig] int OnItemSelected(IFileDialogCustomize controls, uint id, uint item);
            /// <summary>Obre i, si es confirmen, desa els ajustos del format seleccionat.</summary>
            /// <param name="controls">Interfície de personalització del diàleg.</param>
            /// <param name="id">Identificador del botó activat.</param>
            /// <returns>Codi HRESULT del tractament del clic.</returns>
            [PreserveSig] int OnButtonClicked(IFileDialogCustomize controls, uint id);
            /// <summary>Rep la notificació d’un canvi d’una casella nativa.</summary>
            /// <param name="controls">Interfície de personalització del diàleg.</param>
            /// <param name="id">Identificador de la casella.</param>
            /// <param name="value">Estat nou de la casella.</param>
            /// <returns>Codi HRESULT que indica que l’esdeveniment no es tracta.</returns>
            [PreserveSig] int OnCheckButtonToggled(IFileDialogCustomize controls, uint id, [MarshalAs(UnmanagedType.Bool)] bool value);
            /// <summary>Rep la notificació que s’activa un desplegable natiu.</summary>
            /// <param name="controls">Interfície de personalització del diàleg.</param>
            /// <param name="id">Identificador del control.</param>
            /// <returns>Codi HRESULT que indica que l’esdeveniment no es tracta.</returns>
            [PreserveSig] int OnControlActivating(IFileDialogCustomize controls, uint id);
        }

        /// <summary>Contracte natiu de notificacions del diàleg de fitxers.</summary>
        [ComImport, Guid("973510DB-7D7F-452B-8975-74A85828D354"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialogEvents
        {
            /// <summary>Deixa que Windows validi el fitxer escollit.</summary>
            /// <param name="dialog">Diàleg que valida la destinació.</param>
            /// <returns>Codi HRESULT que permet confirmar la destinació.</returns>
            [PreserveSig] int OnFileOk(IFileDialog dialog);
            /// <summary>Deixa que Windows gestioni la navegació a una altra carpeta.</summary>
            /// <param name="dialog">Diàleg que canviarà de carpeta.</param>
            /// <param name="folder">Carpeta de destinació.</param>
            /// <returns>Codi HRESULT que permet el canvi de carpeta.</returns>
            [PreserveSig] int OnFolderChanging(IFileDialog dialog, IShellItem folder);
            /// <summary>Rep la notificació que ha canviat la carpeta visible.</summary>
            /// <param name="dialog">Diàleg que ha canviat de carpeta.</param>
            /// <returns>Codi HRESULT que indica que l’esdeveniment no es tracta.</returns>
            [PreserveSig] int OnFolderChange(IFileDialog dialog);
            /// <summary>Rep la notificació d’un canvi a la selecció de fitxers.</summary>
            /// <param name="dialog">Diàleg que ha canviat la selecció.</param>
            /// <returns>Codi HRESULT que indica que l’esdeveniment no es tracta.</returns>
            [PreserveSig] int OnSelectionChange(IFileDialog dialog);
            /// <summary>Deixa que Windows gestioni un conflicte d’accés a un fitxer.</summary>
            /// <param name="dialog">Diàleg que ha detectat el conflicte.</param>
            /// <param name="item">Fitxer afectat.</param>
            /// <param name="response">Resposta proposada, amb el valor predeterminat de Windows.</param>
            /// <returns>Codi HRESULT que indica que el conflicte el gestiona el sistema.</returns>
            [PreserveSig] int OnShareViolation(IFileDialog dialog, IShellItem item, out uint response);
            /// <summary>Activa o desactiva el botó d’acord amb el format seleccionat.</summary>
            /// <param name="dialog">Diàleg on s’ha canviat el format.</param>
            /// <returns>Codi HRESULT del canvi d’estat del botó.</returns>
            [PreserveSig] int OnTypeChange(IFileDialog dialog);
            /// <summary>Deixa que Windows mostri la confirmació de substitució.</summary>
            /// <param name="dialog">Diàleg que valida la substitució.</param>
            /// <param name="item">Fitxer de destinació.</param>
            /// <param name="response">Resposta proposada, amb el valor predeterminat de Windows.</param>
            /// <returns>Codi HRESULT que indica que la confirmació és la del sistema.</returns>
            [PreserveSig] int OnOverwrite(IFileDialog dialog, IShellItem item, out uint response);
        }

        /// <summary>Representa un element de l’Explorador de Windows.</summary>
        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            /// <summary>Reserva 2 posicions no utilitzades del contracte COM.</summary>
            [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE1006:Naming Styles", Justification = "Són dues posicions no utilitzades en el contracte COM")]
            void _VtblGap1_2();

            /// <summary>Obté el nom de l’element en el format indicat.</summary>
            /// <param name="format">Tipus de nom que se sol·licita al sistema.</param>
            /// <returns>Nom o camí que representa l’element.</returns>
            [return: MarshalAs(UnmanagedType.LPWStr)]
            string GetDisplayName(uint format);
        }

        #endregion Interfícies COM en l’ordre de la taula virtual del Windows
    }
}
