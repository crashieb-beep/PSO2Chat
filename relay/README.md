# PSO2 Chat relay

Optional, self-hosted WebSocket forwarding for a private group. Only the host needs this server. Every participant needs PSO2 Chat, access to the same relay and a personal credential. Hosting costs and access control belong to the host.

## Set up the host

Build on Windows or Linux with the .NET 10 SDK. A published, framework-dependent server needs the ASP.NET Core 10 runtime. Run these commands in `relay`.

```sh
dotnet build PSO2Chat.Relay.csproj -c Release
dotnet run --project checks/Checks.csproj -c Release
dotnet publish PSO2Chat.Relay.csproj -c Release -o bin/published
cd bin/published
```

Create a private directory outside the project for membership data. In the examples below, replace `/private/members.json` with your path, for example `"C:\RelayData\members.json"` on Windows. Use the character’s exact two-part name and **numeric home-world ID**. Verify the identity independently before enrolling anyone.

```sh
dotnet PSO2Chat.Relay.dll member /private/members.json "Example Player" 21
dotnet PSO2Chat.Relay.dll member /private/members.json "Example Friend" 21
dotnet PSO2Chat.Relay.dll serve /private/members.json
```

Each `member` command prints one random 64-hex-character bearer token once. Give it privately to that person. Keep it out of screenshots, logs, URLs and source control. The file stores names, world IDs and SHA-256 hashes of the decoded 32-byte tokens. Protect it from unauthorized edits. Stop the server with Ctrl+C before managing members. Remove a record to revoke access, then run `member` again if replacing the token. Restart to apply changes. The server rejects an empty list, duplicate identities and duplicate hashes.

## Connect

- **Same PC** — the default endpoint is `ws://127.0.0.1:5187/pso2chat`. Leave the port bound to loopback.
- **Remote friends** — use a trusted TLS reverse proxy on the same host or a private, authenticated tunnel with a TLS endpoint. Send the exact path `/pso2chat` to `http://127.0.0.1:5187`. Preserve WebSocket upgrades and the Authorization header. Set `X-Forwarded-Proto` to `https` if supplied. Block plaintext access at the proxy, restrict access to your group, and disable logging of authorization, message bodies and query strings. Friends enter `wss://your-host.example/pso2chat`. Remote clients must trust the certificate for that hostname. Never expose the plaintext listener through a public port forward.
- **Direct TLS** — to listen on a specific private interface, set `PSO2CHAT_RELAY_CERT_PASSWORD` privately if your PFX needs it. Supply the actual numeric address and a matching trusted certificate with its private key. Restrict inbound access to your group.

```sh
dotnet PSO2Chat.Relay.dll serve /private/members.json --listen https://192.0.2.10:5187 --certificate /private/server.pfx
```

Use each player’s own credential in the plugin. Sharing is controlled by the client. Test with two consenting players before using group sharing. The host should run the server as an unprivileged account. A single host process supports up to 512 configured identities and 128 simultaneous connections, with one active connection per identity.

## Delivery and privacy

The server verifies the bearer credential, assigns the sender from its member file, and forwards only to the listed, connected names and home worlds. Duplicate recipients and the sender are excluded. No message history, offline delivery or delivery receipts are provided. Input is limited to 12,288 UTF-8 bytes, 32 recipients and a 4,040-character printable ASCII PC2/PC3 packet. Leave at least 2.5 seconds between posts. Invalid or too-frequent posts close the connection. A slow recipient may miss updates.

The host can see packet contents and intended recipients. TLS protects connections in transit. The relay has no end-to-end encryption, proof of game account ownership or independent knowledge of sync pairs. A credential holder can address any enrolled identity. Recipients must check their live sync eligibility and mute settings locally. The relay does not log names, credentials or messages. Keep host and proxy diagnostics private.
