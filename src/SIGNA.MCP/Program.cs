using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Signa.Mcp;

if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("La prueba de concepto de SIGNA MCP requiere Windows.");
    return 1;
}

using var bridge = new McpBridge();
var tools = ToolCatalog.Create();
var options = new McpServerOptions
{
    ServerInfo = new() { Name = "signa", Title = "SIGNA MCP Server", Version = "0.1.0" },
    Handlers = new()
    {
        ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult { Tools = tools.Values.ToArray() }),
        CallToolHandler = async (context, token) =>
        {
            if (!OperatingSystem.IsWindows()) return Failure("SIGNA MCP requiere Windows.");
            if (context.Params is not { } request || !tools.ContainsKey(request.Name))
                return Failure("Herramienta no reconocida.");
            var arguments = JsonSerializer.SerializeToElement(request.Arguments ?? new Dictionary<string, JsonElement>(), McpWire.Json);
            var reply = await bridge.CallAsync(new(McpWire.Version, request.Name, arguments), token);
            return reply.Success
                ? new CallToolResult
                {
                    StructuredContent = reply.Data,
                    Content = [new TextContentBlock { Text = reply.Data.GetRawText() }]
                }
                : Failure(reply.Error ?? "SIGNA no completó la solicitud.");
        }
    }
};

try
{
    await using var server = McpServer.Create(
        new StreamServerTransport(new BoundedStdin(Console.OpenStandardInput()), Console.OpenStandardOutput(), "signa"), options);
    await server.RunAsync();
    return 0;
}
catch (Exception ex) when (ex is IOException or JsonException)
{
    Console.Error.WriteLine("SIGNA MCP cerró la conexión por una entrada inválida o interrumpida.");
    return 1;
}

static CallToolResult Failure(string message) =>
    new() { IsError = true, Content = [new TextContentBlock { Text = message }] };
