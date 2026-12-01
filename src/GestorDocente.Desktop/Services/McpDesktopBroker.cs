using System.ComponentModel;
using System.Runtime.Versioning;
using System.Text.Json;
using GestorDocente.Application.Mcp;
using Signa.Mcp;

namespace GestorDocente.Desktop.Services;

internal sealed class McpDesktopBroker
{
    private readonly CancellationTokenSource stopping = new();
    private volatile string state = "Esperando al asistente · la conexión vence en 5 minutos";
    private volatile bool running = true;
    public McpAcademicSession Session { get; }
    public string State => state;
    public bool Running => running;
    public Task Completion { get; private set; } = Task.CompletedTask;

    private McpDesktopBroker(McpAcademicSession session) => Session = session;

    public static McpDesktopBroker Start(McpAcademicSession session, Action changed)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var channel = WindowsMcpChannel.Open();
        var broker = new McpDesktopBroker(session);
        broker.Completion = Task.Run(() => OperatingSystem.IsWindows() ? broker.RunAsync(channel, changed) : Task.CompletedTask);
        return broker;
    }

    public void Stop()
    {
        Session.Revoke();
        stopping.Cancel();
    }

    [SupportedOSPlatform("windows")]
    private async Task RunAsync(WindowsMcpChannel channel, Action changed)
    {
        try
        {
            using (channel)
            {
                await channel.AcceptAsync(stopping.Token);
                state = "Asistente conectado · solo para esta materia";
                changed();
                while (!stopping.IsCancellationRequested)
                {
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
                    deadline.CancelAfter(TimeSpan.FromMinutes(15));
                    var request = await McpWire.ReadAsync<McpWireRequest>(channel.Server, deadline.Token);
                    var oldPending = Session.Pending?.Id;
                    McpWireReply reply;
                    try { reply = Session.Invoke(request); }
                    catch (Exception error) when (error is IOException or System.Data.Common.DbException or JsonException)
                    { reply = McpWireReply.Fail("No se pudo consultar la materia. Revísala en SIGNA y reintenta."); }
                    if (oldPending != Session.Pending?.Id) changed();
                    deadline.CancelAfter(TimeSpan.FromSeconds(8));
                    await McpWire.WriteAsync(channel.Server, reply, deadline.Token);
                }
            }
        }
        catch (OperationCanceledException)
        {
            state = stopping.IsCancellationRequested ? "Sesión desactivada" : "La sesión venció";
        }
        catch (EndOfStreamException) { state = "El asistente se desconectó"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or Win32Exception)
        { state = "Se cerró el canal local. Puedes habilitar una nueva sesión."; }
        finally
        {
            Session.Revoke();
            running = false;
            changed();
        }
    }
}
