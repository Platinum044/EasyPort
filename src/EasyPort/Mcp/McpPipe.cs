using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace EasyPort;

internal sealed class McpPipeException(int code, string message) : Exception(message)
{
    internal int Code { get; } = code;
}

// One request per connection. Only the UI process owns the hardware and settings.
internal sealed class McpPipe : IDisposable
{
    const int MaxBytes = 1024 * 1024;
    static readonly SecurityIdentifier User = WindowsIdentity.GetCurrent().User;
#if MOCK
    static readonly string Name=$"EasyPort.TestOnly.{User.Value}.{Process.GetCurrentProcess().SessionId}";
#else
    static readonly string Name = $"EasyPort.MCP.{User.Value}.{Process.GetCurrentProcess().SessionId}";
#endif
    NamedPipeServerStream server;
    readonly CancellationTokenSource stop = new();
    readonly Task listener;
    readonly Func<string, JsonElement, Task<JsonElement>> dispatch;

    internal McpPipe(Func<string, JsonElement, Task<JsonElement>> dispatch)
    {
        this.dispatch = dispatch;
        server = Open();
        listener = Task.Run(ListenAsync);
    }

    static NamedPipeServerStream Open()
    {
        var acl = new PipeSecurity();
        acl.SetOwner(User);
        // A same-account network logon is still remote. Deny the network SID explicitly.
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
                                              PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(User, PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(Name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, acl);
    }

    static async Task WriteAsync(Stream stream, object value, CancellationToken token)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(value);
        if (data.Length > MaxBytes)
            throw new InvalidDataException("MCP 消息超过 1 MiB。");
        await stream.WriteAsync(BitConverter.GetBytes(data.Length), token).ConfigureAwait(false);
        await stream.WriteAsync(data, token).ConfigureAwait(false);
    }

    static async Task<JsonElement> ReadAsync(Stream stream, CancellationToken token)
    {
        byte[] header = new byte[4];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        int size = BitConverter.ToInt32(header);
        if (size is < 1 or > MaxBytes)
            throw new InvalidDataException("MCP 消息长度无效。");
        byte[] data = new byte[size];
        await stream.ReadExactlyAsync(data, token).ConfigureAwait(false);
        return JsonSerializer.Deserialize<JsonElement>(data);
    }

    internal static async Task<JsonElement> SendAsync(string method, JsonElement parameters)
    {
        using var client = new NamedPipeClientStream(".", Name, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
        try
        {
            await client.ConnectAsync(1600).ConfigureAwait(false);
            await WriteAsync(client, new
            {
                method,
                parameters
            }, CancellationToken.None).ConfigureAwait(false);
            var reply = await ReadAsync(client, CancellationToken.None).ConfigureAwait(false);
            // Acknowledge the complete frame before the server calls Disconnect.
            await client.WriteAsync(new byte[] { 1 }).ConfigureAwait(false);
            if (reply.ValueKind == JsonValueKind.Object)
            {
                if (reply.TryGetProperty("result", out var result))
                    return result;
                if (reply.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number &&
                   code.TryGetInt32(out int number) && reply.TryGetProperty("message", out var message) &&
                   message.ValueKind == JsonValueKind.String)
                    throw new McpPipeException(number, message.GetString());
            }
            throw new McpPipeException(-32603, "EasyPort 响应格式无效。");
        }
        catch (TimeoutException)
        {
            throw new McpPipeException(-32603, "EasyPort 未连接或正在处理请求。请打开应用并启用 MCP。");
        }
        catch (InvalidDataException e) { throw new McpPipeException(-32602, e.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new McpPipeException(-32603, "无法与当前用户的 EasyPort 通信。");
        }
    }

    async Task<object> HandleAsync(CancellationToken token)
    {
        try
        {
            using var input = CancellationTokenSource.CreateLinkedTokenSource(token);
            input.CancelAfter(TimeSpan.FromSeconds(5));
            var request = await ReadAsync(server, input.Token);
            if (request.ValueKind != JsonValueKind.Object ||
               !request.TryGetProperty("method", out var method) || method.ValueKind != JsonValueKind.String ||
               method.GetString() is not ("tools/list" or "tools/call") ||
               !request.TryGetProperty("parameters", out var args) || args.ValueKind != JsonValueKind.Object)
                return new
                {
                    code = -32602,
                    message = "MCP 请求格式无效。"
                };
            token.ThrowIfCancellationRequested();
            // An interactive confirmation can outlast the read deadline.
            return new
            {
                result = await dispatch(method.GetString(), args).WaitAsync(token)
            };
        }
        catch (McpPipeException e) { return new { code = e.Code, message = e.Message }; }
        catch (Exception e) when (e is JsonException or InvalidDataException)
        {
            return new
            {
                code = -32602,
                message = "MCP 请求格式无效。"
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is not IOException)
        {
            Trace.TraceError("MCP request failed: {0}", ex);
            return new
            {
                code = -32603,
                message = "EasyPort 处理请求失败。"
            };
        }
    }

    async Task ListenAsync()
    {
        var token = stop.Token;
        while (!token.IsCancellationRequested)
        {
            bool accepted = false;
            try
            {
                await server.WaitForConnectionAsync(token);
                accepted = true;
                var reply = await HandleAsync(token);
                using var output = CancellationTokenSource.CreateLinkedTokenSource(token);
                output.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    await WriteAsync(server, reply, output.Token);
                }
                catch (InvalidDataException e) { await WriteAsync(server, new { code = -32603, message = e.Message }, output.Token); }
                await server.ReadExactlyAsync(new byte[1], output.Token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is IOException or OperationCanceledException)
            {
                Trace.TraceWarning("MCP connection closed: {0}", ex.Message);
                if (!accepted && !token.IsCancellationRequested)
                {
                    // A client can connect and exit before WaitForConnectionAsync
                    // completes. There is no connected .NET stream to disconnect.
                    server.Dispose();
                    server = Open();
                }
            }
            // IsConnected also becomes false on an abrupt disconnect. Windows
            // still requires DisconnectNamedPipe before this instance can listen again.
            finally { if (accepted) server.Disconnect(); }
        }
    }

    public void Dispose()
    {
        if (stop.IsCancellationRequested)
            return;
        stop.Cancel();
        try
        {
            listener.GetAwaiter().GetResult();
        }
        finally { server.Dispose(); stop.Dispose(); }
    }
}
