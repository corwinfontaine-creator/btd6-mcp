using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Btd6Mcp.Core.Contract;

namespace Btd6Mcp.Core.Transport;

/// <summary>
/// <c>connection.json</c>: <c>{port, token}</c> (ADR 0002). Created on the first run with a fresh
/// 32-byte token (64 hex characters) and reused afterwards; the port is rewritten if it changed.
/// </summary>
public static class ConnectionFile
{
    public const string FileName = "connection.json";

    public static ConnectionInfo LoadOrCreate(string dir, int port)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, FileName);
        string? token = null;
        if (File.Exists(path))
        {
            try
            {
                var existing = Wire.Deserialize<ConnectionInfo>(File.ReadAllText(path));
                if (existing is not null && IsToken(existing.Token)) token = existing.Token;
                if (existing is not null && token is not null && existing.Port == port) return existing;
            }
            catch (JsonException) { /* rewritten below */ }
        }
        var info = new ConnectionInfo(port, token ?? NewToken());
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, Wire.Serialize(info));
        File.Copy(tmp, path, overwrite: true);
        File.Delete(tmp);
        return info;
    }

    public static string NewToken()
    {
        var bytes = new byte[32];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static bool IsToken(string? s)
    {
        if (s is null || s.Length != 64) return false;
        foreach (var c in s) if (!Uri.IsHexDigit(c)) return false;
        return true;
    }
}
