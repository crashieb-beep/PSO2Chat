using SignalChat;

static class PortraitChecks {
    public static void Run(){
        static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
        var pair=Guid.NewGuid();
        var self=Guid.NewGuid();
        Check(PortraitMatch.Compare(true,pair,self)==PortraitMatch.Appearance.DifferentCollection,"Same visible gear, different mods");
        Check(PortraitMatch.Compare(true,pair,pair)==PortraitMatch.Appearance.Matched,"Matching collection");
        Check(PortraitMatch.Compare(false,pair,pair)==PortraitMatch.Appearance.DifferentModel,"Different live gear");
        Check(PortraitMatch.Compare(false,null,null)==PortraitMatch.Appearance.DifferentModel,"Visible model difference without IPC");
        Check(PortraitMatch.Compare(true,pair,null)==PortraitMatch.Appearance.Unknown,"Preview not yet identified");
        Check(PortraitMatch.Compare(true,null,null)==PortraitMatch.Appearance.Unknown,"Optional plugin absent");
        Check(!PortraitMatch.ShouldRefresh(2,2400,800),"Ignore transient redraw");
        Check(PortraitMatch.ShouldRefresh(3,2400,800),"Refresh settled appearance");
        Check(!PortraitMatch.ShouldRefresh(3,400,1200),"Preserve nearly finished post");
        Check(!PortraitMatch.ShouldRefresh(3,1900,4200),"Keep existing setup deadline");
        Check(PortraitMatch.SameGear(0xF000000001020304UL,0x01020304),"Ignore unused gear bytes");
        Check(!PortraitMatch.SameGear(0x01020304,0x02020304),"First dye matters");
        Check(!PortraitMatch.SameGear(0x0102030405,0x0202030405),"Second dye matters");
        Check(!PortraitMatch.SameGear(0x010203,0x020203),"Model variant matters");
        Check(PortraitMatch.Color(1.8f,.125f,2.4f),"Preserve finite modded colors above one");
        Check(!PortraitMatch.Color(1,float.NaN,0) && !PortraitMatch.Color(float.PositiveInfinity,0,0),"Reject invalid channels");
        var models=new Dictionary<uint,ushort>{{0x120017,8}};
        var rows=new Dictionary<ushort,uint>{{8,0x120017},{9,0x120017}};
        Check(PortraitMatch.Facewear(0x120017,9,models,rows)==9,"Keep equivalent facewear row");
        Check(PortraitMatch.Facewear(0x120017,1,models,rows)==8,"Resolve visible facewear");
        Check(PortraitMatch.Facewear(0,9,models,rows)==0,"Respect deliberately hidden facewear");
        Check(PortraitMatch.Facewear(0xFF0018,9,models,rows)==9,"Never use raw model as a row");
        var order=PortraitMatch.RemoteOrder.ToArray();
        Check(order.Take(3).All(i=>i>=5) && order.Order().SequenceEqual(Enumerable.Range(0,8)),"Prefer independent preview slots");
    }
}
