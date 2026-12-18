using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Utility;
using DalLink = Dalamud.Game.Text.SeStringHandling.Payloads.DalamudLinkPayload;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace SignalChat;

public sealed partial class Plugin
{
    // Each line is a native clickable link. Only opaque, session-bound ids reach
    // the local chat log. No sender names, captions, file names or picture data.
    const uint InlineCommand = 0x5341;
    const int InlineRows = InlineLayout.Count;
    readonly string inlineNonce = Guid.NewGuid().ToString("N")[..12];
    readonly Dictionary<int, InlinePost> inlinePosts = new();
    readonly HashSet<Card> inlineVisible = new();
    byte[] inlineTag = [];
    DalLink? inlineHandler;
    int inlineSequence, inlineViewer;
    long inlineNext;

    sealed class InlinePost(Card card)
    {
        public readonly Card Card = card;
        public readonly byte[][] Markers = new byte[InlineRows][];
        public readonly Vector4[] Rows = new Vector4[InlineRows];
        public int Mask;
    }

    void InitInlineArt()
    {
        // The chat panel and link layout are version-specific. Keep the normal
        // chat-side display on other builds without reading any native nodes.
        if (typeof(AddonChatLogPanel).Assembly.GetName().Version != new Version(7,58,1,9564)) return;
        inlineTag = System.Text.Encoding.UTF8.GetBytes(inlineNonce);
        try { inlineHandler = chat.AddChatLinkHandler(InlineCommand, InlineClicked); }
        catch { log.Warning("Inline Symbol Art links unavailable. Using chat-side previews."); }
    }

    void ClearInlineArt()
    {
        inlinePosts.Clear();
        inlineVisible.Clear();
        inlineViewer = 0;
        inlineNext = 0;
    }

    void DisposeInlineArt()
    {
        if (inlineHandler != null) chat.RemoveChatLinkHandler(InlineCommand);
        inlineHandler = null;
        ClearInlineArt();
    }

    bool InlineEnabled => prefs.InlineArt && prefs.Overlays && inlineHandler != null &&
                          !game.GameUiHidden && actors.LocalPlayer != null;
    bool InlineAllowed(Card c) => c.Item.Art != null && (c.Own || !muted.Contains(c.Speaker));

    void InlineClicked(uint command, SeString message)
    {
        if (command != InlineCommand || !InlineEnabled) return;
        var p = message.Payloads.OfType<DalLink>().FirstOrDefault();
        if (p == null || p.Plugin != inlineHandler!.Plugin || p.CommandId != InlineCommand ||
            p.ExtraString != inlineNonce || !inlinePosts.TryGetValue(p.Extra1, out var entry) ||
            !InlineAllowed(entry.Card)) return;
        inlineViewer = p.Extra1; // Never send, save or select an image on click.
    }

    void PostInlineArt(Card card)
    {
        if (!InlineAllowed(card) || !InlineEnabled) return;
        long now = Environment.TickCount64;
        if (now < inlineNext) return; // Bound total chat output even with multiple senders.
        inlineNext = now + 900;
        try
        {
            int id = ++inlineSequence;
            var post = new InlinePost(card);
            var message = new Lumina.Text.SeStringBuilder();
            for (int row = -1; row < InlineRows; row++)
            {
                if (row >= 0) message.AppendNewLine();
                int offset = message.GetViewAsSpan().Length;
                message.PushDalamudLink(InlineCommand, inlineHandler!.Plugin, id, row + 1, inlineNonce);
                if (row >= 0) post.Markers[row] = message.GetViewAsSpan()[offset..].ToArray();
                message.Append(row < 0 ? "[Symbol Art]" : new string('\u3000', 8)).PopLink();
            }
            chat.Print(SeString.Parse(message.ToArray()));
            if (inlinePosts.Count >= 60) inlinePosts.Remove(inlinePosts.Keys.Min());
            inlinePosts.Add(id, post);
        }
        catch { log.Warning("Unable to print a local Symbol Art link."); }
    }

    void DrawInlineArt()
    {
        inlineVisible.Clear();
        if (inlinePosts.Count == 0 || !InlineEnabled) return;
        if (inlineViewer != 0) DrawInlineViewer();
        for (int i = 0; i < 4; i++) DrawInlinePanel(ChatPanels[i]);
    }

