using System.IO.Compression;
using System.Text;

namespace InvoiceLint.Pdf.Tests;

/// <summary>
/// Writes minimal ZUGFeRD-shaped PDFs (one blank page, files in the EmbeddedFiles name tree and in
/// the catalog's /AF array), so tests need no third-party sample files.
/// </summary>
public static class TestPdf
{
    /// <summary>
    /// An embedded file. <paramref name="Deflated"/> means <paramref name="Content"/> is already zlib
    /// data; <paramref name="Filter"/> writes that /Filter name over raw content;
    /// <paramref name="DecodeParms"/> is written as the stream's /DecodeParms dictionary body;
    /// <paramref name="IndirectFilter"/> puts the /Filter name in an object of its own.
    /// </summary>
    public sealed record File(
        string Name,
        byte[] Content,
        bool Compress = false,
        bool Deflated = false,
        string? Filter = null,
        string? DecodeParms = null,
        bool IndirectFilter = false);

    /// <summary>
    /// Extra structure for <see cref="WithStructure"/>: entries for the catalog and its /Names
    /// dictionary, a replacement for the page tree root's /Kids and for the EmbeddedFiles root
    /// reference, and objects that are numbered from the first free number, which
    /// <see cref="Objects"/> is given.
    /// </summary>
    public sealed record Structure(
        string Catalog = "",
        string Names = "",
        string? PageKids = null,
        string? EmbeddedFiles = null,
        Func<int, IEnumerable<string>>? Objects = null);

    /// <summary>A classic PDF: every object top-level, a plain xref table.</summary>
    public static byte[] With(params File[] files) => WithStructure(new Structure(), files);

    /// <summary>A classic PDF with <paramref name="structure"/> added.</summary>
    public static byte[] WithStructure(Structure structure, params File[] files)
    {
        var objects = Objects(files, structure);
        AddExtraObjects(objects, structure);
        return WriteWithXrefTable([.. objects.Select(o => o.Body)]);
    }

    /// <summary>The number <see cref="Structure.Objects"/> starts from for these files.</summary>
    public static int FirstFreeObject(params File[] files) => 5 + files.Sum(f => f.IndirectFilter ? 3 : 2);

    /// <summary>
    /// The bodies of <paramref name="depth"/> name or page tree nodes, numbered from
    /// <paramref name="first"/>, each the only kid of the one before; the last has
    /// <paramref name="lastKids"/> as its kids. <paramref name="nodeEntries"/> goes in every node.
    /// </summary>
    public static IEnumerable<string> Chain(int first, int depth, string lastKids, string nodeEntries = "") =>
        Enumerable.Range(first, depth).Select(n =>
            $"<< {nodeEntries} /Kids [{(n == first + depth - 1 ? lastKids : $"{n + 1} 0 R")}] >>");

    /// <summary>
    /// A PDF 1.5 file as modern writers make it: the catalog, page tree, name tree and file
    /// specifications sit in a compressed object stream, found through a compressed xref stream
    /// (FlateDecode with the PNG Up predictor). <paramref name="objectStreamPadding"/> spaces are
    /// appended to the object stream, which is how a decompression bomb hides in the PDF's structure.
    /// </summary>
    public static byte[] WithObjectStream(long objectStreamPadding, params File[] files) =>
        WithObjectStream(objectStreamPadding, new Structure(), files);

    /// <summary>
    /// <see cref="WithObjectStream(long, File[])"/> with <paramref name="structure"/> added; its
    /// objects go into the object stream too.
    /// </summary>
    public static byte[] WithObjectStream(long objectStreamPadding, Structure structure, params File[] files)
    {
        var objects = Objects(files, structure);
        AddExtraObjects(objects, structure);
        var packed = objects.Where(o => !o.IsStream).ToList();
        var objStmNumber = objects.Count + 1;
        var xrefNumber = objects.Count + 2;

        // Object stream: "number offset" pairs, then the objects themselves.
        var header = new StringBuilder();
        using var bodies = new MemoryStream();
        foreach (var obj in packed)
        {
            header.Append($"{obj.Number} {bodies.Length} ");
            bodies.Write(obj.Body);
            bodies.WriteByte((byte)'\n');
        }
        var first = Encoding.ASCII.GetByteCount(header.ToString());
        var objStmData = Deflate([.. Ascii(header.ToString()), .. bodies.ToArray()], objectStreamPadding, (byte)' ');
        var objStm = Stream($"/Type /ObjStm /N {packed.Count} /First {first} /Filter /FlateDecode", objStmData);

        using var pdf = new MemoryStream();
        pdf.Write(Ascii("%PDF-1.7\n"));
        var offsets = new Dictionary<int, long>();
        foreach (var obj in objects.Where(o => o.IsStream))
            offsets[obj.Number] = WriteObject(pdf, obj.Number, obj.Body);
        offsets[objStmNumber] = WriteObject(pdf, objStmNumber, objStm);

        // Xref stream rows: type (1 byte), field 2 (4 bytes), field 3 (2 bytes).
        var xrefOffset = pdf.Position;
        offsets[xrefNumber] = xrefOffset;
        var rows = new List<byte[]> { Row(0, 0, 0xFFFF) };
        for (var n = 1; n <= xrefNumber; n++)
        {
            var index = packed.FindIndex(o => o.Number == n);
            rows.Add(index >= 0 ? Row(2, objStmNumber, index) : Row(1, offsets[n], 0));
        }
        var xref = Stream(
            $"/Type /XRef /Size {xrefNumber + 1} /W [1 4 2] /Root 1 0 R /Filter /FlateDecode /DecodeParms << /Predictor 12 /Columns 7 >>",
            Deflate(PngUp(rows), 0, 0));
        WriteObject(pdf, xrefNumber, xref);
        pdf.Write(Ascii($"startxref\n{xrefOffset}\n%%EOF\n"));
        return pdf.ToArray();
    }

