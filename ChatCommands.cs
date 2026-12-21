using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace SignalChat;

public sealed partial class Plugin {
    // Keep diagnostics private. Only explicit chat commands enter the game chat box.
    void CommandNote(string text)=>chat.Print(text,"PSO2 Chat");

    // Let FFXIV route this one line now. Don't queue, retry, echo, forward to
    // sync plugins or synthesize a bubble. OnChat handles the actual game line.
    unsafe void StyleCommand(string cmd,string args){
        try{
            if(!ChatButtonSupported || framework.IsFrameworkUnloading || !framework.IsInFrameworkUpdateThread ||
               actors.LocalPlayer==null){
                CommandNote("Game chat is unavailable. Nothing sent.");
                return;
            }
            var ui=UIModule.Instance();
            var shell=ui==null?null:ui->GetRaptureShellModule();
            int? macroLine=shell==null?null:shell->MacroCurrentLine;
            if(!ChatInput.TryStylePost(cmd,args,macroLine,out var line,out var error)){
                CommandNote(error);
                return;
            }
            const AllowedEntities plain=AllowedEntities.UppercaseLetters | AllowedEntities.LowercaseLetters |
                AllowedEntities.Numbers | AllowedEntities.SpecialCharacters | AllowedEntities.OtherCharacters |
                AllowedEntities.CJK;
            var message=new Utf8String(line);
            try{
                message.SanitizeString(plain);
                if(!string.Equals(message.ToString(),line,StringComparison.Ordinal)){
                    CommandNote("FFXIV would change that text. Nothing sent.");
                    return;
                }
                ui->ProcessChatBoxEntry(&message,0,false);
            }finally{message.Dtor();}
        }catch(Exception){
            // Don't let a dispatch failure expose command arguments in host logs.
            try{CommandNote("Couldn't confirm the post. Check your chat log before trying again.");}
            catch(Exception){ /* Host chat is unavailable. Never retry. */ }
        }
    }

    void SymbolCommand(string command,string args){
        if(command.Equals("/sa",StringComparison.OrdinalIgnoreCase)){
            if(string.IsNullOrWhiteSpace(args)){
                if(selected!=null)PostChannelArt(new("",-1,selected));
                else CommandNote("Choose a picture first or use /sa1. /pso2chat list shows saved slots.");
                return;
            }
            command="sa";
        }
        HandleChatCommand($"{command} {args}");
    }

    string PictureShortcut(int slot){
        string alias=$"/sa{slot}";
        return aliases.Contains(alias)?alias:$"/pso2chat sa {slot}";
    }

    void ListPictures(ChatInput input,string args){
        const int perPage=8;
        var (word,tail)=ChatInput.Split(args);
        var album=word switch {
            "favorites" or "f"=>ChatInput.Album.Favorites,
            "recent" or "r"=>ChatInput.Album.Recent,
            _=>ChatInput.Album.Saved
        };
        string prefix=album==ChatInput.Album.Favorites?"f":album==ChatInput.Album.Recent?"r":"";
        string pageArg=album==ChatInput.Album.Saved && word!="saved"?args:tail;
        var entries=input.Pictures(album).ToArray();
        int pages=Math.Max(1,(entries.Length+perPage-1)/perPage),number=1;
        if(pageArg!="" && (!ChatInput.Number(pageArg,out number) || number>pages)){
            CommandNote($"Use /pso2chat list [saved|favorites|recent] [page]. {album} has {pages} page(s).");
            return;
        }
        if(entries.Length==0){
            CommandNote($"{album} is empty. Use /pso2chat import to add a picture.");
            return;
        }
        int start=(number-1)*perPage;
        string example=album==ChatInput.Album.Saved?PictureShortcut(start+1):$"/pso2chat sa {prefix}{start+1}";
        CommandNote($"{album} {number}/{pages}  •  Post to chat pairs with {example}");
        for(int i=start;i<Math.Min(entries.Length,start+perPage);i++){
            var item=entries[i];
            string selector=album==ChatInput.Album.Saved?PictureShortcut(i+1):$"{prefix}{i+1}";
            CommandNote($"{selector}   {SafeName(item.Name)}   {item.Key}");
        }
    }

