namespace ImageResizer
{
    /// <summary>Descriu un model local compartit entre l’editor i el connector.</summary>
    /// <param name="Id">Identificador que accepta la línia d’ordres del connector.</param>
    /// <param name="Label">Nom que es mostra al selector.</param>
    /// <param name="FileName">Fitxer de pesos dins de la carpeta de models.</param>
    /// <param name="InputSize">Amplada i alçada de la imatge d’entrada.</param>
    /// <param name="UsesLogits">Indica si cal aplicar la funció sigmoide a la sortida.</param>
    internal sealed record SegmentationModel(string Id, string Label, string FileName, int InputSize, bool UsesLogits)
    {
        #region Public Static Properties

        /// <summary>Obté el model per a vores i detalls fins.</summary>
        /// <value>BiRefNet Lite a 512 × 512 píxels.</value>
        public static SegmentationModel Detailed { get; } = new("birefnet", "Detall fi (BiRefNet Lite)", "birefnet-lite-512.onnx", 512, true);

        /// <summary>Obté el model ràpid per a ús general.</summary>
        /// <value>U²-Net petit a 320 × 320 píxels.</value>
        public static SegmentationModel Quick { get; } = new("u2netp", "Ràpid (U²-Net petit)", "u2netp.onnx", 320, false);

        #endregion Public Static Properties
    }
}
