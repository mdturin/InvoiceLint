using InvoiceLint.Pdf.PdfPig;

namespace InvoiceLint.Pdf.Tests;

public class PdfPigAttachmentReaderTests : PdfAttachmentReaderContract
{
    protected override IPdfAttachmentReader CreateReader() => new PdfPigAttachmentReader();
}
