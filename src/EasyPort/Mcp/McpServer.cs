using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EasyPort;

// The stdio process has no monitor handles. The GUI checks the current permissions
// for each tools/list and tools/call request, including already connected clients.
internal static class McpServer
{
    const string Modern = "2026-07-28";
    const string VersionKey = "io.modelcontextprotocol/protocolVersion";
    static readonly string[] Legacy = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];
    static readonly string[] Versions = [Modern, .. Legacy];
    static readonly object Info = new { name = "EasyPort", version = typeof(McpServer).Assembly.GetName().Version.ToString(3) };
    static readonly object Capabilities = new { tools = new { } };
    static readonly JsonElement Empty = JsonSerializer.SerializeToElement(new { });
    static readonly JsonDocumentOptions ParseOptions = new() { AllowDuplicateProperties = false };

    internal static int Run()
    {
        try
        {
            var utf8 = new UTF8Encoding(false, true);
            using var input = new StreamReader(Console.OpenStandardInput(), utf8, false);
            using var output = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true, NewLine = "\n" };
            bool initialized = false;
            while (input.ReadLine() is string line)
            {
                try
                {
                    if (utf8.GetByteCount(line) > 1024 * 1024)
                    {
                        output.WriteLine(JsonSerializer.Serialize(Error(null, -32600, "MCP 消息超过 1 MiB。")));
                        continue;
                    }
                    using var doc = JsonDocument.Parse(line, ParseOptions);
                    var response = Handle(doc.RootElement, ref initialized);
                    if (response != null)
                        output.WriteLine(JsonSerializer.Serialize(response));
                }
                catch (JsonException) { output.WriteLine(JsonSerializer.Serialize(Error(null, -32700, "Parse error"))); }
                // JsonDocument defers decoding escaped UTF-16 until properties are accessed.
                catch (InvalidOperationException) { output.WriteLine(JsonSerializer.Serialize(Error(null, -32600, "Invalid Request"))); }
            }
            return 0;
        }
        catch (Exception e) when (e is IOException or DecoderFallbackException)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }

    static object Error(object id, int code, string message, object data = null) =>
        new
        {
            jsonrpc = "2.0",
            id,
            error = new
            {
                code,
                message,
                data
            }
        };

    static bool Has(JsonElement obj, string key, JsonValueKind kind) =>
        obj.TryGetProperty(key, out var value) && value.ValueKind == kind;

    static object Handle(JsonElement request, ref bool initialized)
    {
        if (request.ValueKind != JsonValueKind.Object || !Has(request, "jsonrpc", JsonValueKind.String) ||
           request.GetProperty("jsonrpc").GetString() != "2.0" || !Has(request, "method", JsonValueKind.String))
            return Error(null, -32600, "Invalid Request");

        // Notifications, including notifications/initialized, have no response
        // and must never dispatch a tool as a side effect.
        if (!request.TryGetProperty("id", out var id))
            return null;
        if (id.ValueKind != JsonValueKind.String && (id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out _)))
            return Error(null, -32600, "Invalid request ID");
        object Ok(object result) => new
        {
            jsonrpc = "2.0",
            id,
            result
        };
        var method = request.GetProperty("method").GetString();
        var args = request.TryGetProperty("params", out var supplied) ? supplied : Empty;
        if (args.ValueKind != JsonValueKind.Object)
            return Error(id, -32602, "Invalid params");

        if (method == "initialize")
        {
            if (initialized)
                return Error(id, -32600, "Already initialized");
            if (!Has(args, "protocolVersion", JsonValueKind.String) || !Has(args, "capabilities", JsonValueKind.Object) ||
               !Has(args, "clientInfo", JsonValueKind.Object))
                return Error(id, -32602, "Expected protocolVersion, capabilities and clientInfo");
            var version = args.GetProperty("protocolVersion").GetString();
            initialized = true;
            return Ok(new
            {
                protocolVersion = Array.IndexOf(Legacy, version) >= 0 ? version : Legacy[0],
                capabilities = Capabilities,
                serverInfo = Info
            });
        }

        bool modern = Has(args, "_meta", JsonValueKind.Object) && args.GetProperty("_meta").TryGetProperty(VersionKey, out _);
        if (modern)
        {
            var meta = args.GetProperty("_meta");
            if (!Has(meta, VersionKey, JsonValueKind.String))
                return Error(id, -32602, "Invalid protocol version");
            var requested = meta.GetProperty(VersionKey).GetString();
            if (requested != Modern)
                return Error(id, -32022, "Unsupported protocol version",
                new
                {
                    supported = Versions,
                    requested
                });
            if (!Has(meta, "io.modelcontextprotocol/clientCapabilities", JsonValueKind.Object))
                return Error(id, -32602, "Missing client capabilities");
            if (method == "server/discover")
                return Ok(new
                {
                    resultType = "complete",
                    supportedVersions = Versions,
                    capabilities = Capabilities,
                    ttlMs = 0,
                    cacheScope = "private",
                    _meta = new Dictionary<string, object> { ["io.modelcontextprotocol/serverInfo"] = Info }
                });
        }
        if (method == "ping")
            return Ok(modern ? new
            {
                resultType = "complete"
            } : Empty);
        if (method is not ("tools/list" or "tools/call"))
            return Error(id, -32601, "Method not found");
        if (!modern && !initialized)
            return Error(id, -32600, "Initialize EasyPort before calling tools");
        if (method == "tools/list" && args.TryGetProperty("cursor", out _))
            return Error(id, -32602, "Invalid cursor");
        if (method == "tools/call" && (!Has(args, "name", JsonValueKind.String) ||
           string.IsNullOrWhiteSpace(args.GetProperty("name").GetString()) ||
           args.TryGetProperty("arguments", out var values) && values.ValueKind != JsonValueKind.Object))
            return Error(id, -32602, "Invalid tool name or arguments");
        try
        {
            var result = McpPipe.SendAsync(method, args).GetAwaiter().GetResult();
            if (!modern)
                return Ok(result);
            var complete = result.Deserialize<JsonObject>();
            complete["resultType"] = "complete";
            if (method == "tools/list")
            {
                complete["ttlMs"] = 0;
                complete["cacheScope"] = "private";
            }
            return Ok(complete);
        }
        catch (McpPipeException e) { return Error(id, e.Code, e.Message); }
    }
}
