using System.Windows;
using System.Windows.Media;

namespace ImageResizer
{
    /// <summary>Identifica la forma que es dibuixa amb l’eina Repara.</summary>
    internal enum RepairShape { Rectangle, Ellipse, Freehand }

    /// <summary>Representa una selecció de l’eina Repara en coordenades de la imatge.</summary>
    /// <param name="Bounds">Rectangle de píxels que conté la selecció.</param>
    /// <param name="Mask">Contorn tancat, o <see langword="null"/> per seleccionar tot el rectangle.</param>
    internal sealed record RepairSelection(Int32Rect Bounds, Geometry? Mask);
}
