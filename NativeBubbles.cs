using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SignalChat;

public sealed partial class Plugin {
    const string PlayerBubbles="MiniTalkPlayer";
    readonly NativeMatches nativeMatches=new();
    IAddonLifecycle? bubbleEvents;
    long speechFrame,lastOverlay;
    int nativeDraws,nativeReplacements;
    string NativeState=>bubbleEvents==null?"unavailable":
        !prefs.ReplaceNative || EnabledSpeech==SpeechChannel.None?"off":
        $"on ({nativeDraws} draws, {nativeReplacements} matches)";
    // Only needed for a draw containing both replaced and untouched lines.
    // Numbers identify the nodes for the paired PostDraw. No saved pointers.
    readonly record struct HiddenBubble(uint Addon,int Index,uint Node);
    readonly List<HiddenBubble> hiddenBubbles=new(8);

    void StartBubbles(IAddonLifecycle events){
        if(!ChatButtonSupported)return;
        bubbleEvents=events;
        try{
            events.RegisterListener(AddonEvent.PostDraw,PlayerBubbles,OnPlayerBubbles);
            events.RegisterListener(AddonEvent.PreDraw,PlayerBubbles,OnPlayerBubbles);
        }catch(Exception){
            StopBubbles();
            log.Warning("Player bubble replacement unavailable. Standard chat is unchanged.");
        }
    }
    void StopBubbles(){
        if(bubbleEvents is not {} events)return;
        bubbleEvents=null;
        events.UnregisterListener(AddonEvent.PreDraw,PlayerBubbles,OnPlayerBubbles);
        events.UnregisterListener(AddonEvent.PostDraw,PlayerBubbles,OnPlayerBubbles);
        nativeMatches.Clear();
    }

    // Only the player template, never MiniTalk or _MiniTalk (NPC dialogue).
    // Validate the 11-node template from the installed game's player ULD.
    static unsafe AtkTextNode* PlayerText(AtkResNode* node){
        if(node==null || (int)node->Type<1000)return null;
        var owner=node->GetAsAtkComponentNode();
        if(owner==null || owner->Component==null)return null;
        var c=owner->Component;
        if(c->UldManager.NodeList==null || c->UldManager.NodeListCount is <3 or >64 ||
           c->GetNodeById(9)==null || c->GetNodeById(11)==null)return null;
        return c->GetTextNodeById(3);
    }

    unsafe void RestoreBubbles(AtkUnitBase* unit){
        for(int i=hiddenBubbles.Count-1;i>=0;i--){
            var h=hiddenBubbles[i];
            if(h.Addon!=unit->Id)continue;
            hiddenBubbles.RemoveAt(i);
            if(unit->UldManager.NodeList==null || h.Index>=unit->UldManager.NodeListCount)continue;
            var node=unit->UldManager.NodeList[h.Index];
            if(node!=null && node->NodeId==h.Node && PlayerText(node)!=null)
                node->ToggleVisibility(true);
        }
    }

    unsafe void OnPlayerBubbles(AddonEvent phase,AddonArgs args){
        var unit=args.GetAddonPointer<AtkUnitBase>();
        if(unit==null)return;
        try{
            if(hiddenBubbles.Count!=0)RestoreBubbles(unit);
            if(phase!=AddonEvent.PreDraw || args.PreventOriginalRequested || bubbleEvents==null ||
               !prefs.ReplaceNative || EnabledSpeech==SpeechChannel.None || game.GameUiHidden ||
               localSpeaker==null || speech.Lines.Count==0)return;
            long now=Environment.TickCount64;
            if(now-lastOverlay>220)return;
            bool painted=false;
            foreach(var line in speech.Lines)
                if(line.Post.NativeId!=0 && line.DrawFrame==speechFrame){painted=true;break;}
            if(!painted)return;
            nativeDraws++;
            var nodes=unit->UldManager.NodeList;
            int count=unit->UldManager.NodeListCount;
            if(nodes==null || count is <1 or >128)return;
            Span<int> targets=stackalloc int[8];
            Span<int> keys=stackalloc int[8];
            int hits=0,visible=0;
            for(int i=0;i<count;i++){
                var node=nodes[i];
                if(node==null || (int)node->Type<1000 || !node->IsVisible())continue;
                visible++;
                var text=PlayerText(node);
                if(text==null || !text->IsVisible() || text->NodeText.Length is <1 or >2048)continue;
                var bytes=text->NodeText.AsSpan();
                string raw=bytes.Contains((byte)2)?SeString.Parse(bytes).TextValue:System.Text.Encoding.UTF8.GetString(bytes);
                string plain=SpeechFeed.Clean(raw,2048);
                if(!nativeMatches.Replaces(plain,speech.Lines,EnabledSpeech,muted,now,speechFrame))continue;
                int key=plain.GetHashCode(StringComparison.Ordinal);
                if(hits>=targets.Length || keys[..hits].Contains(key))return;
                keys[hits]=key;
                targets[hits++]=i;
            }
            if(hits==0)return;
            nativeReplacements+=hits;
            if(hits==visible){
                // The original Draw resumes automatically on the next frame.
                args.PreventOriginal();
                return;
            }
            for(int i=0;i<hits;i++){
                int index=targets[i];
                var node=nodes[index];
                hiddenBubbles.Add(new(unit->Id,index,node->NodeId));
                node->ToggleVisibility(false);
            }
        }catch(Exception){
            // A changed layout must leave the game's own chat available.
            if(hiddenBubbles.Count!=0)RestoreBubbles(unit);
        }
    }
}