    bool HandleChatCommand(string args){
        var (verb,rest)=ChatInput.SplitCommand(args);
        if(verb is "" or "clear" or "settings" || verb=="preview" && rest=="" ||
           verb.StartsWith("ci",StringComparison.Ordinal))return false;
        var input=new ChatInput(shelf,recent,favorites);
        switch(verb){
            case "toge" or "moya":
                if(args.Any(char.IsControl) || args.IndexOfAny(['\u2028','\u2029'])>=0){
                    CommandNote("Use a single line of plain text. Nothing sent.");break;
                }
                StyleCommand("/"+verb,rest);break;
            case "test" when rest=="":
                RunPortraitCheck();break;
            case "status" when rest=="":
                CommandNote($"{BuildName} • Tools {LivePortraits.ToolVersion} • Live {prefs.Live} • Pop-ups {prefs.Overlays} • Native bubble replacement {NativeState} • {live.Status}");
                CommandNote(IncomingReport);
                if(prefs.Snow)CommandNote($"Snowcloak • {snow.Checked} updates checked, {snow.Missed} unavailable. Rate limited • {throttle.Limited}. {snow.Status}");
                break;
            case "relay":
                var relayPost=input.Post(rest,out var delivery,out var errorText);
                if(relayPost==null || delivery is not (ChatInput.Delivery.Local or ChatInput.Delivery.Channel) ||
                    ChatInput.SplitCommand(rest).Word=="preview"){
                    CommandNote(errorText==""?"Use /pso2chat relay sa1 or /pso2chat relay ci2 1.":errorText);break;
                }
                SendRelay(relayPost);
                if(waitingForRelay==null)CommandNote(notice);
                break;
            case "bubble":
                SpeechPreview(rest);CommandNote(notice);break;
            case "help" or "?":
                CommandNote("/toge Hello and /moya Hmm send a visible tagged line in your current FFXIV channel. Check the destination first.");
                CommandNote("Private tests • /pso2chat preview toge Hello or /pso2chat preview moya Hmm. Enable the channel under Speech channels for shared bubbles.");
                CommandNote("/pso2chat test runs a private cut-in. /pso2chat status shows your build and preview status.");
                CommandNote("/pso2chat relay sa1 or /pso2chat relay ci2 1 sends through your connected self-hosted relay.");
                CommandNote("/pso2chat bubble Hello • test a private bubble above your head.");
                CommandNote("/ci1 to /ci9 + angle 1–5 + optional text. Use /pso2chat preview ci8 2 for a local test.");
                CommandNote("/pso2chat list [saved|favorites|recent] [page]  •  /pso2chat import  •  /pso2chat library");
                CommandNote("Paired Symbol Art in the current chat • /sa1  •  /sa1 Hello  •  /sa1 ci8 2 Hello for both  •  /pso2chat sa f1 for a favorite or sa r1 for a recent picture");
                CommandNote("Everyone in that channel sees a one-time cue. Use /pso2chat preview sa1 for a private test.");
                CommandNote("/pso2chat save r1  •  favorite 1  •  unfavorite 1  •  Picture numbers can change. Check the library before posting.");
                CommandNote("/pso2chat cue sa 1 prints a local cue. /pso2chat share sa 1 sends to all eligible Snowcloak pairs when enabled.");
                break;
            case "library" or "import" when rest=="":
                tab=verb=="library"?1:2;confirm=null;Open();break;
            case "list":
                ListPictures(input,rest);break;
            case "favorite" or "unfavorite" or "save":
                if(protect){CommandNote("Library changes are paused to protect your file.");break;}
                if(input.Find(rest) is not {} art){CommandNote("Choose a picture from /pso2chat list.");break;}
                if(verb=="unfavorite"){
                    if(favorites.Remove(art.Key)){Changed();CommandNote("Removed from favorites.");}
                    else CommandNote("This picture is already off the favorites list.");
                }else{
                    Store(art,verb=="favorite");
                    CommandNote(notice);
                }
                break;
            case "sa" or "art" or "preview" or "share" or "cue":
                var post=input.Post(args,out var mode,out string error);
                if(post==null){CommandNote(error);break;}
                if(mode==ChatInput.Delivery.Cue){
                    CommandNote(Protocol.Cue(post));
                }else if(mode==ChatInput.Delivery.Share){
                    Send(post);
                    CommandNote(notice);
                }else if(mode==ChatInput.Delivery.Channel){
                    PostChannelArt(post);
                }else if(verb=="preview" && post.Mood>=0){
                    RunPortraitCheck(post);
                }else if(!prefs.Overlays){
                    CommandNote("Enable pop-ups in /pso2chat settings to see the preview.");
                }else if(!Ready(post))CommandNote(notice);
                else Add(new(Speaker,"Local preview",post,true));
                break;
            default:
                CommandNote("Unknown option. Use /pso2chat help.");break;
        }
        return true;
    }
}
