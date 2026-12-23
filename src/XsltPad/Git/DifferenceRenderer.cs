using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace XsltPad.Git;

/// <summary>Colors added and removed lines.</summary>
public sealed class DifferenceRenderer : IBackgroundRenderer
{
    private static readonly IBrush AddedBrush = new SolidColorBrush(Color.Parse("#302EA66B"));
    private static readonly IBrush RemovedBrush = new SolidColorBrush(Color.Parse("#30E5484D"));
    private static readonly IBrush PlaceBrush = new SolidColorBrush(Color.Parse("#207F949C"));

    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        foreach (VisualLine visualLine in textView.VisualLines)
        {
            DocumentLine line = visualLine.FirstDocumentLine;
            IBrush? brush = line.Length == 0 ? null : textView.Document.GetCharAt(line.Offset) switch
            {
                '+' => AddedBrush,
                '-' => RemovedBrush,
                '@' => PlaceBrush,
                _ => null,
            };
            if (brush is not null)
            {
                double top = visualLine.VisualTop - textView.ScrollOffset.Y;
                drawingContext.FillRectangle(brush, new Rect(0, top, textView.Bounds.Width, visualLine.Height));
            }
        }
    }
}
