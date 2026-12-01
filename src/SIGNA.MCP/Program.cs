using System.Text.Json;
using GestorDocente.Application;
using GestorDocente.Application.Mcp;
using GestorDocente.Domain;
using GestorDocente.Infrastructure;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Signa.Mcp;

if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("Esta distribución de SIGNA MCP requiere Windows.");
    return 1;
}

var database = SignaLocalProfile.DatabasePath();
using var backups = new AutomaticBackupCoordinator(new AutomaticBackupWriter(new LocalBackupService(database)),
    () => new SqliteBackupPreferencesStore(database).LoadFolder());
using var serial = new SemaphoreSlim(1);
McpAcademicTools? academicTools = null;
var tools = ToolCatalog.Create();
var options = new McpServerOptions
{
    ServerInfo = new() { Name = "signa", Title = "SIGNA MCP Server", Version = typeof(ToolCatalog).Assembly.GetName().Version!.ToString(3) },
    Handlers = new()
    {
        ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult { Tools = tools.Values.ToArray() }),
        CallToolHandler = async (context, token) =>
        {
            if (context.Params is not { } request || !tools.ContainsKey(request.Name))
                return Failure("Herramienta no reconocida.");
            var arguments = JsonSerializer.SerializeToElement(request.Arguments ?? new Dictionary<string, JsonElement>(), McpWire.Json);
            if (!await serial.WaitAsync(TimeSpan.FromSeconds(3), token))
                return Failure("Hay otra operación de SIGNA en curso. Reintenta cuando termine.");
            try
            {
                token.ThrowIfCancellationRequested();
                if (!File.Exists(database)) return Failure("Abre SIGNA una vez para crear su perfil local en este equipo.");
                using var profile = SignaLocalProfile.AcquireOperation(database);
                academicTools ??= new(SqliteCatalogStore.OpenExisting(database, backups));
                var reply = await academicTools.InvokeAsync(new(request.Name, arguments));
                return reply.Success
                    ? new CallToolResult
                    {
                        StructuredContent = reply.Data,
                        Content = [new TextContentBlock { Text = reply.Data.GetRawText() }]
                    }
                    : Failure(reply.Error ?? "SIGNA no completó la solicitud.");
            }
            catch (AcademicValidationException ex) { return Failure(ex.Message); }
            catch (SqliteException ex)
            {
                Console.Error.WriteLine($"SIGNA MCP: SQLite respondió con el código {ex.SqliteErrorCode}.");
                return Failure("SQLite no completó la operación. Revisa el perfil o vuelve a consultar el destino antes de reintentar.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"SIGNA MCP: {ex.GetType().Name} al abrir el perfil.");
                return Failure("No se pudo acceder al perfil local de SIGNA. Verifica los permisos del usuario.");
            }
            finally { serial.Release(); }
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
finally
{
    await backups.StopAsync(flushPending: true);
    if (backups.LastError is not null)
        Console.Error.WriteLine("SIGNA MCP no pudo completar el respaldo automático al finalizar. Revisa la carpeta de respaldos en SIGNA.");
}

static CallToolResult Failure(string message) =>
    new() { IsError = true, Content = [new TextContentBlock { Text = message }] };
