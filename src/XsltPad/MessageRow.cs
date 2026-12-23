using Avalonia.Media;
using XsltPad.Transformation;

namespace XsltPad;

/// <summary>A message as the message list shows it.</summary>
public sealed record MessageRow(TransformMessage Message)
{
    public string Text => Message.Text;

    public string Severity =>
        Message.Severity switch
        {
            MessageSeverity.Error => "Error",
            MessageSeverity.Warning => "Warning",
            _ => "Message",
        };

    // Readable on light and dark backgrounds.
    public IBrush SeverityBrush =>
        Message.Severity switch
        {
            MessageSeverity.Error => Brushes.IndianRed,
            MessageSeverity.Warning => Brushes.DarkOrange,
            _ => Brushes.SteelBlue,
        };

    public string Place
    {
        get
        {
            string document = Message.Source switch
            {
                MessageSource.Stylesheet => "XSLT",
                MessageSource.Input => "XML input",
                _ => "",
            };
            return Message.Line > 0 ? $"{document} line {Message.Line}".Trim() : document;
        }
    }
}
