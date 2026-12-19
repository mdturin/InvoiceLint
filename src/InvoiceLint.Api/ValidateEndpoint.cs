using Microsoft.Extensions.Options;

namespace InvoiceLint.Api;

internal static class ValidateEndpoint
{
    /// <summary>The JSON body of a 200 response: the validation result without the raw KoSIT report.</summary>
    internal sealed record Response(bool IsAccepted, string? ScenarioName, string RulePackVersion, IReadOnlyList<Finding> Findings)
    {
        public static Response From(ValidationResult r) => new(r.IsAccepted, r.ScenarioName, r.RulePackVersion, r.Findings);
    }

    public static async Task<IResult> HandleAsync(
        HttpRequest request, InvoiceValidator validator, IOptions<ApiOptions> options, CancellationToken ct)
    {
        var limit = options.Value.MaxInputBytes;
        // A declared length over the limit is refused before any byte is read.
        if (request.ContentLength > limit)
            return TooLarge(limit);

        byte[]? body;
        try
        {
            body = await RequestBody.ReadAsync(request.Body, limit, request.ContentLength, ct);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            body = null; // Kestrel's own body limit hit first.
        }

        if (body is null)
            return TooLarge(limit);
        if (!RequestBody.LooksLikeXml(body))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Not an XML invoice",
                detail: "Send the invoice XML (UBL or CII) as the request body.");
        }

        // Validation is CPU-bound and synchronous; one shared validator serves all requests.
        return Results.Ok(Response.From(validator.Validate(body)));
    }

    private static IResult TooLarge(int limit) => Results.Problem(
        statusCode: StatusCodes.Status413PayloadTooLarge,
        title: "Invoice too large",
        detail: $"The request body is larger than {limit} bytes.");
}
