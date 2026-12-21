using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace SignalChat;

public sealed partial class Plugin {
    readonly RelayClient relay=new();
    RelayPlayer? relayIdentity;
    readonly HashSet<RelayPlayer> relayRecipients=[];
    RelayPlayer[] nearbyRelay=[];
    long refreshPlayers;
    string relayUrl="ws://127.0.0.1:5187/pso2chat", relayKey="";
    (Message Item,long At,bool Command)? waitingForRelay;
    bool useLightless=true,usePlayerSync=true;

    void StopRelay(){
        relayKey="";
        relayIdentity=null;
        relayRecipients.Clear();
        nearbyRelay=[];
        refreshPlayers=0;
        waitingForRelay=null;
        relay.Disconnect();
    }

    void RelayOptions(){
        if(!ImGui.CollapsingHeader("Self-hosted relay for Lightless and PlayerSync")){
            relayKey="";
            return;
        }
        ImGui.TextWrapped("Use a server you trust. Its operator sees recipients and explicit relay post contents. /sa also uses selected pairs, with the picture and caption encrypted for the current chat. Regular FFXIV chat is never forwarded to it.");
        if(actors.LocalPlayer is {} me)
            ImGui.TextUnformatted($"Register as {me.Name.TextValue}   /   Home world ID {me.HomeWorld.RowId}");
        ImGui.Checkbox("LightlessSync##relay",ref useLightless);
        ImGui.SameLine();
        ImGui.Checkbox("PlayerSync and Mare-compatible##relay",ref usePlayerSync);
        ImGui.TextWrapped("Both players need to see each other. Only checked recipients' names and home world IDs are included with a relay post. Check friends who joined this server.");
        ImGui.TextColored(Amber,relay.Status);
        if(relay.Ready){
            ImGui.TextUnformatted($"Recipients this session   /   {relayRecipients.Count} selected");
            if(ImGui.SmallButton("Clear recipients"))relayRecipients.Clear();
            if(nearbyRelay.Length==0)ImGui.TextDisabled("Waiting for nearby synced players.");
            foreach(var player in nearbyRelay){
                bool selectedPlayer=relayRecipients.Contains(player);
                if(ImGui.Checkbox($"{player.Name}   /   {player.World}##relay-friend",ref selectedPlayer)){
                    if(!selectedPlayer)relayRecipients.Remove(player);
                    else if(relayRecipients.Count<32)relayRecipients.Add(player);
                    else notice="Select up to 32 recipients.";
                }
            }
        }else{
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##relay-url","wss://your-host/pso2chat",ref relayUrl,513);
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##relay-token","Your private member token",ref relayKey,65,
                ImGuiInputTextFlags.Password|ImGuiInputTextFlags.NoUndoRedo);
            if(ActionButton("Connect to my relay")){
                if(actors.LocalPlayer is not {} self)notice="Log in before connecting.";
                else if(!useLightless && !usePlayerSync)notice="Select at least one sync.";
                else{
                    var target=new RelayPlayer(self.Name.TextValue,self.HomeWorld.RowId);
                    relayRecipients.Clear();
                    nearbyRelay=[];
                    waitingForRelay=null;
                    relayIdentity=relay.Connect(relayUrl.Trim(),relayKey,target)?target:null;
                    notice=relay.Status;
                }
                relayKey="";
            }
            ImGui.SameLine();
        }
        if(ImGui.Button("Disconnect relay")){StopRelay();notice=relay.Status;}
        ImGui.TextWrapped("Use wss:// for a remote host. The loopback address is for a server on this PC. Connection details are never saved in the library.");
    }

    void SendRelay(Message? post=null){
        var item=post??Compose();
        if(!Ready(item))return;
        if(item.Art!=null && Encoding.UTF8.GetByteCount(item.Text)>255){notice="Shorten the caption to 255 UTF-8 bytes.";return;}
        if(!relay.Ready || relayIdentity==null || actors.LocalPlayer==null){
            notice="Connect your own relay in Sharing & display first.";
            return;
        }
        if(relayRecipients.Count==0){notice="Choose nearby recipients under Sharing & display first.";return;}
        if(waitingForRelay!=null){notice="The previous relay post is being checked.";return;}
        waitingForRelay=(item,Environment.TickCount64,post!=null);
        notice="Checking nearby synced players.";
    }

    // Resolve on the framework thread for each batch. Never trust an address or
    // player identity left over from a previous frame or supplied in a picture.
    Dictionary<RelayPlayer,IPlayerCharacter> VisibleRelayPlayers(){
        var addresses=new HashSet<nint>();
        void Include(string id){
            if(Addresses(id) is {} list)addresses.UnionWith(list);
        }
        if(useLightless)Include("LightlessSync");
        if(usePlayerSync){Include("PlayerSync");Include("MareSynchronos");}
        var result=new Dictionary<RelayPlayer,IPlayerCharacter>();
        if(addresses.Count==0)return result;
        var ambiguous=new HashSet<RelayPlayer>();
        foreach(var who in actors.PlayerObjects.OfType<IPlayerCharacter>()){
            if(who.ObjectIndex is 0 or >=400 || who.Address==0 || !addresses.Contains(who.Address) ||
               !who.IsValid() || !who.IsTargetable || who.GameObjectId is 0 or 0xe0000000 || who.HomeWorld.RowId==0)continue;
            var id=new RelayPlayer(who.Name.TextValue,who.HomeWorld.RowId);
            if(id==relayIdentity || muted.Contains(id.Name))continue;
            if(!result.TryAdd(id,who))ambiguous.Add(id);
        }
        foreach(var id in ambiguous)result.Remove(id);
        return result;
    }
    void TickRelay(long now){
        if(relayIdentity is not {} self)return;
        if(actors.LocalPlayer is not {} me || me.HomeWorld.RowId!=self.World || me.Name.TextValue!=self.Name){
            StopRelay();
            return;
        }
        Dictionary<RelayPlayer,IPlayerCharacter>? matches=null;
        if(relay.Ready && open && tab==3 && now>=refreshPlayers){
            refreshPlayers=now+1250;
            matches=VisibleRelayPlayers();
            nearbyRelay=matches.Keys.OrderBy(x=>x.Name,StringComparer.Ordinal).ThenBy(x=>x.World).ToArray();
        }
        if(waitingForRelay is {} send){
            waitingForRelay=null;
            if(!relay.Ready || now-send.At>1500)notice="Relay unavailable or request expired. Nothing sent.";
            else{
                matches??=VisibleRelayPlayers();
                var audience=matches.Keys.Where(relayRecipients.Contains).ToArray();
                if(audience.Length==0)notice="No selected players in view. Nothing sent.";
                else if(audience.Length>32)notice="Select up to 32 recipients.";
                else{
                    try{
                        string packet=Protocol.Pack(send.Item,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                        if(relay.Send(packet,audience)){
                            Add(new(Speaker,"Own relay · queued",send.Item,true));
                            if(!send.Command)combine=false;
                            notice=$"Queued for {audience.Length} selected player(s). Receipt is unconfirmed.";
                        }else notice="Relay busy or disconnected. Wait three seconds and retry.";
                    }catch(ArgumentException){notice="The relay post is too large or invalid.";}
                }
            }
            if(send.Command)CommandNote(notice);
        }
        for(int i=0;i<4 && relay.TryRead(out var id,out string packet);i++){
            matches??=VisibleRelayPlayers();
            if(!matches.TryGetValue(id,out var player))continue;
            if(channelInbox.Accept(id.Name,id.World,player.GameObjectId,packet,false,now))continue;
            var item=Protocol.Unpack(packet,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),out var nonce);
            if(item!=null)Receive(player,"Self-hosted relay",item,nonce);
        }
    }
}
