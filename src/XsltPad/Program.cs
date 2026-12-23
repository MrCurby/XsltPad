using System.Text;
using Avalonia;
using XsltPad.Transformation;

namespace XsltPad;

internal static class Program
{
    [STAThread]
    public static int Main(string[] arguments)
    {
        if (arguments is [TransformWorker.CommandLineArgument])
        {
            TransformWorker.Run();
            return 0;
        }

        // Makes encodings such as windows-1252 available for opening and saving files.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(arguments);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
