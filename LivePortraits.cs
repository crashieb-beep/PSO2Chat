using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.System.Memory;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using ClientFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;
using KernelTexture = FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Texture;
using Item = Lumina.Excel.Sheets.Item;
using static System.MathF;

namespace SignalChat;
public sealed partial class Plugin {
    // A portrait owns its preview only. Never reposition a world actor or sample the game window.
    sealed unsafe class LivePortraits(ITextureProvider textures, IClientState client,
        ICondition condition, IDataManager data, IObjectTable actors, IPluginLog log) : IDisposable {

        sealed class View(int id, Marquee<Card>.Slot post) {
            public readonly int Id=id;
            public readonly Marquee<Card>.Slot Post=post;
            public CharaViewPortrait* Preview;
            public CharaViewCharacterData* Outfit;
            public KernelTexture* Bound;
            public nint Owner, Camera, StageCamera;
            public bool Revealed;
            public int Settled;
            public bool Setup;
            public bool Visible;
            public float Front;
        }

        readonly View?[] views=new View?[8];
        readonly Marquee<Card>.Slot?[] skipped=new Marquee<Card>.Slot?[8];
        readonly Backdrops backgrounds=new(textures);
        readonly long[] available=new long[8];
        readonly Dictionary<(int Slot,ushort Set,byte Variant),uint> items=new();
        bool blocked;
        public string Status {get;private set;}="Use /ci2 1 for a local smile.";
        static readonly byte[] Expressions=[1,2,16,7,17,6,1,14,18];
        static readonly bool Supported=typeof(CharaViewPortrait).Assembly.GetName().Version==new Version(7,58,1,9564);
        readonly Dictionary<uint,(ushort Set,byte Variant)> modelByItem=new();
        static readonly int[] Slots=[2,3,4,6,7,8,9,10,11,12];

        static bool Busy(AgentId id){
            var module=AgentModule.Instance();
            if(module==null)return true;
            var agent=module->GetAgentByInternalId(id);
            return agent!=null && (agent->IsAgentActive() || agent->IsAddonShown());
        }
        static bool Reserved(int id)=>id switch{
            0=>Busy(AgentId.Status),
            1=>Busy(AgentId.Inspect)||Busy(AgentId.Fashion)||Busy(AgentId.RetainerStatus)||Busy(AgentId.CharaCard),
            2=>Busy(AgentId.Tryon)||Busy(AgentId.TryonRetainer)||Busy(AgentId.GearSet)||Busy(AgentId.MiragePrismMiragePlate),
            3=>Busy(AgentId.Colorant),
            4=>Busy(AgentId.BannerEditor)||Busy(AgentId.BannerList)||Busy(AgentId.BannerPreview)||Busy(AgentId.BannerUpdateView)||Busy(AgentId.FittingShop),
            5 or 6 or 7=>false,
            _=>true
        };
        bool Safe()=>Supported && client.IsLoggedIn && !client.IsPvP && !client.IsGPosing && actors.Length>=448 &&
            !condition[ConditionFlag.BetweenAreas] && !condition[ConditionFlag.BetweenAreas51] &&
            !condition[ConditionFlag.WatchingCutscene] && !condition[ConditionFlag.WatchingCutscene78] &&
            !condition[ConditionFlag.OccupiedInCutSceneEvent] && !condition[ConditionFlag.CreatingCharacter] &&
            !Busy(AgentId.PvPMKSIntroduction) && !Busy(AgentId.Emj) && !Busy(AgentId.EmjIntro) &&
            !Busy(AgentId.BannerParty) && !Busy(AgentId.BannerMIP) &&
            ClientFramework.Instance()!=null && OffscreenRenderingManager.Instance()!=null && RenderTargetManager.Instance()!=null;

        IPlayerCharacter? Resolve(Card sender){
            var who=sender.Own?actors.LocalPlayer:actors.SearchById(sender.ObjectId) as IPlayerCharacter;
            if(who==null || who.Address==0 || who.ObjectIndex>=400 || who.GameObjectId!=sender.ObjectId ||
                who.HomeWorld.RowId!=sender.World || who.Name.TextValue!=sender.Speaker)return null;
            var source=(Character*)who.Address;
            return source->ModelContainer.ModelCharaId==0 && source->DrawObject!=null && source->IsReadyToDraw()?who:null;
        }

        // Native previews require item rows, while visible gear is indexed by model and stain.
        void IndexItems(){
            if(items.Count!=0)return;
            foreach(var item in data.GetExcelSheet<Item>()){
                if(item.ModelMain==0 || item.EquipSlotCategory.RowId==0)continue;
                var c=item.EquipSlotCategory.Value;
                var id=(ushort)item.ModelMain;
                byte v=(byte)(item.ModelMain>>16);
                modelByItem.Add(item.RowId,(id,v));
                if(c.Head>0)items.TryAdd((0,id,v),item.RowId);
                if(c.Body>0)items.TryAdd((1,id,v),item.RowId);
                if(c.Gloves>0)items.TryAdd((2,id,v),item.RowId);
                if(c.Legs>0)items.TryAdd((3,id,v),item.RowId);
                if(c.Feet>0)items.TryAdd((4,id,v),item.RowId);
                if(c.Ears>0)items.TryAdd((5,id,v),item.RowId);
                if(c.Neck>0)items.TryAdd((6,id,v),item.RowId);
                if(c.Wrists>0)items.TryAdd((7,id,v),item.RowId);
                if(c.FingerR>0)items.TryAdd((8,id,v),item.RowId);
                if(c.FingerL>0)items.TryAdd((9,id,v),item.RowId);
            }
        }

        bool Open(View v,IPlayerCharacter who){
            IndexItems();
            var source=(Character*)who.Address;
            CharaViewModelData md=default;
            md.CopyFromCharacter(source);
            if(md.CustomizeData.Race is <1 or >8 || md.CustomizeData.Sex>1)return false;
            var ui=IMemorySpace.GetUISpace();
            if(ui==null)return false;
            var outfit=v.Outfit=who.ObjectIndex==0?CharaViewCharacterData.CreateFromLocalPlayer():CharaViewCharacterData.Create();
            if(outfit==null)return false;
            outfit->CustomizeData=md.CustomizeData;
            outfit->ClassJobId=source->ClassJob;
            outfit->HeadgearHidden=md.HeadgearHidden;
            outfit->WeaponHidden=true;
            outfit->VisorClosed=md.VisorClosed;
            outfit->HideVieraEars=md.VieraEarsHidden;
            md.GlassesIds.CopyTo(outfit->GlassesIds);
            for(int i=0;i<Slots.Length;i++){
                var model=md.EquipmentModelIds[i];
                uint row=0;
                if(model.Id!=0 && !items.TryGetValue((i,model.Id,model.Variant),out row)){
                    if(who.ObjectIndex==0)continue;
                    if(i==1 || i==0 && !md.HeadgearHidden)return false;
                }
                int slot=Slots[i];
                if(who.ObjectIndex==0 && modelByItem.TryGetValue(outfit->ItemIds[slot],out var prior) &&
                   prior==(model.Id,model.Variant))row=outfit->ItemIds[slot];
                outfit->ItemIds[slot]=row;
                outfit->ItemStain0Ids[slot]=model.Stain0;
                outfit->ItemStain1Ids[slot]=model.Stain1;
            }
            var preview=v.Preview=(CharaViewPortrait*)ui->Malloc((ulong)sizeof(CharaViewPortrait),8);
            if(preview==null)return false;
            IMemorySpace.Memset(preview,0,(ulong)sizeof(CharaViewPortrait));
            preview->Ctor();
            preview->Setup((uint)v.Id,outfit,null,0,0);
            v.Setup=true;
            v.Owner=Occupant(v.Id);
            return true;
        }
        nint Occupant(int id)=>actors.Length>440+id ? actors.GetObjectAddress(440+id) : 0;

        int FindSlot(bool local,long now){
            var manager=OffscreenRenderingManager.Instance();
            if(manager==null)return -1;
            ReadOnlySpan<int> order=local?[3,7,6,5,4,2,1,0]:[7,6,5,3,4,2,1,0];
            foreach(int i in order){
                if(now<available[i] || i>=manager->BackgroundTextures.Length ||
                   manager->BackgroundTextures[i].Value!=null || Occupant(i)!=0 || Reserved(i))continue;
                if(!views.Any(v=>v?.Id==i))return i;
            }
            return -1;
        }

        static bool Bound(View v){
            var manager=OffscreenRenderingManager.Instance();
            return manager!=null && v.Id<manager->BackgroundTextures.Length &&
                manager->BackgroundTextures[v.Id].Value==v.Bound;
        }
        static bool SameCamera(View v){
            var manager=OffscreenRenderingManager.Instance();
            if(manager==null || manager->Cameras.Length<=v.Id)return false;
            var current=manager->Cameras[v.Id].Value;
            if(v.StageCamera!=0 && current!=null && v.StageCamera!=(nint)current)return false;
            return v.Camera==0 || (nint)v.Preview->Camera==v.Camera;
        }

        static void Aim(View v, Character* actor){
            var preview=v.Preview;
            var scene=preview->Camera;
            var rc=scene->RenderCamera;
            var p=actor->Position;
            var (cam,target)=PortraitMath.Orbit(new(p.X,p.Y,p.Z),v.Front,v.Post.Value.Item.Angle,
                actor->GetHeight(),actor->DrawData.CustomizeData.Race==3,rc==null?0:Abs(rc->ProjectionMatrix.M11));
            preview->ImageRotation=0;
            preview->CameraTarget=new(target.X,target.Y,target.Z,0);
            preview->CameraPosition=new(cam.X,cam.Y,cam.Z,0);
            preview->ApplyCameraPositions();
            scene->Position=new(cam.X,cam.Y,cam.Z);
            scene->LookAtVector=new(target.X,target.Y,target.Z);
            scene->Vector_1=new(0,1,0);
            // Use native portrait tracking, which knows where this face's eyes
            // are. This is the separate UI subject, never the world speaker.
            actor->LookAt.CameraVector=scene->Position;
            actor->LookAt.BannerCameraFollowFlag=LookAtContainer.BannerCameraFollowFlags.Head |
                LookAtContainer.BannerCameraFollowFlags.Eyes;
        }
        bool Render(View v,long now){
            v.Visible=false;
            var preview=v.Preview;
            var manager=OffscreenRenderingManager.Instance();
            var f=ClientFramework.Instance();
            if(manager==null || f==null || !SameCamera(v) || !Bound(v) || Occupant(v.Id)!=v.Owner)return false;
            var msg=v.Post.Value.Item;
            if(preview->State>=4){
                if(preview->ClientObjectIndex!=v.Id)return false;
                var bg=backgrounds.Get(msg.Mood,(now-v.Post.Start)/1000f);
                if(bg==null)return false;
                preview->BackgroundState=0;
                manager->BackgroundTextures[v.Id]=bg;
                v.Bound=bg;
            }
            preview->Render((uint)f->FrameCounter);
            if(v.Owner==0)v.Owner=Occupant(v.Id);
            if(preview->State!=6 || v.Bound==null || v.Owner==0)return true;
            if(preview->ClientObjectIndex!=v.Id || !Bound(v) || v.Owner==0 || Occupant(v.Id)!=v.Owner)return false;
            var actor=preview->GetCharacter();
            if(actor==null || (nint)actor!=v.Owner || actor->ObjectIndex!=440+v.Id)return false;
            if(!v.Revealed){
                preview->ToggleCharacterVisibility(true);
                v.Revealed=true;
            }
            if(actor->DrawObject==null || preview->Camera==null || preview->Camera->RenderCamera==null)return true;
            if(!preview->CharacterLoaded && !preview->CharaViewPortraitCharacterLoaded && !actor->IsReadyToDraw())return true;
            if(!SameCamera(v))return false;
            v.Camera=(nint)preview->Camera;
            v.StageCamera=(nint)manager->Cameras[v.Id].Value;
            if(++v.Settled<3)return true;
            if(v.Settled==3){
                preview->SetPose(1);
                preview->ToggleAnimationPlayback(false);
                preview->ResetCamera();
                var a=preview->CameraPosition;
                var b=preview->CameraTarget;
                float dx=a.X-b.X,dz=a.Z-b.Z;
                v.Front=dx*dx+dz*dz>.01f?Atan2(dx,dz):actor->Rotation;
                preview->SetCameraZoom(138);
                preview->SetAmbientLightingColor(255,255,255);
                preview->SetAmbientLightingBrightness(82);
                preview->SetDirectionalLightingColor(255,249,242);
                preview->SetDirectionalLightingBrightness(90);
                preview->SetDirectionalLightingAngle(-15,25);
            }
            if(v.Settled==5){
                preview->SetExpression(Expressions[msg.Mood]);
                if(msg.Mood!=6 && msg.Text.Length!=0){
                    int duration=msg.Text.Length<12?0:msg.Text.Length<36?1:2;
                    actor->Timeline.SetLipsOverrideTimeline((ushort)((msg.Mood==2?632:629)+duration));
                }
            }
            Aim(v,actor);
            v.Visible=v.Settled>=8;
            return true;
        }
        public bool TryTexture(int i,Marquee<Card>.Slot post,out ImTextureID texture,out float aspect){
            texture=default;aspect=1;
            if(blocked || views[i] is not {Visible:true} v || v.Post!=post ||
               !Safe() || Reserved(v.Id) || !SameCamera(v) || !Bound(v) || v.Owner==0 || Occupant(v.Id)!=v.Owner)return false;
            var rt=RenderTargetManager.Instance()->GetCharaViewTexture((uint)v.Id);
            if(rt==null || rt->D3D11ShaderResourceView==null || rt->ActualHeight==0 || rt->ActualWidth==0)return false;
            texture=new ImTextureID((nint)rt->D3D11ShaderResourceView);
            aspect=(float)rt->ActualWidth/rt->ActualHeight;
            return true;
        }

        public void Update(bool enabled,Marquee<Card> posts,long now){
            if(blocked || !enabled || !posts.Slots.Any(s=>s?.Value.Item.Mood>=0)){
                CloseAll();Array.Clear(skipped);return;
            }
            try{
                if(!Supported){Status="Live portraits need a build for this version of the game tools.";return;}
                if(!Safe()){CloseAll();Status="Paused during a scene change or game portrait.";return;}
                for(int i=0;i<8;i++){
                    var post=posts.Slots[i];
                    if(views[i] is {} old && (old.Post!=post || Reserved(old.Id)))Close(i);
                    if(skipped[i]!=post)skipped[i]=null;
                    if(blocked || post==null || skipped[i]!=null || post.Value.Item.Mood<0)continue;
                    var who=Resolve(post.Value);
                    if(who==null){Close(i);Status="Waiting for a visible player.";continue;}
                    if(views[i]==null){
                        var id=FindSlot(post.Value.Own,now);
                        if(id<0){Status="Waiting for a free portrait slot.";continue;}
                        var next=views[i]=new View(id,post);
                        if(!Open(next,who)){Close(i);skipped[i]=post;Status="Appearance unavailable.";continue;}
                    }
                    var view=views[i]!;
                    if(!Render(view,now)){Close(i);skipped[i]=post;if(!blocked)Status="Preview interrupted.";continue;}
                    Status=view.Visible?"Live portrait active.":"Preparing the speaker…";
                }
            }catch(Exception ex){
                blocked=true;Status="Previews paused after a render error.";
                log.Warning(ex,"Stopping live portraits");
                CloseAll();
            }
        }
        void Close(int index){
            if(views[index] is not {} v)return;
            views[index]=null;
            available[v.Id]=Environment.TickCount64+350;
            if(v.Bound!=null && Bound(v))OffscreenRenderingManager.Instance()->BackgroundTextures[v.Id]=null;
            if(v.Preview!=null){
                if(v.Setup){
                    // Never let a stale destructor delete another preview's actor.
                    nint current=Occupant(v.Id);
                    if(current!=v.Owner || !SameCamera(v) || ClientFramework.Instance()==null || !client.IsLoggedIn){
                        blocked=true;Status="Live previews paused because a game window took the slot.";
                        log.Warning("Lost native portrait ownership. Quarantining it until game exit.");
                        return;
                    }
                    v.Preview->Release();
                    v.Preview->Dtor(0);
                }
                IMemorySpace.Free(v.Preview,(ulong)sizeof(CharaViewPortrait));
            }
            if(v.Outfit!=null)IMemorySpace.Free(v.Outfit,(ulong)sizeof(CharaViewCharacterData));
        }
        void CloseAll(){for(int i=0;i<views.Length;i++)Close(i);}
        public void Dispose(){CloseAll();backgrounds.Dispose();}
    }
}