    private static void AddExtraObjects(List<PdfObject> objects, Structure structure)
    {
        if (structure.Objects is not { } extra)
            return;
        var first = objects.Count + 1;
        objects.AddRange([.. extra(first).Select((body, i) => new PdfObject(first + i, Ascii(body), false))]);
    }

    /// <summary>A PDF from the Fixtures folder (see Fixtures/make_encrypted.py).</summary>
    public static byte[] Fixture(string name) =>
        System.IO.File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    /// <summary>zlib data that inflates to <paramref name="count"/> zero bytes: a flate bomb, about 1000:1.</summary>
    public static byte[] DeflatedZeros(long count) => Deflate([], count, 0);

    private sealed record PdfObject(int Number, byte[] Body, bool IsStream);

    private static List<PdfObject> Objects(File[] files, Structure structure)
    {
        var objects = new List<PdfObject>
        {
            new(1, [], false), // catalog, filled in below once the file objects have numbers
            new(2, Ascii($"<< /Type /Pages /Kids [{structure.PageKids ?? "3 0 R"}] /Count 1 >>"), false),
            new(3, Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>"), false),
            new(4, [], false), // EmbeddedFiles name tree, filled in below
        };
        var names = new StringBuilder();
        var specs = new List<int>();
        foreach (var file in files)
        {
            var spec = objects.Count + 1;
            var stream = spec + 1;
            specs.Add(spec);
            names.Append($"({file.Name}) {spec} 0 R ");
            objects.Add(new(spec, Ascii($"<< /Type /Filespec /F ({file.Name}) /UF ({file.Name}) /AFRelationship /Alternative /EF << /F {stream} 0 R >> >>"), false));
            objects.Add(new(stream, EmbeddedFileStream(file, filterObject: stream + 1), true));
            if (file.IndirectFilter)
                objects.Add(new(stream + 1, Ascii("/" + FilterName(file)), false));
        }
        objects[0] = objects[0] with { Body = Ascii($"<< /Type /Catalog /Pages 2 0 R /Names << /EmbeddedFiles {structure.EmbeddedFiles ?? "4 0 R"} {structure.Names} >> /AF [{string.Join(" ", specs.Select(s => $"{s} 0 R"))}] {structure.Catalog} >>") };
        objects[3] = objects[3] with { Body = Ascii($"<< /Names [{names}] >>") };
        return objects;
    }

    private static byte[] EmbeddedFileStream(File file, int filterObject)
    {
        var data = file.Compress ? Deflate(file.Content, 0, 0) : file.Content;
        var filter = FilterName(file) is not { } name ? ""
            : file.IndirectFilter ? $" /Filter {filterObject} 0 R"
            : $" /Filter /{name}";
        var parms = file.DecodeParms is { } p ? $" /DecodeParms << {p} >>" : "";
        return Stream($"/Type /EmbeddedFile /Subtype /text#2Fxml{filter}{parms}", data);
    }

    private static string? FilterName(File file) =>
        file.Filter ?? (file.Compress || file.Deflated ? "FlateDecode" : null);

    private static byte[] Stream(string dictionary, byte[] data) =>
        [.. Ascii($"<< {dictionary} /Length {data.Length} >>\nstream\n"), .. data, .. Ascii("\nendstream")];

    private static byte[] WriteWithXrefTable(List<byte[]> objects)
    {
        using var pdf = new MemoryStream();
        pdf.Write(Ascii("%PDF-1.7\n"));
        var offsets = objects.Select((body, i) => WriteObject(pdf, i + 1, body)).ToList();
        var xref = pdf.Position;
        var table = new StringBuilder($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
            table.Append($"{offset:D10} 00000 n \n");
        table.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        pdf.Write(Ascii(table.ToString()));
        return pdf.ToArray();
    }

    private static long WriteObject(MemoryStream pdf, int number, byte[] body)
    {
        var offset = pdf.Position;
        pdf.Write(Ascii($"{number} 0 obj\n"));
        pdf.Write(body);
        pdf.Write(Ascii("\nendobj\n"));
        return offset;
    }

    private static byte[] Row(int type, long field2, int field3) =>
        [(byte)type, (byte)(field2 >> 24), (byte)(field2 >> 16), (byte)(field2 >> 8), (byte)field2, (byte)(field3 >> 8), (byte)field3];

    // PNG "Up" predictor: each row starts with filter type 2 and stores the difference to the row above.
    private static byte[] PngUp(List<byte[]> rows)
    {
        var output = new List<byte>();
        var previous = new byte[rows[0].Length];
        foreach (var row in rows)
        {
            output.Add(2);
            output.AddRange(row.Select((b, i) => (byte)(b - previous[i])));
            previous = row;
        }
        return [.. output];
    }

    // zlib-compresses data followed by `padding` copies of `fill`, without holding the padding in memory.
    private static byte[] Deflate(byte[] data, long padding, byte fill)
    {
        using var buffer = new MemoryStream();
        using (var zlib = new ZLibStream(buffer, CompressionLevel.Optimal))
        {
            zlib.Write(data);
            var chunk = new byte[64 * 1024];
            Array.Fill(chunk, fill);
            for (var left = padding; left > 0; left -= chunk.Length)
                zlib.Write(chunk, 0, (int)Math.Min(chunk.Length, left));
        }
        return buffer.ToArray();
    }

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);
}
