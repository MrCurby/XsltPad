using java.util.function;
using javax.xml.transform.stream;
using net.sf.saxon.lib;
using net.sf.saxon.s9api;

namespace XsltPad.Transformation;

/// <summary>Runs stylesheets and XPath expressions with Saxon in the current process.</summary>
public static class SaxonTransformer
{
    // Addresses for documents that are not saved yet, so that errors can still be matched to them.
    private const string UnsavedStylesheetAddress = "xsltpad:/stylesheet.xsl";
    private const string UnsavedInputAddress = "xsltpad:/input.xml";

    private const int MaximumXPathItems = 1000;

    private static readonly Processor SharedProcessor = new(false);

    public static TransformResult Transform(TransformRequest request)
    {
        string stylesheetAddress = AddressOf(request.StylesheetPath, UnsavedStylesheetAddress);
        string inputAddress = AddressOf(request.InputPath, UnsavedInputAddress);
        var messages = new MessageCollector(stylesheetAddress, inputAddress);

        try
        {
            XsltCompiler compiler = SharedProcessor.newXsltCompiler();
            compiler.setErrorReporter(messages);
            XsltExecutable executable = compiler.compile(SourceOf(request.Stylesheet, stylesheetAddress));

            Xslt30Transformer transformer = executable.load30();
            transformer.setErrorReporter(messages);
            transformer.setMessageHandler(messages);
            transformer.setStylesheetParameters(ToSaxonParameters(request.Parameters));

            var writer = new java.io.StringWriter();
            Serializer serializer = transformer.newSerializer(writer);
            transformer.transform(SourceOf(request.Input, inputAddress), serializer);
            return new TransformResult(writer.toString(), messages.Messages);
        }
        catch (SaxonApiException exception)
        {
            // Usually Saxon has already reported the error in more detail.
            if (!messages.HasErrors)
            {
                messages.AddError(exception);
            }

            return new TransformResult(null, messages.Messages);
        }
    }

    public static XPathResult Evaluate(XPathRequest request)
    {
        try
        {
            XPathCompiler compiler = SharedProcessor.newXPathCompiler();
            compiler.declareNamespace("", request.DefaultNamespace);
            foreach (var (prefix, address) in request.Namespaces)
            {
                compiler.declareNamespace(prefix, address);
            }

            XdmNode input = SharedProcessor
                .newDocumentBuilder()
                .build(SourceOf(request.Input, AddressOf(request.InputPath, UnsavedInputAddress)));
            XdmValue value = compiler.evaluate(request.Expression, input);
            var items = new List<string>();
            for (int index = 0; index < Math.Min(value.size(), MaximumXPathItems); index++)
            {
                items.Add(value.itemAt(index).toString());
            }

            return new XPathResult(items, value.size(), null);
        }
        catch (SaxonApiException exception)
        {
            return new XPathResult([], 0, exception.getMessage());
        }
    }

    // Untyped, so that Saxon converts the values to the declared types of the parameters.
    private static java.util.Map ToSaxonParameters(IReadOnlyDictionary<string, string>? parameters)
    {
        var saxonParameters = new java.util.HashMap();
        foreach (var (name, value) in parameters ?? new Dictionary<string, string>())
        {
            saxonParameters.put(QName.fromClarkName(name), new XdmAtomicValue(value, ItemType.UNTYPED_ATOMIC));
        }

        return saxonParameters;
    }

    private static string AddressOf(string? path, string unsavedAddress) =>
        path is null ? unsavedAddress : new Uri(path).AbsoluteUri;

    private static StreamSource SourceOf(string text, string address) =>
        new(new java.io.StringReader(text), address);

    private sealed class MessageCollector(string stylesheetAddress, string inputAddress)
        : ErrorReporter,
            Consumer
    {
        private readonly List<TransformMessage> messages = [];

        public IReadOnlyList<TransformMessage> Messages => messages;

        public bool HasErrors => messages.Any(message => message.Severity == MessageSeverity.Error);

        /// <summary>Called by Saxon for errors and warnings.</summary>
        public void report(XmlProcessingError error)
        {
            string? code = error.getErrorCode()?.getLocalName();
            string text = code is null ? error.getMessage() : $"{code}: {error.getMessage()}";
            Add(error.isWarning() ? MessageSeverity.Warning : MessageSeverity.Error, error.getLocation(), text);
        }

        /// <summary>Called by Saxon for xsl:message.</summary>
        public void accept(object message)
        {
            var saxonMessage = (Message)message;
            Add(MessageSeverity.Information, saxonMessage.getLocation(), saxonMessage.getStringValue());
        }

        public Consumer andThen(Consumer next) => throw new NotSupportedException();

        public void AddError(SaxonApiException exception) =>
            messages.Add(
                new TransformMessage(
                    MessageSeverity.Error,
                    SourceAt(exception.getSystemId()),
                    Math.Max(exception.getLineNumber(), 0),
                    0,
                    exception.getMessage()
                )
            );

        private void Add(MessageSeverity severity, Location? location, string text) =>
            messages.Add(
                new TransformMessage(
                    severity,
                    SourceAt(location?.getSystemId()),
                    Math.Max(location?.getLineNumber() ?? 0, 0),
                    Math.Max(location?.getColumnNumber() ?? 0, 0),
                    text
                )
            );

        private MessageSource SourceAt(string? address) =>
            address == stylesheetAddress ? MessageSource.Stylesheet
            : address == inputAddress ? MessageSource.Input
            : MessageSource.Other;
    }
}
