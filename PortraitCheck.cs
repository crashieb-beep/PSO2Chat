namespace SignalChat;

public sealed partial class Plugin {
    static string BuildName=>"PSO2 Chat "+typeof(Plugin).Assembly.GetName().Version?.ToString(3);
    Message? localCheck;
    long checkDeadline;
    bool checkDrawn;
    string checkStatus="";
    void ReportCheck(string result){
        notice=checkStatus=result;
        CommandNote(BuildName+" • "+result);
    }
    void RunPortraitCheck(Message? example=null){
        localCheck=null;
        checkDrawn=false;
        if(!LivePortraits.Supported){
            ReportCheck("Live cut-ins need game tools 7.58.1.9564. Installed "+LivePortraits.ToolVersion+".");
            return;
        }
        if(actors.LocalPlayer is not {} me || me.GameObjectId is 0 or 0xe0000000 || me.HomeWorld.RowId==0){
            ReportCheck("Wait until your character has loaded, then try /pso2chat test.");
            return;
        }
        if(!prefs.Live || !prefs.Overlays){
            Settings();
            ReportCheck("Choose Enable and test locally in Sharing & display. Nothing was sent.");
            return;
        }
        if(game.GameUiHidden){ReportCheck("Show the game interface and try again.");return;}
        var item=example??new Message("",1,null,Angle:1);
        if(item.Mood is <0 or >=9)return;
        localCheck=item;
        checkDeadline=Environment.TickCount64+5300;
        Add(new(Speaker,"Local preview",item,true));
        ReportCheck("Preparing a private cut-in. Nothing sent.");
    }
    void ObserveCheck(long now,bool logged){
        if(localCheck==null)return;
        if(!logged){localCheck=null;return;}
        string? result=checkDrawn?"Cut-in drawn on this PC.":!prefs.Live || !prefs.Overlays?
            "Live cut-ins or pop-ups were switched off.":game.GameUiHidden?"The game interface is hidden.":
            now<checkDeadline?null:"No frame drawn. "+(live.Status=="Cut-in playing."?"Close other previews, then retry.":live.Status);
        if(result==null)return;
        localCheck=null;
        ReportCheck(result);
    }
}
