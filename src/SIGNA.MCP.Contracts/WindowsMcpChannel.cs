using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Signa.Mcp;

/// <summary>User-scoped rendezvous for a single desktop session. No TCP listener.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsMcpChannel : IDisposable
{
    private const string Prefix = "SIGNA.MCP.";
    private const string PairFile = "pair.json";
    private readonly FileStream lease;
    private readonly string descriptor;
    private readonly byte[] token;
    public NamedPipeServerStream Server { get; }

    private WindowsMcpChannel(FileStream lease, string descriptor, byte[] token, NamedPipeServerStream server)
    {
        this.lease = lease;
        this.descriptor = descriptor;
        this.token = token;
        Server = server;
    }

    private sealed record Pairing(int Version, string Pipe, byte[] Token, DateTimeOffset ExpiresAt);

    private static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SIGNA.MCP");

    public static WindowsMcpChannel Open(string? directory = null)
    {
        directory ??= DefaultDirectory;
        var sid = UserSid();
        var info = new DirectoryInfo(directory);
        var security = new DirectorySecurity();
        security.SetOwner(sid);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new(sid, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        info.Create(security);
        CheckDirectory(info, sid);
        var leasePath = Path.Combine(directory, "session.lock");
        RejectLink(leasePath);
        var lease = new FileStream(leasePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var descriptor = Path.Combine(directory, PairFile);
        var temp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        var name = Prefix + Guid.NewGuid().ToString("N");
        var token = RandomNumberGenerator.GetBytes(32);
        NamedPipeServerStream? server = null;
        try
        {
            server = CreateLocalPipe(name, sid);
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(
                new Pairing(McpWire.Version, name, token, DateTimeOffset.UtcNow.AddMinutes(5)), McpWire.Json));
            RejectLink(descriptor);
            File.Move(temp, descriptor, overwrite: true);
            return new(lease, descriptor, token, server);
        }
        catch
        {
            server?.Dispose();
            lease.Dispose();
            CryptographicOperations.ZeroMemory(token);
            File.Delete(temp);
            throw;
        }
    }

    public async Task AcceptAsync(CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(5));
        await Server.WaitForConnectionAsync(deadline.Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        var first = new byte[32];
        await Server.ReadExactlyAsync(first, deadline.Token);
        var second = RandomNumberGenerator.GetBytes(32);
        await Server.WriteAsync(second, deadline.Token);
        await Server.WriteAsync(Proof(token, 1, first, second), deadline.Token);
        await Server.FlushAsync(deadline.Token);
        await CheckProofAsync(Server, Proof(token, 2, first, second), deadline.Token);
        File.Delete(descriptor);
    }

    public static async Task<NamedPipeClientStream> ConnectAsync(CancellationToken cancellationToken, string? directory = null)
    {
        directory ??= DefaultDirectory;
        CheckDirectory(new(directory), UserSid());
        var descriptor = Path.Combine(directory, PairFile);
        RejectLink(descriptor);
        Pairing pairing;
        using (var file = new FileStream(descriptor, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            var size = file.Length;
            if (size is < 1 or > 1024) throw new InvalidDataException();
            var payload = new byte[(int)size];
            await file.ReadExactlyAsync(payload, cancellationToken);
            try { pairing = JsonSerializer.Deserialize<Pairing>(payload, McpWire.Json) ?? throw new InvalidDataException(); }
            finally { CryptographicOperations.ZeroMemory(payload); }
        }

        try
        {
            if (pairing.Version != McpWire.Version || pairing.ExpiresAt <= DateTimeOffset.UtcNow || pairing.Token is not { Length: 32 } ||
                pairing.Pipe is not { Length: 42 } name || !name.StartsWith(Prefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(name[Prefix.Length..], "N", out _))
                throw new InvalidDataException();
            var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
                TokenImpersonationLevel.Identification);
            try
            {
                await pipe.ConnectAsync(cancellationToken);
                var first = RandomNumberGenerator.GetBytes(32);
                await pipe.WriteAsync(first, cancellationToken);
                await pipe.FlushAsync(cancellationToken);
                var second = new byte[32];
                await pipe.ReadExactlyAsync(second, cancellationToken);
                await CheckProofAsync(pipe, Proof(pairing.Token, 1, first, second), cancellationToken);
                await pipe.WriteAsync(Proof(pairing.Token, 2, first, second), cancellationToken);
                await pipe.FlushAsync(cancellationToken);
                return pipe;
            }
            catch { await pipe.DisposeAsync(); throw; }
        }
        finally { if (pairing.Token is not null) CryptographicOperations.ZeroMemory(pairing.Token); }
    }

    private static SecurityIdentifier UserSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User ?? throw new UnauthorizedAccessException();
    }

    private static void CheckDirectory(DirectoryInfo directory, SecurityIdentifier sid)
    {
        if (!directory.Exists || directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new DirectoryNotFoundException();
        var acl = directory.GetAccessControl();
        if (!sid.Equals(acl.GetOwner(typeof(SecurityIdentifier))) || !acl.AreAccessRulesProtected ||
            acl.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>().Any(rule => !sid.Equals(rule.IdentityReference)))
            throw new UnauthorizedAccessException();
    }

    private static void RejectLink(string path)
    {
        try
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new UnauthorizedAccessException();
        }
        catch (FileNotFoundException) { }
    }

    private static byte[] Proof(byte[] key, byte role, byte[] first, byte[] second)
    {
        Span<byte> message = stackalloc byte[65];
        message[0] = role;
        first.CopyTo(message[1..33]);
        second.CopyTo(message[33..]);
        return HMACSHA256.HashData(key, message);
    }

    private static async Task CheckProofAsync(Stream stream, byte[] expected, CancellationToken cancellationToken)
    {
        var actual = new byte[32];
        await stream.ReadExactlyAsync(actual, cancellationToken);
        if (!CryptographicOperations.FixedTimeEquals(actual, expected)) throw new UnauthorizedAccessException();
    }

    public void Dispose()
    {
        Server.Dispose();
        try { File.Delete(descriptor); }
        finally { CryptographicOperations.ZeroMemory(token); lease.Dispose(); }
    }

    private static NamedPipeServerStream CreateLocalPipe(string name, SecurityIdentifier sid)
    {
        const uint firstOverlappedDuplex = 0x40080003;
        const uint rejectRemoteClients = 0x00000008;
        if (!ConvertStringSecurityDescriptorToSecurityDescriptor($"O:{sid.Value}D:P(A;;GA;;;{sid.Value})", 1, out var acl, 0))
            throw new Win32Exception();
        try
        {
            var attributes = new SecurityAttributes { Size = Marshal.SizeOf<SecurityAttributes>(), Descriptor = acl };
            var handle = CreateNamedPipe(@"\\.\pipe\" + name, firstOverlappedDuplex, rejectRemoteClients, 1, 65536, 65536, 0, ref attributes);
            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new Win32Exception(error);
            }
            try { return new(PipeDirection.InOut, isAsync: true, isConnected: false, handle); }
            catch { handle.Dispose(); throw; }
        }
        finally { _ = LocalFree(acl); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Size;
        public IntPtr Descriptor;
        public int Inherit;
    }

    [DllImport("advapi32.dll", EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string sddl, uint revision, out IntPtr descriptor, IntPtr size);

    [DllImport("kernel32.dll", EntryPoint = "CreateNamedPipeW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafePipeHandle CreateNamedPipe(string name, uint openMode, uint pipeMode, uint maxInstances,
        uint outBuffer, uint inBuffer, uint timeout, ref SecurityAttributes attributes);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
