using XsltPad.Transformation;

namespace XsltPad;

/// <summary>A stylesheet parameter with the value that the user typed for it.</summary>
public sealed class ParameterRow(StylesheetParameter parameter, string value)
{
    public StylesheetParameter Parameter => parameter;

    public string Value { get; set; } = value;
}
