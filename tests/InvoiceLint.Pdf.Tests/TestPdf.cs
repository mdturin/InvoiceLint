using System.IO.Compression;
using System.Text;

namespace InvoiceLint.Pdf.Tests;

/// <summary>
/// Writes minimal ZUGFeRD-shaped PDFs (one blank page, files in the EmbeddedFiles name tree and in
/// the catalog's /AF array), so tests need no third-party sample files.
/// </summary>
public static class TestPdf
{
    public sealed record File(string Name, byte[] Content, bool Compress = false);

    public static byte[] With(params File[] files)
    {
        var objects = new List<byte[]>
        {
            Ascii(""), // 1: catalog, filled in below once the file objects have numbers
            Ascii("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>"),
            Ascii(""), // 4: EmbeddedFiles name tree, filled in below
        };
        var names = new StringBuilder();
        var specs = new List<int>();
        foreach (var file in files)
        {
            var spec = objects.Count + 1;
            var stream = spec + 1;
            specs.Add(spec);
            names.Append($"({file.Name}) {spec} 0 R ");
            objects.Add(Ascii($"<< /Type /Filespec /F ({file.Name}) /UF ({file.Name}) /AFRelationship /Alternative /EF << /F {stream} 0 R >> >>"));
            objects.Add(EmbeddedFileStream(file));
        }
        objects[0] = Ascii($"<< /Type /Catalog /Pages 2 0 R /Names << /EmbeddedFiles 4 0 R >> /AF [{string.Join(" ", specs.Select(s => $"{s} 0 R"))}] >>");
        objects[3] = Ascii($"<< /Names [{names}] >>");
        return Write(objects);
    }

    private static byte[] EmbeddedFileStream(File file)
    {
        var data = file.Compress ? Deflate(file.Content) : file.Content;
        var filter = file.Compress ? " /Filter /FlateDecode" : "";
        return [.. Ascii($"<< /Type /EmbeddedFile /Subtype /text#2Fxml{filter} /Length {data.Length} >>\nstream\n"), .. data, .. Ascii("\nendstream")];
    }

    private static byte[] Write(List<byte[]> objects)
    {
        using var pdf = new MemoryStream();
        pdf.Write(Ascii("%PDF-1.7\n"));
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(pdf.Position);
            pdf.Write(Ascii($"{i + 1} 0 obj\n"));
            pdf.Write(objects[i]);
            pdf.Write(Ascii("\nendobj\n"));
        }
        var xref = pdf.Position;
        var table = new StringBuilder($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
            table.Append($"{offset:D10} 00000 n \n");
        table.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        pdf.Write(Ascii(table.ToString()));
        return pdf.ToArray();
    }

    private static byte[] Deflate(byte[] data)
    {
        using var buffer = new MemoryStream();
        using (var zlib = new ZLibStream(buffer, CompressionLevel.Optimal))
            zlib.Write(data);
        return buffer.ToArray();
    }

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);
}
