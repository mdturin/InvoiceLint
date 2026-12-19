namespace InvoiceLint.Api;

internal static class RequestBody
{
    /// <summary>Reads at most <paramref name="limit"/> bytes; null when the body is longer.</summary>
    /// <param name="declaredLength">The Content-Length, if any; only used to size the buffer.</param>
    public static async Task<byte[]?> ReadAsync(Stream body, int limit, long? declaredLength, CancellationToken ct)
    {
        using var collected = new MemoryStream(declaredLength is > 0 and var n && n <= limit ? (int)n : 0);
        var buffer = new byte[81920];
        int read;
        while ((read = await body.ReadAsync(buffer, ct)) > 0)
        {
            if (collected.Length + read > limit)
                return null;
            collected.Write(buffer, 0, read);
        }
        return collected.ToArray();
    }

    /// <summary>
    /// True when the first character after any byte-order mark and whitespace is <c>&lt;</c>.
    /// A cheap check that turns obvious mistakes (empty body, JSON, a PDF) into 400; whether the
    /// XML is well-formed is left to the validator, which reports it as a finding like KoSIT does.
    /// </summary>
    public static bool LooksLikeXml(ReadOnlySpan<byte> body)
    {
        foreach (var b in body)
        {
            switch (b)
            {
                case (byte)'<':
                    return true;
                // UTF-8 / UTF-16 byte-order marks, UTF-16's zero bytes, XML whitespace.
                case 0xEF or 0xBB or 0xBF or 0xFE or 0xFF or 0x00 or (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n':
                    continue;
                default:
                    return false;
            }
        }
        return false;
    }
}
