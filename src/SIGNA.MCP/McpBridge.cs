using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text.Json;

namespace Signa.Mcp;

[SupportedOSPlatform("windows")]
internal sealed class McpBridge : IDisposable
{
    private readonly SemaphoreSlim singleCall = new(1);
    private NamedPipeClientStream? pipe;

    public async Task<McpWireReply> CallAsync(McpWireRequest request, CancellationToken cancellationToken)
    {
        if (!await singleCall.WaitAsync(0, cancellationToken))
            return McpWireReply.Fail("Hay otra consulta en curso. Reintenta cuando termine.");
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(8));
            pipe ??= await WindowsMcpChannel.ConnectAsync(deadline.Token);
            await McpWire.WriteAsync(pipe, request, deadline.Token);
            return await McpWire.ReadAsync<McpWireReply>(pipe, deadline.Token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
            OperationCanceledException or InvalidDataException)
        {
            pipe?.Dispose();
            pipe = null;
            cancellationToken.ThrowIfCancellationRequested();
            return McpWireReply.Fail("SIGNA no está conectado. Abre la materia en SIGNA y habilita una nueva sesión desde SIGNA MCP.");
        }
        finally { singleCall.Release(); }
    }

    public void Dispose()
    {
        pipe?.Dispose();
        singleCall.Dispose();
    }
}
