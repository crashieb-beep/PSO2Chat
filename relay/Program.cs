using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.Extensions.Hosting;

try
{
    if (args is ["member", var file, var name, var world] &&
        ushort.TryParse(world, NumberStyles.None, CultureInfo.InvariantCulture, out var worldId))
    {
        Console.WriteLine(Members.Issue(file, new Identity(name, worldId)));
        return 0;
    }
    if (args.Length >= 2 && args[0] == "serve")
    {
        var (ip, port, certPath) = Endpoint.Parse(args[2..]);
        using var cert = certPath == null ? null : X509CertificateLoader.LoadPkcs12FromFile(
            certPath, Environment.GetEnvironmentVariable("PSO2CHAT_RELAY_CERT_PASSWORD"),
            Endpoint.KeyStorage);
        await using var app = Relay.Create(Members.Read(args[1]), ip, port, cert);
        await app.StartAsync();
        Console.Error.WriteLine("Relay listening on the configured endpoint. Press Ctrl+C to stop.");
        await app.WaitForShutdownAsync();
        return 0;
    }
    Console.Error.WriteLine("""
        member <members.json> "First Last" <home-world-id>
        serve <members.json> [--listen http://127.0.0.1:5187]
        serve <members.json> --listen https://<ip>:<port> --certificate <server.pfx>
        """);
    return 2;
}
catch (Exception)
{
    // No configuration values, identities, paths, tokens or certificate details in logs.
    Console.Error.WriteLine("Relay operation failed. Check arguments, unique members, file permissions, listening address and certificate.");
    return 1;
}

internal static class Endpoint
{
    // Schannel needs a user key container. No PersistKeySet or certificate-store installation.
    internal static X509KeyStorageFlags KeyStorage => OperatingSystem.IsWindows()
        ? X509KeyStorageFlags.DefaultKeySet : X509KeyStorageFlags.EphemeralKeySet;

    internal static (IPAddress, int, string?) Parse(string[] options)
    {
        if (options.Length == 0) return (IPAddress.Loopback, 5187, null);
        if (options is not (["--listen", _] or ["--listen", _, "--certificate", _]) ||
            !Uri.TryCreate(options[1], UriKind.Absolute, out var uri) ||
            uri.UserInfo.Length != 0 || uri.PathAndQuery != "/" || uri.Fragment.Length != 0 ||
            !IPAddress.TryParse(uri.DnsSafeHost, out var ip) || uri.Port < 1)
            throw new ArgumentException();
        if (uri.Scheme == "http" && IPAddress.IsLoopback(ip) && options.Length == 2)
            return (ip, uri.Port, null);
        if (uri.Scheme == "https" && options.Length == 4 && !string.IsNullOrWhiteSpace(options[3]))
            return (ip, uri.Port, options[3]);
        throw new ArgumentException();
    }
}

internal sealed record Identity(string Name, ushort World)
{
    public bool Valid() => World is > 0 and < ushort.MaxValue && Name is { Length: >= 3 and <= 40 }
        && Name.Split(' ') is [{ Length: > 0 }, { Length: > 0 }]
        && Name.All(c => char.IsLetter(c) || c is ' ' or '\'' or '-');
}

internal sealed record Member(string Name, ushort World, string TokenHash);

internal static class Members
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        AllowDuplicateProperties = false, MaxDepth = 5,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };

    internal static string Hash(string hex) =>
        Convert.ToHexString(SHA256.HashData(Convert.FromHexString(hex)));

    internal static List<Member> Read(string path)
    {
        using var input = File.OpenRead(path);
        if (input.Length is < 1 or > 262144) throw new InvalidDataException();
        var records = JsonSerializer.Deserialize<List<Member>>(input, Json);
        if (records is not { Count: > 0 and <= 512 }) throw new InvalidDataException();
        var names = new HashSet<Identity>();
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in records)
        {
            if (r == null || r.TokenHash is not { Length: 64 } || !r.TokenHash.All(char.IsAsciiHexDigit)
                || !tokens.Add(r.TokenHash)) throw new InvalidDataException();
            var who = new Identity(r.Name, r.World);
            if (!who.Valid() || !names.Add(who)) throw new InvalidDataException();
        }
        return records;
    }

    internal static string Issue(string path, Identity who)
    {
        if (!who.Valid()) throw new ArgumentException();
        string pending = path + ".pending";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        // A single writer creates the next complete file, then atomically replaces the old one.
        var stream = new FileStream(pending, options);
        try
        {
            using (stream)
            {
                List<Member> records = File.Exists(path) ? Read(path) : [];
                if (records.Count >= 512 || records.Any(r => r.Name == who.Name && r.World == who.World))
                    throw new InvalidDataException();
                records.Add(new(who.Name, who.World, Hash(key)));
                JsonSerializer.Serialize(stream, records, new JsonSerializerOptions { WriteIndented = true });
                stream.Flush(true);
            }
            File.Move(pending, path, overwrite: true);
        }
        catch
        {
            File.Delete(pending);
            throw;
        }
        return key;
    }
}
