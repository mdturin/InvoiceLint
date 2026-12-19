using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace InvoiceLint.Api.Tests;

/// <summary>Paths that TestServer cannot reach: it does not enforce Kestrel's body limit.</summary>
public class ValidateEndpointUnitTests(ApiFactory factory)
{
    private const int Limit = 1024;

    private InvoiceValidator Validator => (InvoiceValidator)factory.Services.GetService(typeof(InvoiceValidator))!;

    private async Task<int?> StatusOf(Stream body, long? contentLength)
    {
        var context = new DefaultHttpContext();
        context.Request.Body = body;
        context.Request.ContentLength = contentLength;

        var result = await ValidateEndpoint.HandleAsync(
            context.Request, Validator, Options.Create(new ApiOptions { MaxInputBytes = Limit }), TestContext.Current.CancellationToken);

        return (result as IStatusCodeHttpResult)?.StatusCode;
    }

    [Fact]
    public async Task DeclaredLengthOverTheLimit_413WithoutReadingTheBody()
    {
        var body = new ThrowingStream(new InvalidOperationException("body must not be read"));

        Assert.Equal(413, await StatusOf(body, Limit + 1));
    }

    [Fact]
    public async Task KestrelBodyLimitHit_413()
    {
        var body = new ThrowingStream(new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge));

        Assert.Equal(413, await StatusOf(body, null));
    }

    [Fact]
    public async Task ChunkedBodyOverTheLimit_413()
    {
        var body = new MemoryStream(Encoding.ASCII.GetBytes("<" + new string(' ', Limit)));

        Assert.Equal(413, await StatusOf(body, null));
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xFE, (byte)'<', 0x00 })] // UTF-16 LE
    [InlineData(new byte[] { 0xFE, 0xFF, 0x00, (byte)'<' })] // UTF-16 BE
    [InlineData(new byte[] { 0xEF, 0xBB, 0xBF, (byte)'<' })] // UTF-8
    public void LooksLikeXml_WithByteOrderMark_True(byte[] body)
    {
        Assert.True(RequestBody.LooksLikeXml(body));
    }

    private sealed class ThrowingStream(Exception exception) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw exception;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => throw exception;
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
