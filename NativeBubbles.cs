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
    int nativeDraws,nativePainted,nativeLinked,nativeReadable,nativeReplacements,nativeShortened,nativeSkipped;
    string NativeState=>bubbleEvents==null?"unavailable":
        !prefs.ReplaceNative || EnabledSpeech==SpeechChannel.None?"off":
        $"on ({nativeDraws} draws, {nativePainted} with overlay, {nativeLinked} extra nodes, {nativeReadable} readable, {nativeReplacements} matches, {nativeShortened} shortened, {nativeSkipped} skipped)";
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
    // The ULD contains a hidden template. Live copies can be connected to
    // its root without being present in the static node table. Walk that
    // one level only and merge both sources once, including hidden nodes
    // so that the indices stay stable between PreDraw and PostDraw.
    const int NodeLimit=128;
    static unsafe int Collect(AtkUnitBase* unit,Span<nint> nodes,out int linked){
        linked=0;
        var table=unit->UldManager.NodeList;
        int size=unit->UldManager.NodeListCount,count=0;
        if(size>NodeLimit || (size!=0 && table==null))return -1;
        for(int i=0;i<size;i++){
            var node=table[i];
            if(node==null || (int)node->Type<1000 || nodes[..count].Contains((nint)node))continue;
            nodes[count++]=(nint)node;
        }
        var root=unit->RootNode;
        if(root==null)root=unit->UldManager.RootNode;
        if(root==null || root->ChildNode==null)return count;
        for(int direction=0;direction<2;direction++){
            var child=direction==0?root->ChildNode:root->ChildNode->NextSiblingNode;
            for(int depth=0;child!=null;depth++){
                if(depth>=NodeLimit || child->ParentNode!=root)return -1;
                if((int)child->Type>=1000 && !nodes[..count].Contains((nint)child)){
                    if(count==nodes.Length)return -1;
                    nodes[count++]=(nint)child;
                    linked++;
                }
                child=direction==0?child->PrevSiblingNode:child->NextSiblingNode;
            }
        }
        return count;
    }

    static unsafe AtkTextNode* PlayerText(AtkResNode* node){
        var owner=node->GetAsAtkComponentNode();
        if(owner==null || owner->Component==null)return null;
        var c=owner->Component;
        var table=c->UldManager.NodeList;
        int count=c->UldManager.NodeListCount;
        if(table==null || count is <1 or >64)return null;
        // The player template has exactly one text field (3). Copies can
        // remap IDs. Background pieces 9 and 11 are not message fields.
        AtkResNode* field=null;
        for(int i=0;i<count;i++){
            var part=table[i];
            if(part==null || part->Type!=NodeType.Text)continue;
            if(field!=null && field!=part)return null;
            field=part;
        }
        if(field==null || (field->NodeId!=3 && field->GetBaseNodeId()!=3))return null;
        return field->GetAsAtkTextNode();
    }

    unsafe void RestoreBubbles(AtkUnitBase* unit){
        Span<nint> nodes=stackalloc nint[NodeLimit];
        int count=Collect(unit,nodes,out _);
        for(int i=hiddenBubbles.Count-1;i>=0;i--){
            var h=hiddenBubbles[i];
            if(h.Addon!=unit->Id)continue;
            hiddenBubbles.RemoveAt(i);
            if(h.Index>=count)continue;
            var node=(AtkResNode*)nodes[h.Index];
            if(node->NodeId==h.Node)node->ToggleVisibility(true);
        }
    }

    unsafe void OnPlayerBubbles(AddonEvent phase,AddonArgs args){
        var unit=args.GetAddonPointer<AtkUnitBase>();
        if(unit==null)return;
        try{
            if(hiddenBubbles.Count!=0)RestoreBubbles(unit);
            if(phase!=AddonEvent.PreDraw || args.PreventOriginalRequested || bubbleEvents==null ||
               !prefs.ReplaceNative || EnabledSpeech==SpeechChannel.None || game.GameUiHidden)return;
            nativeDraws++;
            bool art=prefs.SymbolBubbles && nativeMatches.HasPaintedCue(speechFrame);
            if(localSpeaker==null || (!art && speech.Lines.Count==0))return;
            long now=Environment.TickCount64;
            if(now-lastOverlay>220)return;
            bool painted=art;
            foreach(var line in speech.Lines)
                if(line.Post.NativeId!=0 && line.DrawFrame==speechFrame){painted=true;break;}
            if(!painted)return;
            nativePainted++;
            Span<nint> nodes=stackalloc nint[NodeLimit];
            int count=Collect(unit,nodes,out int linked);
            if(count<1){nativeSkipped++;return;}
            nativeLinked+=linked;
            Span<int> targets=stackalloc int[8];
            Span<long> keys=stackalloc long[8];
            Span<bool> abbreviated=stackalloc bool[8];
            int used=0,visible=0;
            for(int i=0;i<count;i++){
                var node=(AtkResNode*)nodes[i];
                if(!node->IsVisible())continue;
                visible++;
                var text=PlayerText(node);
                if(text==null || !text->IsVisible() || text->NodeText.Length is <1 or >2048){
                    nativeSkipped++;continue;
                }
                nativeReadable++;
                var bytes=text->NodeText.AsSpan();
                string raw=bytes.Contains((byte)2)?SeString.Parse(bytes).TextValue:System.Text.Encoding.UTF8.GetString(bytes);
                string plain=SpeechFeed.Clean(raw,2048);
                bool shortened=false;
                long key=art && ChannelArt.CueId(plain,out var cueId)
                    ?nativeMatches.MatchCue(cueId,plain,EnabledSpeech,muted,now,speechFrame)
                    :nativeMatches.Match(plain,speech.Lines,EnabledSpeech,muted,now,speechFrame,out shortened);
                if(key==0)continue;
                // Full and shortened copies may both refer to one line. Keep
                // ambiguous nodes visible without undoing other speakers' matches.
                int prior=keys[..used].IndexOf(key);
                if(prior>=0){targets[prior]=-1;continue;}
                if(used>=targets.Length){nativeSkipped++;return;}
                keys[used]=key;
                abbreviated[used]=shortened;
                targets[used++]=i;
            }
            int hits=0;
            for(int i=0;i<used;i++){
                if(targets[i]<0)continue;
                if(abbreviated[i])nativeShortened++;
                targets[hits++]=targets[i];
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
                var node=(AtkResNode*)nodes[index];
                hiddenBubbles.Add(new(unit->Id,index,node->NodeId));
                node->ToggleVisibility(false);
            }
        }catch(Exception){
            nativeSkipped++;
            // A changed layout must leave the game's own chat available.
            if(hiddenBubbles.Count!=0)RestoreBubbles(unit);
        }
    }
}
