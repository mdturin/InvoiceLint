using InvoiceLint.Pdf;
using InvoiceLint.Rules;

namespace InvoiceLint;

public sealed class InvoiceValidatorOptions
{
    /// <summary>Inputs larger than this are rejected without being parsed. Default 10 MiB.</summary>
    public int MaxInputBytes { get; init; } = 10 * 1024 * 1024;

    /// <summary>The rule pack to use; defaults to the embedded KoSIT XRechnung configuration.</summary>
    public RulePack? RulePack { get; init; }

    /// <summary>
    /// Reads the invoice XML out of ZUGFeRD / Factur-X PDFs. Without one, PDF input is rejected with
    /// a <c>PDF_READER_MISSING</c> finding. Use <c>PdfPigAttachmentReader</c> from the
    /// <c>Mdturin.InvoiceLint.Pdf.PdfPig</c> package.
    /// </summary>
    public IPdfAttachmentReader? PdfAttachmentReader { get; init; }
}
