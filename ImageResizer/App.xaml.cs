using System.Windows;

namespace ImageResizer
{
    /// <summary>Gestiona l’inici de Llenç i l’obertura de la finestra principal.</summary>
    public partial class App : Application
    {

        #region Protected Methods

        /// <summary>Inicialitza la finestra principal i obre la imatge indicada a la línia d’ordres.</summary>
        /// <param name="e">Arguments d’inici de l’aplicació, inclosos els arguments de la línia d’ordres.</param>
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            MainWindow window = new MainWindow();
            MainWindow = window;
            window.Show();
            if (e.Args.Length > 0)
                window.OpenPath(e.Args[0]);
        }

        #endregion Protected Methods
    }
}