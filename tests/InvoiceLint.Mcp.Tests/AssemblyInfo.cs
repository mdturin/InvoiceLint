// One server (so one validator) for every test class, like production: two validators running at
// once in one process can hit #10.
[assembly: AssemblyFixture(typeof(InvoiceLint.Mcp.Tests.McpServerFixture))]
