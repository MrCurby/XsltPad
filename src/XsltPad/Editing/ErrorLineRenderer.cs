using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Rendering;

namespace XsltPad.Editing;

/// <summary>Colors the lines that have an error.</summary>
public sealed class ErrorLineRenderer : IBackgroundRenderer
{
    private static readonly IBrush LineBrush = new SolidColorBrush(Color.Parse("#28E5484D"));
    private static readonly IBrush MarkBrush = new SolidColorBrush(Color.Parse("#E5484D"));

    public IReadOnlySet<int> LineNumbers { get; set; } = new HashSet<int>();

    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        foreach (VisualLine visualLine in textView.VisualLines)
        {
            if (!LineNumbers.Contains(visualLine.FirstDocumentLine.LineNumber))
            {
                continue;
            }

            double top = visualLine.VisualTop - textView.ScrollOffset.Y;
            drawingContext.FillRectangle(LineBrush, new Rect(0, top, textView.Bounds.Width, visualLine.Height));
            drawingContext.FillRectangle(MarkBrush, new Rect(0, top, 3, visualLine.Height));
        }
    }
}
