namespace ImageResizer
{
    /// <summary>Descriu un model local de reconstrucció que apareix al selector de Repara.</summary>
    /// <param name="Id">Identificador del model al connector.</param>
    /// <param name="Label">Nom que veu l’usuari.</param>
    /// <param name="FileName">Fitxer de pesos del model.</param>
    internal sealed record InpaintingModel(string Id, string Label, string FileName)
    {
        #region Public Constants

        /// <summary>Mida del quadrat d’entrada i de sortida en píxels.</summary>
        public const int Size = 512;

        #endregion Public Constants

        #region Public Static Properties

        /// <summary>Obté el model LaMa.</summary>
        /// <value>Model de reconstrucció amb convolucions de Fourier.</value>
        public static InpaintingModel LaMa { get; } = new("lama", "LaMa", "lama.onnx");

        /// <summary>Obté el model MI-GAN.</summary>
        /// <value>Model de reconstrucció adequat per a objectes petits i mitjans.</value>
        public static InpaintingModel MiGan { get; } = new("migan", "MI-GAN", "migan.onnx");

        #endregion Public Static Properties
    }
}
