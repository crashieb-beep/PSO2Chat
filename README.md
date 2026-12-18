# PSO2 Chat

One Dalamud plugin for a session chat window, uploaded symbol art and animated cut-ins. Use it locally or opt in with friends. The project has no separate account or server.

**0.2.0 preview · Dalamud API 15** — Built and checked offline. Live client rendering and cross-player delivery are still unverified. Sync services can change their interfaces.

![Two illustrated cut-ins, Calm and Cheer](docs/CutIns.png)

*Offline render of the built-in artwork. The sample speakers are fictional.*

## Install

1. Copy the repository address below. In Dalamud settings, open **Experimental** and add it under **Custom Plugin Repositories**. Enable the entry and save.
2. Find **PSO2 Chat** in the plugin installer and install it. Both players need this plugin to see shared art.
3. Type `/pso2chat`. Open **Import → Choose PNG or JPEG** and select a local picture. Review the compressed preview, then choose **Save & favorite**. Return to **Chat** to preview your picture and an optional expression or caption. This stays on your own screen.

```text
https://raw.githubusercontent.com/crashieb-beep/PSO2Chat/main/repo.json
```

[Release files and checksums](https://github.com/crashieb-beep/PSO2Chat/releases)

## Pick a way to share

Both sharing switches start **off**. Choose the one that fits your group.

| Mode | What it does | Who can see it |
| --- | --- | --- |
| Preview | Runs the overlay and adds a local entry | You |
| Snowcloak extension | Sends a short line, a mood and an optional picture as one update | Eligible Snowcloak pairs, including eligible group pairs |
| Chat cue | Copies a short visible line to paste into party, tell or say | Everyone in that channel sees the line. Compatible clients can add a visual for a nearby synced sender. |

### Snowcloak

Enable **Sharing & display → Snowcloak extension** on both clients. When Snowcloak asks, review **Read visible pair data**, **Transmit extension data** and **Receive extension data**. Once connected and granted, choose **Share with Snowcloak pairs** in Chat.

Treat this as a broadcast. Never put secrets in a cut-in. Snowcloak shares latest state, so quick successive updates can replace one another. A successful local publish does not confirm receipt. The receiver checks the live object, pair identity, visibility, online state, pause state, timestamp and replay ID. The display window is 25 seconds from send time. Keep your clocks synchronized.

### Lightless, PlayerSync and compatible handlers

On the receiver, enable **Receive visible chat cues from synced players**. Check the provider status in the same tab. On the sender, choose **Copy chat cue**, paste into party, tell or say, review the audience and send it yourself. For example, `[PSO2 Cheer] Good run!` shows a cheerful portrait on a compatible receiver. The plugin never sends native chat automatically or hides the line.

This route uses the providers' handled-object lists to recognize nearby players. It requires a matching player name and home world in the original chat payload and a local object handled by LightlessSync, PlayerSync, MareSynchronos or Snowcloak. A handled object is not proof of a direct friendship. A missing provider, unresolved sender, distant party member or blocked chat line can prevent display. The route does not use private messages through those providers.

For pictures, choose **Library → Copy picture code** and give your friend the code once through a suitable private channel. It contains the compact picture. They paste it into **Library → Save code**. Later cues carry only a short identifier. A receiver who already has the image saved or in Recent can see it immediately. A missing picture shows its identifier. Snowcloak extension sharing carries the actual image without this step.

## Build your library

- **Import** accepts local JPEG or PNG images up to 16 MiB and 24 megapixels. The original file stays on your PC. Only a newly encoded static WebP is shared. Local names, paths and photo metadata are excluded.
- **Saved** holds 96 pictures. **Favorites** pins pictures for quicker posting. **Recent** holds the last 24 distinct received pictures that you have not saved. Save a favorite to protect it from eviction. Use **Sharing & display** to clear Recent or keep it in memory only.
- Choose **Share to pairs** beside a picture for one-click Snowcloak posting, or **Copy cue** for use in a supported game channel. Click a thumbnail to add it to a draft. Choosing **Preview** sends nothing.
- Each picture fits in 2,700 bytes before encoding as text. The full library and cache hold at most 324,000 bytes of picture data, about 432 KB when encoded for the settings file plus names and preferences. Short captions with pictures are limited to 255 UTF-8 bytes. Width and height stay within 384 pixels and the aspect ratio is preserved. A close crop generally reads better than a busy screenshot.
- Seven cut-in expressions are available. Set overlay height, scale and duration under **Sharing & display**. To use a local picture for your own cut-ins, copy the portrait path, put a square PNG there and enable the portrait toggle. Other clients see the illustrated face.

## Controls and data

| Command | Result |
| --- | --- |
| `/pso2chat` | Toggle the window |
| `/pso2chat preview` | Show the current draft locally |
| `/pso2chat settings` | Open sharing and display options |
| `/pso2chat clear` | Clear recent entries, queued pop-ups and session mutes |

The history holds at most 60 cards in memory. The session clears on logout or unload. The library stores preferences, favorites, saved pictures and the optional recent image cache locally. Portraits, file paths, editor history, handled addresses and pair IDs never go in outgoing artwork. Network updates carry bounded data and cannot execute commands or load remote textures. The local recipient can mute a speaker for the session or turn pop-ups off.

## Build and test

Use the .NET 10 SDK and the Dalamud API 15 development assemblies. The project uses the normal XIVLauncher development directory. Pass `-p:DalamudHome=...` to set another location. No sync binaries are needed. Restore obtains the pinned Windows x64 WebP runtime from PhotoSauce.NativeCodecs.Libwebp 1.6.0-preview1. Keep webp.dll beside PSO2Chat.dll and include the notices in the release.

```powershell
dotnet build PSO2Chat.csproj -c Release -o out
dotnet run --project tests/ChatChecks.csproj -c Release
dotnet run --project tests/Snow/SnowChecks.csproj -c Release
```

The first check covers the symbol format, cue lookup, size limits, malformed data, UTF-8, expiry and throttling. The second uses synthetic Snowcloak call gates. For live validation use two consenting clients, test a cut-in and an uploaded picture, then repeat with the recipient opted out and the pair paused. Confirm the native cue remains readable and that no cut-in appears when the sender cannot be verified.

Independent fan project with original vector art. The distribution includes the win-x64 libwebp 1.6.0 runtime and [third-party notices](notices). No game assets or other plugins are bundled.

