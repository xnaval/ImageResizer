using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace ImageResizer.Segmentation;

/// <summary>Detecta el subjecte principal amb els models locals i el motor de CPU d’ONNX Runtime.</summary>
internal static class LocalSegmenter
{
    #region Private Static Methods

    /// <summary>Converteix els píxels BGR en els tres canals RGB normalitzats del model.</summary>
    /// <param name="pixels">Píxels de la imatge en ordre BGR.</param>
    /// <param name="model">Model que determina les dimensions i el factor de normalització.</param>
    /// <returns>Tensor d’entrada amb una imatge RGB reordenada per canals.</returns>
    private static DenseTensor<float> CreateInput(byte[] pixels, SegmentationModel model)
    {
        int size = model.InputSize;
        int pixelCount = size * size;
        float maximum = model.UsesLogits ? 255f : Math.Max(1f, pixels.Max());
        float[] channels = new float[3 * pixelCount];
        for (int i = 0; i < pixelCount; i++)
        {
            int offset = 3 * i;
            channels[i] = (pixels[offset + 2] / maximum - 0.485f) / 0.229f;
            channels[pixelCount + i] = (pixels[offset + 1] / maximum - 0.456f) / 0.224f;
            channels[2 * pixelCount + i] = (pixels[offset] / maximum - 0.406f) / 0.225f;
        }

        return new DenseTensor<float>(channels, [1, 3, size, size]);
    }

    #endregion Private Static Methods

    #region Public Static Methods

    /// <summary>Carrega els pesos distribuïts amb el connector i inicialitza el proveïdor de CPU.</summary>
    /// <param name="model">Model del qual es carreguen els pesos.</param>
    /// <returns>Sessió d’inferència que el cridador ha d’alliberar.</returns>
    public static InferenceSession CreateSession(SegmentationModel model)
    {
        using SessionOptions options = new()
        {
            IntraOpNumThreads = Math.Min(4, Environment.ProcessorCount)
        };
        return new InferenceSession(Path.Combine(AppContext.BaseDirectory, "Models", model.FileName), options);
    }

    /// <summary>Llegeix els píxels de l’editor i retorna la cobertura del subjecte principal.</summary>
    /// <param name="input">Canal de píxels BGR, sense capçalera ni farciment.</param>
    /// <param name="model">Model amb què s’ha de fer la segmentació.</param>
    /// <returns>Mida quadrada del resultat i cobertura del subjecte en ordre de lectura.</returns>
    public static (int Size, byte[] Coverage) Extract(Stream input, SegmentationModel model)
    {
        int size = model.InputSize;
        int pixelCount = size * size;
        byte[] pixels = new byte[3 * pixelCount];
        input.ReadExactly(pixels);
        using InferenceSession session = CreateSession(model);
        NamedOnnxValue image = NamedOnnxValue.CreateFromTensor(session.InputNames[0], CreateInput(pixels, model));
        using IDisposableReadOnlyCollection<DisposableNamedOnnxValue> result = session.Run([image], [session.OutputNames[0]]);
        float[] prediction = result.First().AsTensor<float>().ToArray();
        if (prediction.Length != pixelCount)
            throw new InvalidDataException("El model local ha retornat una màscara d’una mida inesperada.");

        float minimum = model.UsesLogits ? 0f : prediction.Min();
        float range = model.UsesLogits ? 1f : prediction.Max() - minimum;
        if (!float.IsFinite(range) || range < 0.0001f)
            throw new InvalidDataException("El model local no ha trobat un subjecte diferenciat.");

        byte[] mask = new byte[pixelCount];
        for (int i = 0; i < mask.Length; i++)
        {
            float coverage = model.UsesLogits ? 1f / (1f + MathF.Exp(-prediction[i])) : (prediction[i] - minimum) / range;
            mask[i] = (byte)Math.Clamp(MathF.Round(255 * coverage), 0, 255);
        }

        return (size, mask);
    }

    #endregion Public Static Methods
}
