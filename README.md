# PSO2 Chat

Send a favorite picture, react with a cut-in, or deliberately combine both in one post. PSO2 Chat is one Dalamud plugin with its own session history and optional sharing.

**0.3.0 preview · Dalamud API 15**
Live portraits are experimental and off by default. The build and offline tests passed. In-game framing, portrait slot handoff and cross-player delivery still need live validation. Enable live previews only if you accept the risk of client instability.

## Install

1. Copy the repository address below. In Dalamud settings, open **Experimental** and add it under **Custom Plugin Repositories**. Enable the entry and save.
2. Find **PSO2 Chat** in the plugin installer and install it. Both players need this plugin to see shared art.
3. Type `/pso2chat`. Open **Import → Choose PNG or JPEG** and select a local picture. Review the compressed preview, then choose **Save & favorite**. Return to **Chat** to preview your picture and an optional expression or caption. This stays on your own screen.

```text
https://raw.githubusercontent.com/crashieb-beep/PSO2Chat/main/repo.json
```

[Release files and checksums](https://github.com/crashieb-beep/PSO2Chat/releases)

## Symbol Art

Choose a picture to post it on its own. When you select a picture, **Combine with cut-in for this post** starts unchecked. A combined post still puts the image in its own bubble. Saved pictures appear in the PSO2 Chat window. Received images appear in its session history, in a bubble that tracks the speaker and in a separate strip attached to the game log. Native FFXIV chat lines stay unchanged. If the speaker leaves view or the screen is crowded, some bubbles may be omitted.

Adjust bubble height, turn off the chat strip or limit simultaneous posts in **Sharing & display**. Use **Clear** to clear session history, pop-ups and session mutes.

## Live cut-ins

Open `/pso2chat settings` and select **Live character previews (experimental)**. Try `/ci2 1` locally. If a command is already in use, type `/pso2chat ci2 1`. To share commands automatically through Snowcloak, enable both Snowcloak sharing and the separate command broadcast option. Leave that option off while testing.

| Input | What appears |
| --- | --- |
| `/ci2` | Front-view smile with no caption |
| `/ci9 5` | Side-view wink without a name or speech bubble |
| `/ci2 3 Good run!` | Smile viewed from above, with the speaker's name and “Good run!” |
| `/ci7 1 …` | A caption and a quiet expression without a talk animation |

An angle must be a single digit from 1 to 5. For a caption, follow the angle with a space and your line. The five angles are front, three-quarter, above, below and side.

![Nine expression background designs](docs/Backdrops.png)

The nine effects are original animations. Pairing is fixed by the command number. A local portrait uses the nearby speaker's visible appearance at the start of the post. The isolated portrait actor receives the expression and follows a separate camera. A short, medium or long mouth animation accompanies speech, except for the silent expression. No camera feed, world image, appearance data or portrait is sent to others. A recipient's own character mods and available preview slots can change how the result looks. Unresolved appearances may be skipped.

The layout has up to eight positions. It waits for free portrait space and yields to game windows, transitions, PvP and group pose. Live rendering is limited to FFXIVClientStructs 7.58.1.9564. A missing preview never falls back to a screenshot. The implementation uses [CharaViewPortrait](https://github.com/aers/FFXIVClientStructs/blob/main/FFXIVClientStructs/FFXIV/Client/UI/Misc/CharaViewPortrait.cs) and [portrait camera tracking](https://github.com/aers/FFXIVClientStructs/blob/main/FFXIVClientStructs/FFXIV/Client/Game/Character/LookAtContainer.cs).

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

On the receiver, enable **Receive visible chat cues from synced players**. Check the provider status in the same tab. On the sender, choose **Copy chat cue**, paste into party, tell or say, review the audience and send it yourself. For example, `[PSO2 ci8.1] Good run!` requests a smiling portrait on a compatible receiver with live cut-ins enabled. The plugin never sends native chat automatically or hides the line.

This route uses the providers' handled-object lists to recognize nearby players. It requires a matching player name and home world in the original chat payload and a local object handled by LightlessSync, PlayerSync, MareSynchronos or Snowcloak. A handled object is not proof of a direct friendship. A missing provider, unresolved sender, distant party member or blocked chat line can prevent display. The route does not use private messages through those providers.

For pictures, choose **Library → Copy picture code** and give your friend the code once through a suitable private channel. It contains the compact picture. They paste it into **Library → Save code**. Later cues carry only a short identifier. A receiver who already has the image saved or in Recent can see it immediately. A missing picture shows its identifier. Snowcloak extension sharing carries the actual image without this step.

## Build your library

- **Import** accepts local JPEG or PNG images up to 16 MiB and 24 megapixels. The original file stays on your PC. Only a newly encoded static WebP is shared. Local names, paths and photo metadata are excluded.
- **Saved** holds 96 pictures. **Favorites** pins pictures for quicker posting. **Recent** holds the last 24 distinct received pictures that you have not saved. Save a favorite to protect it from eviction. Use **Sharing & display** to clear Recent or keep it in memory only.
- Choose **Share to pairs** beside a picture for one-click Snowcloak posting, or **Copy cue** for use in a supported game channel. Click a thumbnail to add it to a draft. Choosing **Preview** sends nothing.
- Each picture fits in 2,700 bytes before encoding as text. The full library and cache hold at most 324,000 bytes of picture data, about 432 KB when encoded for the settings file plus names and preferences. Short captions with pictures are limited to 255 UTF-8 bytes. Width and height stay within 384 pixels and the aspect ratio is preserved. A close crop generally reads better than a busy screenshot.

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

The first check covers the 45 angle and expression combinations, silent and captioned commands, slot layout, camera geometry, the symbol format, cue lookup, size limits, malformed data, UTF-8, expiry and throttling. The second uses synthetic Snowcloak call gates. A successful offline check does not validate native rendering. For live validation use two consenting clients, test a cut-in and an uploaded picture, then repeat with the recipient opted out and the pair paused. Confirm the native cue remains readable and that no cut-in appears when the sender cannot be verified.

Independent fan project with original animated backgrounds. The distribution includes the win-x64 libwebp 1.6.0 runtime and [third-party notices](notices). No game assets or other plugins are bundled.
