namespace InvoiceLint.Pdf.PdfPig;

/// <summary>
/// How many bytes may still be decompressed. One budget covers the PDF's structure (object and
/// xref streams); each embedded file read gets its own.
/// </summary>
internal sealed class DecodeBudget(int maxBytes)
{
    private long _used;

    public long Remaining => maxBytes - _used;

    /// <summary>True once more than the budget was charged (not when a filter was refused).</summary>
    public bool IsExceeded => _used > maxBytes;

    /// <summary>
    /// Why decoding was stopped, once it was. PdfPig catches some exceptions while it repairs a PDF,
    /// so the reader checks this after PdfPig returns instead of relying on the exception alone.
    /// </summary>
    public string? Problem { get; private set; }

    public void Charge(long bytes)
    {
        _used += bytes;
        if (_used > maxBytes)
            Stop($"The PDF's streams decompress to more than {maxBytes} bytes, the limit (MaxInputBytes).");
    }

    /// <summary>Records the problem and throws <see cref="DecodeStoppedException"/>.</summary>
    public void Stop(string problem)
    {
        Problem ??= problem;
        throw new DecodeStoppedException(this, problem);
    }
}

/// <summary>Thrown when a <see cref="DecodeBudget"/> stops decoding.</summary>
internal sealed class DecodeStoppedException(DecodeBudget budget, string message) : Exception(message)
{
    public DecodeBudget Budget { get; } = budget;
}
