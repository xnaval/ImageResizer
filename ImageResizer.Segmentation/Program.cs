using Microsoft.ML.OnnxRuntime;

namespace ImageResizer.Segmentation;

/// <summary>Executa els models locals de segmentació i reconstrucció amb CPU.</summary>
internal static class Program
{
    #region Private Static Methods

    /// <summary>Comprova un model, segmenta una imatge o reconstrueix una selecció.</summary>
    /// <param name="args">Ordre i identificador del model.</param>
    /// <returns>Codi zero si l’ordre es completa, o un codi diferent de zero si falla.</returns>
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 2)
                return 1;

            if (args[0] == "inpaint")
            {
                InpaintingModel? inpainter = args[1] == InpaintingModel.MiGan.Id ? InpaintingModel.MiGan
                    : args[1] == InpaintingModel.LaMa.Id ? InpaintingModel.LaMa : null;
                if (inpainter is null)
                    return 1;

                using Stream input = Console.OpenStandardInput();
                using Stream output = Console.OpenStandardOutput();
                output.Write(LocalInpainter.Inpaint(input, inpainter));
                return 0;
            }

            SegmentationModel? model = args[1] == SegmentationModel.Quick.Id ? SegmentationModel.Quick
                : args[1] == SegmentationModel.Detailed.Id ? SegmentationModel.Detailed : null;
            if (model is null)
                return 1;

            if (args[0] == "probe")
            {
                using InferenceSession session = LocalSegmenter.CreateSession(model);
                return 0;
            }

            if (args[0] == "extract")
            {
                using Stream input = Console.OpenStandardInput();
                (int size, byte[] coverage) = LocalSegmenter.Extract(input, model);
                using BinaryWriter output = new(Console.OpenStandardOutput());
                output.Write(size);
                output.Write(size);
                output.Write(coverage);
                return 0;
            }

            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    #endregion Private Static Methods
}
