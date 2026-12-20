using InvoiceLint;
using InvoiceLint.Mcp;

var builder = Host.CreateApplicationBuilder(args);
// stdout carries the MCP messages, so every log line goes to stderr.
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Services.AddInvoiceLintMcp().WithStdioServerTransport();

var host = builder.Build();
// Compile every stylesheet before the client's first call, so validate_invoice answers fast.
host.Services.GetRequiredService<InvoiceValidator>().WarmUp();
await host.RunAsync();
