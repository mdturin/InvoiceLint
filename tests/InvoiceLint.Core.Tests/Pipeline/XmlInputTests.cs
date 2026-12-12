using System.Diagnostics;
using InvoiceLint.Pipeline;
using Saxon.Api;

namespace InvoiceLint.Tests.Pipeline;

public class XmlInputTests
{
    private static readonly Processor Processor = new(false);

    [Fact]
    public void Load_ValidXml_HasNodeAndNoErrors()
    {
        var doc = XmlInput.Load(TestInvoices.UblSample(), Processor);

        Assert.NotNull(doc.Node);
        Assert.Empty(doc.WellformednessErrors);
    }

    [Fact]
    public void Load_Malformed_ReturnsFatalErrorWithRow()
    {
        var doc = XmlInput.Load(TestInvoices.Utf8("<a>\n<b></a>"), Processor);

        Assert.Null(doc.Node);
        var error = Assert.Single(doc.WellformednessErrors);
        Assert.Equal(XmlSeverity.FatalError, error.Severity);
        Assert.Equal(2, error.Row);
    }

    [Fact]
    public void Load_DoctypeWithEntity_RejectedWithoutResolving()
    {
        const string billionLaughs = """
            <?xml version="1.0"?>
            <!DOCTYPE lolz [
              <!ENTITY lol "lol">
              <!ENTITY lol2 "&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;">
              <!ENTITY lol3 "&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;">
              <!ENTITY lol4 "&lol3;&lol3;&lol3;&lol3;&lol3;&lol3;&lol3;&lol3;&lol3;&lol3;">
              <!ENTITY lol5 "&lol4;&lol4;&lol4;&lol4;&lol4;&lol4;&lol4;&lol4;&lol4;&lol4;">
              <!ENTITY lol6 "&lol5;&lol5;&lol5;&lol5;&lol5;&lol5;&lol5;&lol5;&lol5;&lol5;">
              <!ENTITY lol7 "&lol6;&lol6;&lol6;&lol6;&lol6;&lol6;&lol6;&lol6;&lol6;&lol6;">
              <!ENTITY lol8 "&lol7;&lol7;&lol7;&lol7;&lol7;&lol7;&lol7;&lol7;&lol7;&lol7;">
              <!ENTITY lol9 "&lol8;&lol8;&lol8;&lol8;&lol8;&lol8;&lol8;&lol8;&lol8;&lol8;">
            ]>
            <lolz>&lol9;</lolz>
            """;
        var watch = Stopwatch.StartNew();

        var doc = XmlInput.Load(TestInvoices.Utf8(billionLaughs), Processor);

        Assert.Null(doc.Node);
        Assert.Single(doc.WellformednessErrors);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"took {watch.Elapsed}");
    }

    [Fact]
    public void Load_ExternalEntity_RejectedWithoutResolving()
    {
        const string xxe = """<!DOCTYPE a [<!ENTITY x SYSTEM "file:///c:/windows/win.ini">]><a>&x;</a>""";

        var doc = XmlInput.Load(TestInvoices.Utf8(xxe), Processor);

        Assert.Null(doc.Node);
        Assert.NotEmpty(doc.WellformednessErrors);
        Assert.DoesNotContain(doc.WellformednessErrors, e => e.Message.Contains("[fonts]"));
    }
}