    void DrawInlineViewer()
    {
        if (!inlinePosts.TryGetValue(inlineViewer, out var post) || !InlineAllowed(post.Card))
        {
            inlineViewer = 0;
            return;
        }
        bool show = true;
        ImGui.SetNextWindowSize(new(420, 300), ImGuiCond.FirstUseEver);
        bool visible = ImGui.Begin("Symbol Art###PSO2InlineViewer", ref show);
        try
        {
            if (visible)
            {
                Header(post.Card.Speaker);
                Thumb(post.Card.Item.Art!, Vector2.Max(ImGui.GetContentRegionAvail(), new Vector2(1)));
            }
        }
        finally { ImGui.End(); }
        if (!show) inlineViewer = 0;
    }

    // Look only at the bounded, currently displayed text. Never read through a
    // Payload pointer or retain any game pointer between draws.
    unsafe void DrawInlinePanel(string panelName)
    {
        var addon = game.GetAddonByName(panelName, 1);
        if (addon.IsNull || !addon.IsReady || !addon.IsVisible) return;
        var panel = (AddonChatLogPanel*)addon.Address;
        var node = panel->ChatText;
        if (node == null || !node->IsVisible() || node->IsDrawDisabled ||
            node->NodeText.StringLength is <= 0 or > 65535) return;
        var links = node->LinkData;
        if (links == null || links->LongCount is <= 0 or > 1024) return;
        ReadOnlySpan<byte> text = node->NodeText.AsSpan();
        if (text.IndexOf(inlineTag) < 0) return;
        var view = ImGui.GetMainViewport();
        var origin = view.Pos + new Vector2(node->ScreenX, node->ScreenY);
        var scale = new Vector2(node->Transform.M11, node->Transform.M22);
        if (!(scale.X is > .1f and <= 5 && scale.Y is > .1f and <= 5 &&
              float.IsFinite(origin.X) && float.IsFinite(origin.Y))) return;
        var clipStart = Vector2.Max(origin, view.Pos + addon.Position);
        var clipEnd = Vector2.Min(origin + new Vector2(node->Width, node->Height) * scale,
                                  view.Pos + addon.Position + addon.ScaledSize);
        if (clipEnd.X <= clipStart.X || clipEnd.Y <= clipStart.Y) return;
        foreach (var post in inlinePosts.Values)
        {
            post.Mask = 0;
            if (!InlineAllowed(post.Card)) continue;
            for (int row = 0; row < InlineRows; row++)
            {
                var marker = post.Markers[row];
                int index = text.IndexOf(marker);
                if (index < 0) continue;
                int visited = 0;
                fixed (byte* start = text)
                {
                    foreach (var ptr in *links)
                    {
                        if (++visited > 1024) return;
                        var link = ptr.Value;
                        if (link == null || (link->Payload != start + index &&
                            link->PayloadEnd != index + marker.Length)) continue;
                        int x = link->MinX, y = link->MinY, r = link->MaxX, b = link->MaxY;
                        if (x < 0 || y < -100 || x >= r || y >= b || r > node->Width + 2 || b > node->Height + 100 ||
                            r - x is < 20 or > 600 || b - y is < 5 or > 100) continue;
                        post.Rows[row] = new(origin.X+x*scale.X,origin.Y+y*scale.Y,origin.X+r*scale.X,origin.Y+b*scale.Y);
                        post.Mask |= 1 << row;
                        break;
                    }
                }
            }
            if (post.Mask == (1 << InlineRows) - 1) DrawInlinePicture(post, clipStart, clipEnd);
        }
    }

    void DrawInlinePicture(InlinePost post, Vector2 clipStart, Vector2 clipEnd)
    {
        var rows = post.Rows;
        var art = post.Card.Item.Art!;
        if (!InlineLayout.TryFit(rows,clipStart,clipEnd,new(art.Width,art.Height),out var start,out var end))return;
        var handle = Texture(art);
        if (handle.Handle == 0) return;
        Vector2 tl = new(rows[0].X,rows[0].Y), br = new(rows[0].Z,rows[^1].W);
        var draw = ImGui.GetBackgroundDrawList();
        draw.PushClipRect(tl, br, true);
        try
        {
            draw.AddRectFilled(tl, br, 0xff251b11u, 4);
            draw.AddImage(handle,start,end,Vector2.Zero,Vector2.One,0xffffffffu);
            inlineVisible.Add(post.Card);
        }
        finally { draw.PopClipRect(); }
    }
}
