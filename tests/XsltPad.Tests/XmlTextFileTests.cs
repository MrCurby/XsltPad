using System.Text;
using Xunit;

namespace XsltPad.Tests;

public sealed class XmlTextFileTests : IDisposable
{
    private readonly string path = Path.GetTempFileName();

    public void Dispose() => File.Delete(path);

    [Theory]
    [InlineData("<a>ü€</a>")]
    [InlineData("<?xml version=\"1.0\" encoding=\"UTF-8\"?><a>ü€</a>")]
    [InlineData("<?xml version=\"1.0\" encoding=\"UTF-16\"?><a>ü€</a>")]
    [InlineData("<?xml version='1.0' encoding='ISO-8859-1'?><a>ü</a>")]
    public async Task ReadsWhatItWrote(string text)
    {
        await XmlTextFile.WriteAsync(path, text);

        Assert.Equal(text, await XmlTextFile.ReadAsync(path));
    }

    [Fact]
    public async Task WritesDeclaredEncoding()
    {
        await XmlTextFile.WriteAsync(path, "<?xml version='1.0' encoding='ISO-8859-1'?><a>ü</a>");

        Assert.Contains((byte)0xFC, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task KeepsFileWhenEncodingLacksCharacter()
    {
        await File.WriteAllTextAsync(path, "old", TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<EncoderFallbackException>(() =>
            XmlTextFile.WriteAsync(path, "<?xml version='1.0' encoding='ISO-8859-1'?><a>€</a>")
        );
        Assert.Equal("old", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
    }
}
