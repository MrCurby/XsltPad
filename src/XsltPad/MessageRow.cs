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

    public bool IsError => Message.Severity == MessageSeverity.Error;

    public bool IsWarning => Message.Severity == MessageSeverity.Warning;

    public bool IsInformation => Message.Severity == MessageSeverity.Information;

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
