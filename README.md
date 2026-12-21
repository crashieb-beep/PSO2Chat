# PSO2 Chat

<img align="right" src="images/icon.png" width="96" height="96" alt="PSO2 Chat ARKS Star">

Send a favorite picture, react with a cut-in, or deliberately combine both in one post. PSO2 Chat is one Dalamud plugin with its own session history and optional sharing.

**0.4.12 preview · Dalamud API 15**
Live portraits are experimental and off by default. The build and offline tests passed. In-game framing, portrait slot handoff and cross-player delivery still need live validation. Enable live previews only if you accept the risk of client instability.

## Install

1. Copy the repository address below. In Dalamud settings, open **Experimental** and add it under **Custom Plugin Repositories**. Enable the entry and save.
2. Find **PSO2 Chat** in the plugin installer and install it. Both players need this plugin to see shared art.
3. Type `/pso2chat`. Open **Import → Choose PNG or JPEG** and select a local picture. Review the compressed preview, then choose **Save & favorite**. Return to **Chat** to preview your picture and an optional expression or caption. This stays on your own screen.

```text
https://raw.githubusercontent.com/crashieb-beep/PSO2Chat/main/repo.json
```

[Release files and checksums](https://github.com/crashieb-beep/PSO2Chat/releases)

## Updating to 0.4.12

Live cut-ins follow the paired character’s visible model, dyes, facewear, hair and eye colors. The portrait can refresh once if a sync finishes late. If Penumbra gives the portrait a different collection, animation continues and `/pso2chat status` reports the difference. No player settings are changed.

1. On both PCs, turn on **Live character previews**, **pop-ups** and **Snowcloak extension**. Check that Snowcloak is ready and the other player is visible.
2. For a shared test, have one person type `/pso2chat share ci2 1`. This sends to all eligible Snowcloak pairs. A bare `/ci2 1` is local unless **Broadcast /ci commands to all eligible Snowcloak pairs** is enabled.
3. The receiver can use **Replay locally** on the received post. The original synced player must still be in view. Use `/pso2chat status` to compare how many cut-ins arrived and how many portraits drew at least one frame. A refresh that arrives before setup finishes may replace the first portrait before it draws.
4. Wait at least three seconds or for the indicated cooldown, then reverse roles.

**Check your channel before typing.** `/sa1` now posts to pairs in the current chat. Everyone in the channel sees a one-time cue. Use `/pso2chat preview sa1` for a private test. `/toge` and `/moya` with text also post to your chosen channel.

Update PSO2 Chat through Dalamud on **both PCs**. The repository address is unchanged. Run `/pso2chat status` to check for 0.4.12. If only Say bubbles appear, open **Sharing & display → Display → Speech channels → All channels**. Existing channel selections are preserved.

Type `/pso2chat test` and choose **Enable and test locally** if prompted. This requests a private, silent smile, ignoring your draft, pictures and broadcast switches. Check the local result in game chat. A drawn frame means the renderer submitted the cut-in. Check its appearance on screen too. Close game portrait and try-on windows if the slots are busy. Live portraits remain opt-in and pause on incompatible game tools.

## Speech bubbles

Your messages have priority above your head. If your head is off screen, your line stays near the top until you come back into view. Other players’ messages sit above them when space permits. Both centered and side bubbles point just above the top of the head, with room for ears. When a player posts speech and Symbol Art together, speech gets first choice of the head position. Off-screen speakers have a floating box without a pointer. A speaker’s next line replaces their last one.

New installations enable all player chat channels, including party, alliance, PvP team, Free Company, linkshells, cross-world linkshells, Novice Network and Tells. Under **Sharing & display → Display → Speech channels**, choose **All channels** or select individual groups. Native lines stay on your client and out of the plugin history. **Private messages can appear in screenshots or streams.**

| Command | Result |
| --- | --- |
| `/pso2chat bubble On my way!` | Local preview of a regular bubble |
| `/toge Let's go!` | Send an emphatic message in the current FFXIV channel |
| `/moya Maybe tomorrow...` | Send a thought in the current FFXIV channel |
| `/pso2chat preview toge Let's go!` | Preview a burst bubble privately |
| `/pso2chat preview moya Hmm` | Preview a thought cloud privately |
| `/pso2chat share toge Let's go!` | Send an emphatic message to eligible Snowcloak pairs |
| `/pso2chat relay moya Hmm...` | Send a thought to the chosen synced recipients on your configured relay |
| `/pso2chat preview ci2 1 /toge Great!` | Try a captioned cut-in privately |

Everyone in the selected channel sees the message in their chat log, including the visible `[toge]` or `[moya]` tag. On updated clients the bubble shows the text without the tag and uses the matching shape and sound. Both players should enable **Show pop-ups**, **Speech bubbles for players** and the relevant speech channel. For Party chat, check **Party, Alliance and PvP team**. No sync service is required. Muted speakers and disabled channels stay filtered.

If a shortcut is taken, use `/pso2chat toge` or `/pso2chat moya` followed by your message. Type directly into chat. Empty commands and in-game macros do not post these lines. Use one line of plain text without game placeholders. The UTF-8 limit is 500 bytes including the seven-byte tag and space. The game can still reject messages. Check the chat log to confirm the post. You can also type `[toge] Hello` or `[moya] Hmm` as ordinary FFXIV text, including on builds where the native shortcut is unavailable.

The full burst and cloud shapes follow both overhead speech and cut-in captions. Bubbles wrap long words and resize to fit the message. Plugin posts allow 150 characters including any style prefix. A picture caption is also limited to 255 UTF-8 bytes for sharing. Ordinary FFXIV messages use a separate display path.

**Focus-only audio** applies to chat, Toge, Moya, Symbol Art, cut-ins and the sound preview buttons. Switching away from the FFXIV window stops the current effect. Messages received while the game is in the background stay silent when you return. Bubble visuals and other applications’ audio are unaffected.

Under **Sharing & display → Display**, turn **Chat pop-up sounds** on or off for all effects. With sounds on, adjust **Pop-up volume** or toggle **Normal chat**, **Emphasis (/toge)** and **Thought (/moya)** separately. Click **Play** beside an enabled sound to hear it locally without sending a message. These preferences stay on your PC.

The three PSO2 clips are built into the plugin. They play once when a speech bubble appears, including for nearby speakers. Symbol Art and cut-ins keep their original tones when displayed without speech. Rapid arrivals share a short cooldown and only one sound plays at a time.

**Replace matching FFXIV bubbles for you and other players** is on by default on the supported game tools build. This only affects what you see. The plugin skips a player bubble only while it is showing the same line. It checks both the original interface and copies created during play. A shortened line needs a unique matching prefix of at least 16 characters followed by an ellipsis. Ambiguous repeats, unmatched text and unsupported layouts stay visible in FFXIV. Your saved game settings, chat log and NPC dialogue stay unchanged. Run `/pso2chat status` to see how many times the game drew the player interface, how many extra nodes were found and how many matches were shortened. These counts accumulate per frame. They contain no message text.

## Chat button

Click the blue **ARKS Star** beside the **X** below the FFXIV text field to open or close PSO2 Chat. It keeps your draft and last tab, follows the chat controls when you move or resize them and works even with pop-ups off. Hide it under **Sharing & display → Display**. If the chat controls are hidden, the layout is unsupported or there is no room beside the X, use `/pso2chat`.

## Symbol Art

Type `/sa1` to post the first saved picture to paired players who receive your chat line. Use `/sa2` through `/sa96` for other slots, `/sa 1` for the spaced form or `/sa` alone for your selected picture. Use `/pso2chat list` to check numbering. If a shortcut belongs to another plugin, use `/pso2chat sa 1`. **Private preview** is `/pso2chat preview sa1`.

Both players need the updated plugin and either a working Snowcloak extension or a connected self-hosted relay with the sender’s intended recipients selected. The sender waits for FFXIV to echo a visible one-time cue. Only the cue goes into game chat. The encrypted picture and caption travel through the enabled pair services. Recipients need a matching chat event, the speaker’s verified name and home world, and an active nearby pair. Both arrival orders work. Missing matches expire after 25 seconds. A cooldown, sync disconnect, chat filter or rejected chat line can prevent delivery.

Keep the cue private to the channel. People who can read it could copy it. Snowcloak distributes the sealed data to eligible pairs, including those outside the channel. The plugin sends no plaintext fallback. The manual **Share with Snowcloak pairs** action and `/pso2chat share sa 1` still send to all eligible Snowcloak pairs independently of chat.

Choose a picture to post it on its own. When you select a picture, **Combine with cut-in for this post** starts unchecked. A combined post still puts the image in its own bubble. Saved pictures appear in the PSO2 Chat window. Received images appear in its session history, in a bubble that tracks the speaker and in a separate strip attached to the game log. The strip leaves existing chat lines alone. If the speaker leaves view or the screen is crowded, some bubbles may be omitted.

The Symbol Art pointer sits five scaled pixels above the projected head by default. The box follows the head during emotes when the game supplies a pose. If pose data is missing, the plugin estimates the position. Use **Gap above head** for tall accessories. You can also turn off the chat strip or limit simultaneous posts in **Sharing & display**. Use **Clear** to clear session history, pop-ups and session mutes.

For pictures in the normal game chat log, turn on **Show Symbol Art inside FFXIV chat (experimental)**. Each new picture can add a local **[Symbol Art]** link and reserve four lines below it. Click the link to open a larger view. The image is drawn locally over its reserved space. FFXIV chat carries no image data. The feature is off by default and limited to the supported game build. Keep the side preview on as a fallback for wrapped, filtered or clipped lines and closely spaced posts. Old links stop working when the session resets or their pictures expire.

## Live cut-ins

If a friend's post appears in **Chat** but the portrait is missing, select **Replay locally** next to the expression while the same synced player is nearby. A replay uses the current character appearance and original expression and angle. It sends nothing and does not duplicate the post. Run `/pso2chat status` to see received and drawn counts and the latest remote portrait status. These local counters include no names or message text. If an equipped model has no matching game item, the preview can use that speaker's compatible base item or omit that slot.

Version 0.4.1 measures the speaker's upper chest, head and eyes in the private portrait, then keeps the camera anchored to the chest when expressions change. Each speaker gets an independent measurement. The crop includes space for the lower jaw and adjusts for the angled frame. Very tall custom hair and headwear may extend beyond the frame. The renderer falls back to the middle spine when the upper chest bone is missing and estimates height when the skeleton is unavailable.

Open `/pso2chat settings` and select **Live character previews (experimental)**. Type `/pso2chat preview ci2 1` into the normal FFXIV chat box for a private preview, even if automatic sharing is on. If a command is already in use, type `/pso2chat ci2 1`. To share commands automatically through Snowcloak, enable both Snowcloak sharing and the separate command broadcast option. Both the short and long forms of a direct cut-in command follow the broadcast option. The examples below use direct commands.

Under **Sharing & display → Portrait lighting**, **Preview lighting** shows your character with the selected expression and angle. It ignores your draft and attached pictures and stays local even with broadcasting enabled. Drag the sliders during a cut-in to adjust lighting for everyone you see on this PC. **Fill light** controls the shadows and **Main light** controls the highlights. The two angles position the main light independently of the camera. **Soft default** uses fill 42, main 54, horizontal 0° and vertical −15°. **Original lighting** restores the earlier, brighter look. Each PC saves its own preferences.

| Input | What appears |
| --- | --- |
| `/ci2` | Default 12° inward smile with no caption |
| `/ci9 5` | Side-view wink without a name or speech bubble |
| `/ci2 3 Good run!` | Smile viewed from above, with the speaker's name and “Good run!” |
| `/ci7 1 …` | A caption and a quiet expression without a talk animation |

An angle must be a single digit from 1 to 5. For a caption, follow the angle with a space and your line. The default is angle 1, a 12° inward turn. Angles 2 through 5 are three-quarter, above, below and side.

![Nine expression background designs](docs/Backdrops.png)

The nine effects use live characters with animated backdrops. Each receiver renders the speaker through a separate portrait camera. Speech drives a short, medium or long mouth animation, except for the silent expression. PSO2 Chat sends no portrait frames, world image, appearance data or mod files. The viewer’s sync needs to finish loading the player. Penumbra can give a portrait different custom meshes or textures from the world character. The plugin checks the active collection when available and continues animating even if the files differ.

Up to eight speakers can appear at once. New speakers take the first available position from left to right, then top to bottom. The top pair slopes inward, the middle two pairs are rectangular and the bottom pair slopes the other way. Speakers face inward. The portrait camera moves to the opposite side for the right column, so hairstyles, markings and equipment keep their original orientation. With no angle specified, the speaker turns 12° toward the center. The other views retain their selected tilt and distance. Speech appears on the inner side of each frame, so adding a caption keeps each row in place.

A new cut-in from the same speaker refreshes their expression, angle and timer in place. When a speaker leaves, their slot opens for the next arrival. Standalone Symbol Art has its own queue and takes no portrait slots. A combined picture stays with its cut-in in the queue.

The portrait renderer waits for free space and yields to game windows, transitions, PvP and group pose. Live rendering is limited to FFXIVClientStructs 7.58.1.9564. A missing preview never falls back to a screenshot. The implementation uses [CharaViewPortrait](https://github.com/aers/FFXIVClientStructs/blob/main/FFXIVClientStructs/FFXIV/Client/UI/Misc/CharaViewPortrait.cs) and [portrait camera tracking](https://github.com/aers/FFXIVClientStructs/blob/main/FFXIVClientStructs/FFXIV/Client/Game/Character/LookAtContainer.cs).

## Pick a way to share

The optional sync and relay integrations start **off**. Sending styled text in FFXIV chat works independently.

| Mode | What it does | Who can see it |
| --- | --- | --- |
| FFXIV chat | Type `/toge` or `/moya` followed by text | Anyone in the selected channel sees the tagged message. Updated clients with that channel enabled also show the bubble. |
| Preview | Runs the overlay and adds a local entry | You |
| `/sa1` | Places a one-time cue in FFXIV chat and sends sealed art through enabled sync services | Nearby pairs with a matching chat line and updated plugin |
| Snowcloak extension | Sends a short line, a mood and an optional picture as one update | Eligible Snowcloak pairs, including eligible group pairs |
| Self-hosted relay | Delivers an explicit post through your private server | Selected nearby members using the same server and an enabled sync |
| Chat cue | Copies a short visible line to paste into party, tell or say | Everyone in that channel sees the line. Compatible clients can add a visual for a nearby synced sender. |

### Snowcloak

Enable **Sharing & display → Snowcloak extension** on both clients. When Snowcloak asks, review **Read visible pair data**, **Transmit extension data** and **Receive extension data**. Once connected and granted, choose **Share with Snowcloak pairs** in Chat.

Treat this as a broadcast. Never put secrets in a cut-in. Snowcloak shares the latest state. Wait for the send cooldown between attempts. PSO2 Chat reports local previews and blocked attempts. Distinct cut-ins delivered in a batch refresh the same speaker’s portrait. Duplicate notifications never replay the same accepted post. A player who is still loading gets a brief retry with a new pair check. A successful local publish does not confirm receipt. The receiver checks the live object, pair identity, visibility, online state, pause state, timestamp and replay ID. The display window is 25 seconds from send time. Keep your clocks synchronized.

### Self-hosted relay for PlayerSync and Lightless

Only the host needs the [server and membership guide](relay/README.md). Register each character with their own token. In **Sharing & display → Self-hosted relay** select your sync handlers, enter the address and your own member token, then connect. Connection details stay out of your library. Reconnect after logout or plugin reload. The operator can see the contents and recipients. There is no public relay or automatic connection.

**Share via relay**, `/pso2chat relay sa1` or `/pso2chat relay ci2 1 Hello` uses the recipients checked in the relay settings. Choose friends from the current list of nearby synced players. Selection lasts for the connection, including when a friend leaves view and returns. A post sends their selected names and home-world IDs to the operator even if they have no relay account. Unchecked players are left out. Both PCs must see and recognize one another. The recipient list controls outgoing posts. Incoming posts still require an enabled sync and matching visible speaker. Up to 32 matching players can be addressed at once. Keep posts three seconds apart. A queued post has no delivery confirmation. The relay carries the compact picture itself. Regular chat, private previews, shortcut pictures and Snowcloak broadcasts do not use it.

### Lightless, PlayerSync and compatible handlers

On the receiver, enable **Receive visible chat cues from synced players**. Check the provider status in the same tab. On the sender, choose **Copy chat cue**, paste into party, tell or say, review the audience and send it yourself. For example, `[PSO2 ci8.1] Good run!` requests a smiling portrait on a compatible receiver with live cut-ins enabled. Copying a cue never posts it or hides the line.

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
| `/pso2chat help` | Print help in the game chat box |
| `/pso2chat preview` | Show the current draft locally |
| `/pso2chat preview ci8 2` | Show a private three-quarter smile |
| `/pso2chat list favorites` | Show favorite numbers and stable picture keys in chat |
| `/pso2chat sa f1` | Post the first favorite to pairs in your channel |
| `/pso2chat preview sa1` | Preview the first picture privately |
| `/sa1` | Post to chat pairs • the first saved picture by itself |
| `/sa1 Hello` | Post to chat pairs • the picture with a caption |
| `/sa1 ci8 2 Hello` | Post to chat pairs • a saved picture and a captioned portrait together |
| `/pso2chat share sa 1` | Send the first saved picture to eligible Snowcloak pairs when enabled |
| `/pso2chat cue sa 1` | Print a cue locally for manual sharing |
| `/pso2chat save r1` | Save the first recent picture |
| `/pso2chat favorite 1` | Add the first saved picture to favorites |
| `/pso2chat library` or `/pso2chat import` | Open the relevant page |
| `/pso2chat settings` | Open sharing and display options |
| `/pso2chat clear` | Clear recent entries, queued pop-ups and session mutes |

Check the current picture number after editing the library. Macro posting is disabled for channel shortcuts.

The history holds at most 60 cards in memory. The session clears on logout or unload. The library stores preferences, favorites, saved pictures and the optional recent image cache locally. Portraits, file paths, editor history, handled addresses and pair IDs never go in outgoing artwork. Network updates carry bounded data and cannot execute commands or load remote textures. The local recipient can mute a speaker for the session or turn pop-ups off.

## Build and test

Use the .NET 10 SDK and the Dalamud API 15 development assemblies. The project uses the normal XIVLauncher development directory. Pass `-p:DalamudHome=...` to set another location. No sync binaries are needed. Restore obtains the pinned Windows x64 WebP runtime from PhotoSauce.NativeCodecs.Libwebp 1.6.0-preview1. Keep webp.dll beside PSO2Chat.dll and include the notices in the release.

```powershell
dotnet build PSO2Chat.csproj -c Release -o out
dotnet run --project tests/ChatChecks.csproj -c Release
dotnet run --project tests/Snow/SnowChecks.csproj -c Release
dotnet run --project relay/checks/Checks.csproj -c Release
```

The first check covers the 45 angle and expression combinations, silent and captioned commands, slot layout, camera geometry, the symbol format, cue lookup, size limits, malformed data, UTF-8, expiry and throttling. The second uses synthetic Snowcloak call gates. A successful offline check does not validate native rendering. For live validation use two consenting clients, test a cut-in and an uploaded picture, then repeat with the recipient opted out and the pair paused. Confirm the native cue remains readable and that no cut-in appears when the sender cannot be verified.

Independent fan project with original animated backgrounds. The distribution includes the win-x64 libwebp 1.6.0 runtime and [third-party notices](notices). The three PSO2 chat effects are supplied fan-project audio clips from Phantasy Star Online 2 (© SEGA). No other plugins are bundled.
