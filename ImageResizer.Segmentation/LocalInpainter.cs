using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace ImageResizer.Segmentation;

/// <summary>Executa MI-GAN i LaMa amb el proveïdor de CPU d’ONNX Runtime.</summary>
internal static class LocalInpainter
{
    #region Private Constant/Read-Only Fields

    private const int PixelCount = Size * Size;
    private const int Size = InpaintingModel.Size;

    #endregion Private Constant/Read-Only Fields

    #region Private Static Methods

    /// <summary>Executa LaMa amb canals BGR normalitzats i una màscara de la zona a reconstruir.</summary>
    /// <param name="session">Sessió del model.</param>
    /// <param name="input">Píxels BGR seguits de la màscara.</param>
    /// <returns>Imatge reconstruïda en ordre BGR.</returns>
    private static byte[] RunLaMa(InferenceSession session, byte[] input)
    {
        float[] image = new float[3 * PixelCount];
        float[] mask = new float[PixelCount];
        for (int i = 0; i < PixelCount; i++)
        {
            image[i] = input[i * 3] / 255f;
            image[PixelCount + i] = input[i * 3 + 1] / 255f;
            image[2 * PixelCount + i] = input[i * 3 + 2] / 255f;
            mask[i] = input[3 * PixelCount + i] == 0 ? 0f : 1f;
        }

        using IDisposableReadOnlyCollection<DisposableNamedOnnxValue> result = session.Run(
        [
            NamedOnnxValue.CreateFromTensor("image", new DenseTensor<float>(image, [1, 3, Size, Size])),
            NamedOnnxValue.CreateFromTensor("mask", new DenseTensor<float>(mask, [1, 1, Size, Size]))
        ]);
        float[] prediction = result.First().AsTensor<float>().ToArray();
        if (prediction.Length != image.Length)
            throw new InvalidDataException("LaMa ha retornat una imatge d’una mida inesperada.");

        byte[] output = new byte[image.Length];
        for (int i = 0; i < PixelCount; i++)
        {
            for (int channel = 0; channel < 3; channel++)
                output[i * 3 + channel] = (byte)Math.Clamp(MathF.Round(prediction[channel * PixelCount + i]), 0, 255);
        }

        return output;
    }

    /// <summary>Executa MI-GAN amb canals RGB de vuit bits i una màscara de la zona coneguda.</summary>
    /// <param name="session">Sessió del model.</param>
    /// <param name="input">Píxels BGR seguits de la màscara de la zona a reconstruir.</param>
    /// <returns>Imatge reconstruïda en ordre BGR.</returns>
    private static byte[] RunMiGan(InferenceSession session, byte[] input)
    {
        byte[] image = new byte[3 * PixelCount];
        byte[] mask = new byte[PixelCount];
        for (int i = 0; i < PixelCount; i++)
        {
            image[i] = input[i * 3 + 2];
            image[PixelCount + i] = input[i * 3 + 1];
            image[2 * PixelCount + i] = input[i * 3];
            mask[i] = input[3 * PixelCount + i] == 0 ? (byte)255 : (byte)0;
        }

        using IDisposableReadOnlyCollection<DisposableNamedOnnxValue> result = session.Run(
        [
            NamedOnnxValue.CreateFromTensor("image", new DenseTensor<byte>(image, [1, 3, Size, Size])),
            NamedOnnxValue.CreateFromTensor("mask", new DenseTensor<byte>(mask, [1, 1, Size, Size]))
        ]);
        byte[] prediction = result.First().AsTensor<byte>().ToArray();
        if (prediction.Length != image.Length)
            throw new InvalidDataException("MI-GAN ha retornat una imatge d’una mida inesperada.");

        byte[] output = new byte[image.Length];
        for (int i = 0; i < PixelCount; i++)
        {
            output[i * 3] = prediction[2 * PixelCount + i];
            output[i * 3 + 1] = prediction[PixelCount + i];
            output[i * 3 + 2] = prediction[i];
        }

        return output;
    }

    #endregion Private Static Methods

    #region Public Static Methods

    /// <summary>Llegeix el context i la màscara rebuts i reconstrueix els píxels marcats.</summary>
    /// <param name="stream">Canal amb els píxels BGR seguits de la màscara binària.</param>
    /// <param name="model">Model de reconstrucció triat.</param>
    /// <returns>Context reconstruït en ordre BGR.</returns>
    public static byte[] Inpaint(Stream stream, InpaintingModel model)
    {
        byte[] input = new byte[4 * PixelCount];
        stream.ReadExactly(input);
        using SessionOptions options = new()
        {
            IntraOpNumThreads = Math.Min(4, Environment.ProcessorCount),
            LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR
        };
        using InferenceSession session = new(Path.Combine(AppContext.BaseDirectory, "Models", model.FileName), options);
        return model == InpaintingModel.MiGan ? RunMiGan(session, input) : RunLaMa(session, input);
    }

    #endregion Public Static Methods
}
