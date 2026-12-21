using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.System.Memory;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Scene = FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using ClientFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;
using KernelTexture = FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Texture;
using Item = Lumina.Excel.Sheets.Item;
using Colors = FFXIVClientStructs.FFXIV.Shader.CustomizeParameter;
using static System.MathF;

namespace SignalChat;
public sealed partial class Plugin {
    // A portrait owns its preview only. Never reposition a world actor or sample the game window.
    sealed unsafe class LivePortraits(Plugin plugin,ITextureProvider textures, IClientState client,
        ICondition condition, IDataManager data, IObjectTable actors, IPluginLog log) : IDisposable {

        sealed class View(int id, int displayIndex, Marquee<Card>.Slot post) {
            // Native render slots are allocated independently of the on-screen order.
            public readonly bool Right=CutInLayout.IsRight(displayIndex);
            public readonly int Id=id;
            public Marquee<Card>.Slot Post=post;
            public bool Changed=true;
            public CharaViewModelData Model;
            public CharaViewPortrait* Preview;
            public CharaViewCharacterData* Outfit;
            public KernelTexture* Bound, Saved;
            public nint Owner, Camera, StageCamera;
            public bool Revealed;
            public int Settled;
            public PortraitLighting? AppliedLighting;
            public bool Setup;
            public bool Visible;
            public bool UsedFallbackGear;
            public PortraitMatch.Appearance Appearance;
            public nint SourceDraw;
            public readonly ulong[] Glasses=new ulong[2];
            public long NextAppearanceCheck;
            public int SourceChanges;
            public long Opened;
            public bool Displayed;
            public float Front;
            public readonly ChestTracking Tracking=new();
            public PortraitSample? Sample;
        }

        readonly View?[] views=new View?[8];
        readonly Marquee<Card>.Slot?[] skipped=new Marquee<Card>.Slot?[8];
        readonly Marquee<Card>.Slot?[] retried=new Marquee<Card>.Slot?[8];
        readonly Backdrops backgrounds=new(textures);
        readonly Marquee<Card>.Slot?[] refreshed=new Marquee<Card>.Slot?[8];

        // Penumbra reports the collection that loaded a draw object. Never
        // reassign a player, a UI slot or a sync collection. UI actors 440-447
        // are outside the API's supported cutscene-parent range.
        Guid? DrawCollection(Character* actor){
            if(actor==null || actor->DrawObject==null)return null;
            try{
                var info=plugin.pi.GetIpcSubscriber<nint,(nint Owner,(Guid Id,string Name) Collection)>(
                    "Penumbra.GetDrawObjectInfo.V5");
                if(!info.HasFunction)return null;
                var result=info.InvokeFunc((nint)actor->DrawObject);
                return result.Owner==(nint)actor?result.Collection.Id:null;
            }catch(Exception){return null;} // The optional service may unload.
        }

        void CheckAppearance(View v,Character* speaker,Character* copy,long now){
            if(now<v.NextAppearanceCheck)return;
            v.NextAppearanceCheck=now+500;
            var source=VisibleHuman(speaker);
            var portrait=VisibleHuman(copy);
            if(source==null || portrait==null){v.Appearance=PortraitMatch.Appearance.Unknown;return;}
            bool same=source->Customize.Data.SequenceEqual(portrait->Customize.Data)
                && source->VisorToggled==portrait->VisorToggled && source->HideVieraEars==portrait->HideVieraEars
                && source->HairId==portrait->HairId && source->FaceId==portrait->FaceId;
            for(int i=0;same && i<source->EquipmentModels.Length;i++)
                same=PortraitMatch.SameGear(source->EquipmentModels[i].Value,portrait->EquipmentModels[i].Value);
            for(int i=0;same && i<source->GlassesModels.Length;i++)
                same=PortraitMatch.SameGear(source->GlassesModels[i].Value,portrait->GlassesModels[i].Value);
            v.Appearance=PortraitMatch.Compare(same,DrawCollection(speaker),DrawCollection(copy));
        }
        readonly long[] available=new long[8];
        readonly Dictionary<(int Slot,ushort Set,byte Variant),uint> items=new();
        bool blocked;
        public string Status {get;private set;}="Choose an expression and select Preview.";
        public string RemoteStatus {get;private set;}="No incoming portrait yet.";

        void Report(Marquee<Card>.Slot post,string reason){
            Status=reason;
            if(!post.Value.Own)RemoteStatus=reason;
        }
        static readonly byte[] Expressions=[1,2,16,7,17,6,1,14,18];
        public static readonly Version? ToolVersion=typeof(CharaViewPortrait).Assembly.GetName().Version;
        public static readonly bool Supported=ToolVersion==new Version(7,58,1,9564);

        readonly Dictionary<uint,ushort> facewearByModel=new();
        readonly Dictionary<ushort,uint> facewearByRow=new();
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
            var who=plugin.PortraitPlayer(sender);
            if(who==null)return null;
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
            foreach(var row in data.GetExcelSheet<Lumina.Excel.Sheets.Glasses>()){
                if(row.RowId==0 || row.RowId>ushort.MaxValue || (ushort)row.Model==0)continue;
                uint model=row.Model&0xFF_FFFFu;
                facewearByModel.TryAdd(model,(ushort)row.RowId);
                facewearByRow.TryAdd((ushort)row.RowId,model);
            }
        }

        static Scene.Human* VisibleHuman(Character* actor){
            var draw=actor->DrawObject;
            if(draw==null || draw->GetObjectType()!=Scene.ObjectType.CharacterBase)return null;
            var body=(Scene.CharacterBase*)draw;
            return body->GetModelType()==Scene.CharacterBase.ModelType.Human?(Scene.Human*)body:null;
        }

        bool Open(View v,IPlayerCharacter who){
            IndexItems();
            var source=(Character*)who.Address;
            CharaViewModelData md=default;
            md.CopyFromCharacter(source);
            var original=md;
            // Character.DrawData can hold the base appearance even when the
            // visible model uses different gear, stains and customization.
            var human=VisibleHuman(source);
            if(human==null)return false;
            md.CustomizeData=human->Customize;
            human->EquipmentModels.CopyTo(md.EquipmentModelIds);
            md.VisorClosed=human->VisorToggled;
            md.HeadgearHidden=human->Head.Id==0;
            md.VieraEarsHidden=human->HideVieraEars;
            for(int i=0;i<v.Glasses.Length;i++){
                v.Glasses[i]=human->GlassesModels[i].Value;
                md.GlassesIds[i]=PortraitMatch.Facewear(v.Glasses[i],md.GlassesIds[i],facewearByModel,facewearByRow);
            }
            if(md.CustomizeData.Race is <1 or >8 || md.CustomizeData.Sex>1)return false;
            md.WeaponHidden=true;
            md.WeaponModelIds.Clear();
            v.Model=md;
            v.SourceDraw=(nint)human;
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
                if(who.ObjectIndex!=0){
                    var priorModel=original.EquipmentModelIds[i];
                    bool compatible=(i!=0 || !original.HeadgearHidden) &&
                        original.CustomizeData.Race==md.CustomizeData.Race &&
                        original.CustomizeData.Sex==md.CustomizeData.Sex;
                    row=PortraitMatch.RemoteItem(items,i,model.Id,model.Variant,priorModel.Id,priorModel.Variant,
                        compatible,out var fallback);
                    if(fallback){
                        v.UsedFallbackGear=true;
                        model=row==0?default:priorModel;
                        if(i==0){
                            outfit->HeadgearHidden=row==0;
                            outfit->VisorClosed=row!=0 && original.VisorClosed;
                        }
                    }
                }else if(model.Id!=0 && !items.TryGetValue((i,model.Id,model.Variant),out row)){
                    v.UsedFallbackGear=true;
                    continue;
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
            // Native item rows bootstrap the preview, but custom equipment
            // can have no item row. Use the speaker's actual visible models
            // and both stains without writing model numbers into item IDs.
            if(!v.Post.Value.Own || v.UsedFallbackGear)preview->SetModelData(&md);
            return true;
        }
        nint Occupant(int id)=>actors.Length>440+id ? actors.GetObjectAddress(440+id) : 0;

        int FindSlot(long now,bool independent=false){
            var manager=OffscreenRenderingManager.Instance();
            if(manager==null)return -1;
            // Penumbra can map character, dye and try-on views to self.
            // Prefer independent slots on receipt and retry in local order.
            var order=independent?PortraitMatch.RemoteOrder:PortraitMatch.Order;
            // This client keeps camera objects even for idle slots. Check the
            // actual preview actor and game windows, then track the camera in use.
            foreach(int i in order){
                if(now<available[i] || i>=manager->BackgroundTextures.Length ||
                   i>=manager->Cameras.Length || Occupant(i)!=0 || Reserved(i))continue;
                if(!views.Any(v=>v?.Id==i))return i;
            }
            return -1;
        }

        // FFXIV installs its own backdrop during startup and can retain it after
        // the actor and camera have gone. Only compare our binding once installed.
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

        static void Bind(View v,OffscreenRenderingManager* manager,KernelTexture* next){
            if(v.Bound==next)return;
            // The manager retains one reference. Preserve its original reference
            // across the animation, independently of the cache's own references.
            var previous=v.Bound;
            if(previous==null)v.Saved=manager->BackgroundTextures[v.Id].Value;
            next->IncRef();
            manager->BackgroundTextures[v.Id]=next;
            v.Bound=next;
            if(previous!=null)previous->DecRef();
        }
        static void Restore(View v,bool owned){
            if(v.Bound==null)return;
            if(owned && Bound(v)){
                OffscreenRenderingManager.Instance()->BackgroundTextures[v.Id]=v.Saved;
                v.Bound->DecRef();
            }else if(v.Saved!=null){
                // A replacement binding is the new owner's responsibility.
                v.Saved->DecRef();
            }
            v.Bound=v.Saved=null;
        }
        void Aim(View v, Character* actor){
            var preview=v.Preview;
            var scene=preview->Camera;
            var rc=scene->RenderCamera;
            var p=actor->Position;
            plugin.TrackChest(VisibleHuman(actor),v.Tracking,v.Settled);
            var focus=v.Tracking.Focus;
            var (cam,target)=PortraitMath.Orbit(new(p.X,p.Y,p.Z),v.Front,v.Post.Value.Item.Angle,
                focus.HasValue?0:actor->GetHeight(),actor->DrawData.CustomizeData.Race==3,
                rc==null?0:Abs(rc->ProjectionMatrix.M11),v.Right,focus);
            v.Sample=focus.HasValue && rc!=null ? focus.Value.Sample(scene->ViewMatrix,rc->ProjectionMatrix,
                System.Numerics.Vector3.Distance(cam,target)):null;
            preview->ImageRotation=0;
            preview->CameraTarget=new(target.X,target.Y,target.Z,0);
            preview->CameraPosition=new(cam.X,cam.Y,cam.Z,0);
            preview->ApplyCameraPositions();
            scene->Position=new(cam.X,cam.Y,cam.Z);
            scene->LookAtVector=new(target.X,target.Y,target.Z);
            scene->Vector_1=new(0,1,0);
            // The eyes keep contact with the portrait camera. Tracking with the
            // head too would turn the face back out of its inward angle.
            actor->LookAt.CameraVector=scene->Position;
            actor->LookAt.BannerCameraFollowFlag=LookAtContainer.BannerCameraFollowFlags.Eyes;
        }
        // Read the colors applied by appearance tools after customization. Only
        // update the private portrait's own draw buffer, never the source actor.
        static void MatchColors(Scene.Human* source,Scene.Human* copy){
            if(source==null || copy==null || source==copy)return;
            if(source->Customize.Race!=copy->Customize.Race || source->Customize.Sex!=copy->Customize.Sex)return;
            var from=source->CustomizeParameterCBuffer;
            var to=copy->CustomizeParameterCBuffer;
            if(from==null || to==null || from==to ||
                from->ByteSize<sizeof(Colors) || to->ByteSize<sizeof(Colors))return;
            var src=from->TryGetBuffer<Colors>();
            var dst=to->TryGetBuffer<Colors>();
            if(src.IsEmpty || dst.IsEmpty || src.Overlaps(dst))return;
            // A hairstyle alias or an uninitialized float in the shader's
            // padding must not drop all of the speaker's custom colors. Work
            // channel by channel, preserving glow values above 1 and the
            // portrait's own face-paint UV multipliers in the eye W lanes.
            var colors=src[0];
            var hair=colors.MainColor;
            if(PortraitMatch.Color(hair.X,hair.Y,hair.Z))dst[0].MainColor=hair;
            var highlights=colors.MeshColor;
            if(PortraitMatch.Color(highlights.X,highlights.Y,highlights.Z))dst[0].MeshColor=highlights;
            var left=colors.LeftColor;
            if(PortraitMatch.Color(left.X,left.Y,left.Z)){
                left.W=dst[0].LeftColor.W;
                dst[0].LeftColor=left;
            }
            var right=colors.RightColor;
            if(PortraitMatch.Color(right.X,right.Y,right.Z)){
                right.W=dst[0].RightColor.W;
                dst[0].RightColor=right;
            }
            var skin=colors.SkinColor;
            if(PortraitMatch.Color(skin.X,skin.Y,skin.Z) && float.IsFinite(skin.W))dst[0].SkinColor=skin;
            var lip=colors.LipColor;
            if(PortraitMatch.Color(lip.X,lip.Y,lip.Z) && float.IsFinite(lip.W))dst[0].LipColor=lip;
            var feature=colors.OptionColor;
            if(PortraitMatch.Color(feature.X,feature.Y,feature.Z))dst[0].OptionColor=feature;
        }

        static bool Matches(View v,IPlayerCharacter who){
            var human=VisibleHuman((Character*)who.Address);
            if(human==null || (nint)human!=v.SourceDraw || !human->Customize.Data.SequenceEqual(v.Model.CustomizeData.Data))return false;
            var gear=human->EquipmentModels;
            for(int i=0;i<gear.Length;i++)
                if(!PortraitMatch.SameGear(gear[i].Value,v.Model.EquipmentModelIds[i].Value))return false;
            for(int i=0;i<v.Glasses.Length;i++)
                if(!PortraitMatch.SameGear(human->GlassesModels[i].Value,v.Glasses[i]))return false;
            return human->VisorToggled==v.Model.VisorClosed && human->HideVieraEars==v.Model.VieraEarsHidden;
        }

        bool Render(View v,long now,IPlayerCharacter who,PortraitLighting lighting){
            v.Visible=false;
            var preview=v.Preview;
            var manager=OffscreenRenderingManager.Instance();
            var f=ClientFramework.Instance();
            if(manager==null || f==null || !SameCamera(v) || Occupant(v.Id)!=v.Owner ||
               preview->ClientObjectIndex!=v.Id || (v.Bound!=null && !Bound(v)))return false;
            var msg=v.Post.Value.Item;
            preview->Render((uint)f->FrameCounter);
            if(v.Owner==0)v.Owner=Occupant(v.Id);
            if(preview->State!=6 || v.Owner==0)return true;
            if(preview->ClientObjectIndex!=v.Id || Occupant(v.Id)!=v.Owner || !SameCamera(v) ||
                (v.Bound!=null && !Bound(v)))return false;
            var actor=preview->GetCharacter();
            if(actor==null || (nint)actor!=v.Owner || actor->ObjectIndex!=440+v.Id)return false;
            var bg=backgrounds.Get(msg.Mood,(now-v.Post.Start)/1000f);
            if(bg==null)return false;
            Bind(v,manager,bg);
            if(!v.Revealed){
                preview->ToggleCharacterVisibility(true);
                v.Revealed=true;
            }
            if(actor->DrawObject==null || preview->Camera==null || preview->Camera->RenderCamera==null)return true;
            if(!actor->IsReadyToDraw())return true;
            if(!SameCamera(v))return false;
            v.Camera=(nint)preview->Camera;
            v.StageCamera=(nint)manager->Cameras[v.Id].Value;
            if(++v.Settled<3)return true;
            if(v.Settled==3){
                preview->ToggleCharacterVisibility(true);
                preview->SetPose(1);
                preview->ToggleAnimationPlayback(false);
                preview->ResetCamera();
                var a=preview->CameraPosition;
                var b=preview->CameraTarget;
                float dx=a.X-b.X,dz=a.Z-b.Z;
                v.Front=dx*dx+dz*dz>.01f?Atan2(dx,dz):actor->Rotation;
                preview->SetCameraZoom(138);
            }
            // Apply on setup and when the user adjusts an active portrait.
            // Reuse the actor, camera, expression and display clock.
            if(v.AppliedLighting!=lighting){
                preview->SetAmbientLightingColor(255,255,255);
                preview->SetAmbientLightingBrightness((byte)lighting.Fill);
                preview->SetDirectionalLightingColor(255,249,242);
                preview->SetDirectionalLightingBrightness((byte)lighting.Main);
                preview->SetDirectionalLightingAngle((short)lighting.Vertical,(short)lighting.Horizontal);
                v.AppliedLighting=lighting;
            }
            if(v.Settled>=5){
                MatchColors(VisibleHuman((Character*)who.Address),VisibleHuman(actor));
            }
            // Let the neutral portrait settle before the first expression changes the face.
            if(v.Settled>=11 && v.Changed){
                v.Changed=false;
                if(actor->Timeline.LipsOverride!=0)actor->Timeline.SetLipsOverrideTimeline(0);
                preview->SetExpression(Expressions[msg.Mood]);
                if(msg.Mood!=6 && msg.Text.Length!=0){
                    int duration=msg.Text.Length<12?0:msg.Text.Length<36?1:2;
                    actor->Timeline.SetLipsOverrideTimeline((ushort)((msg.Mood==2?632:629)+duration));
                }
            }
            Aim(v,actor);
            v.Visible=v.Settled>=15;
            if(v.Visible)CheckAppearance(v,(Character*)who.Address,actor,now);
            return true;
        }
        public bool TryTexture(int i,Marquee<Card>.Slot post,out ImTextureID texture,out float aspect,out bool small,out PortraitSample? sample){
            texture=default;aspect=1;small=false;sample=null;
            if(blocked || views[i] is not {Visible:true} v || v.Post!=post)return false;
            if(!Safe() || Reserved(v.Id) || !SameCamera(v) || !Bound(v) || v.Owner==0 || Occupant(v.Id)!=v.Owner){
                if(!post.Value.Own)RemoteStatus="Portrait slot unavailable.";
                return false;
            }
            var rt=RenderTargetManager.Instance()->GetCharaViewTexture((uint)v.Id);
            if(rt==null || rt->D3D11ShaderResourceView==null || rt->ActualHeight==0 || rt->ActualWidth==0){
                if(!post.Value.Own)RemoteStatus="Waiting for the portrait texture.";
                return false;
            }
            texture=new ImTextureID((nint)rt->D3D11ShaderResourceView);
            aspect=(float)rt->ActualWidth/rt->ActualHeight;
            small=v.Model.CustomizeData.Race==3;
            sample=v.Sample;
            v.Displayed=true;
            Status=v.Appearance switch{
                PortraitMatch.Appearance.DifferentCollection=>"Portrait uses a different Penumbra collection. Custom files may differ.",
                PortraitMatch.Appearance.DifferentModel=>"Portrait differs from the visible player model.",
                PortraitMatch.Appearance.Matched=>"Cut-in playing with matching gear and Penumbra collection.",
                _=>v.UsedFallbackGear?"Cut-in playing. Some custom gear could not be verified.":"Cut-in playing."
            };
            if(!post.Value.Own)RemoteStatus=Status;
            return true;
        }

        public void Update(bool enabled,Marquee<Card> posts,long now,PortraitLighting lighting){
            if(blocked || !enabled || !posts.Slots.Any(s=>s?.Value.Item.Mood>=0)){
                if((blocked || !enabled) && posts.Slots.Any(s=>s!=null && !s.Value.Own && s.Value.Item.Mood>=0))
                    RemoteStatus=blocked?"Portrait rendering paused.":"Portrait display unavailable.";
                CloseAll();Array.Clear(skipped);Array.Clear(retried);Array.Clear(refreshed);return;
            }
            bool remote=posts.Slots.Any(s=>s!=null && !s.Value.Own && s.Value.Item.Mood>=0);
            try{
                if(!Supported){
                    Status="Live portraits need a build for this version of the game tools.";
                    if(remote)RemoteStatus=Status;
                    return;
                }
                if(!Safe()){
                    CloseAll();Status="Paused during a scene change or game portrait.";
                    if(remote)RemoteStatus=Status;
                    return;
                }
                for(int i=0;i<8;i++){
                    var post=posts.Slots[i];
                    if(views[i] is {} old && (post==null || !post.CanRenderPortrait(now) || Reserved(old.Id)))Close(i);
                    if(skipped[i]!=post)skipped[i]=null;
                    if(retried[i]!=post)retried[i]=null;
                    if(refreshed[i]!=post)refreshed[i]=null;
                    if(blocked || post==null || !post.CanRenderPortrait(now) || skipped[i]!=null || post.Value.Item.Mood<0)continue;
                    var who=Resolve(post.Value);
                    if(who==null){Close(i);if(!blocked)Report(post,"Waiting for a visible player.");continue;}
                    // A sync redraw can temporarily expose incomplete customization.
                    // Wait inside the existing setup deadline, before native allocation.
                    if(!post.Value.Own && views[i]?.Post!=post){
                        var human=VisibleHuman((Character*)who.Address);
                        if(human==null || human->Customize.Race is <1 or >8 || human->Customize.Sex>1){
                            Close(i);
                            if(!blocked)Report(post,"Waiting for the speaker's appearance.");
                            continue;
                        }
                    }
                    if(views[i] is {} active && active.Post!=post){
                        // Refresh in place, preserving the camera, actor and mod
                        // collection. Recreate only if the speaker or gear changed.
                        if(active.Post.Speaker is {} key && post.Speaker==key && Matches(active,who)){
                            active.Post=post;active.Opened=now;active.Displayed=false;
                            active.Changed=true;
                            active.SourceChanges=0;
                            active.NextAppearanceCheck=0;
                            active.Appearance=PortraitMatch.Appearance.Unknown;
                            active.Visible=false;
                            active.Settled=Math.Min(active.Settled,5);
                        }else Close(i);
                    }
                    if(blocked)break;
                    // Sync can finish after an actor first becomes drawable.
                    // Rebuild once for a sustained change without extending
                    // the post, duplicating the portrait or resending anything.
                    if(!post.Value.Own && views[i] is {} pending && refreshed[i]!=post){
                        pending.SourceChanges=Matches(pending,who)?0:pending.SourceChanges+1;
                        if(PortraitMatch.ShouldRefresh(pending.SourceChanges,post.Until-now,now-post.Start)){
                            refreshed[i]=post;
                            Close(i);
                            if(blocked)break;
                        }
                    }
                    // At most one fresh attempt for a stalled remote render. Do
                    // not evict a visible portrait or touch a native slot we lost.
                    if(!post.Value.Own && views[i] is {Displayed:false,Setup:true} stalled &&
                       retried[i]!=post && now-stalled.Opened>=2100 && now-post.Start<3700 &&
                       stalled.Owner!=0 && Occupant(stalled.Id)==stalled.Owner && SameCamera(stalled) &&
                       (stalled.Bound==null || Bound(stalled)) && FindSlot(now)>=0){
                        retried[i]=post;
                        Close(i);
                        if(blocked)break;
                    }
                    if(views[i]==null){
                        var id=FindSlot(now,!post.Value.Own && retried[i]!=post);
                        if(id<0){Report(post,"Waiting for a free portrait slot.");continue;}
                        var next=views[i]=new View(id,i,post){Opened=now};
                        if(!Open(next,who)){Close(i);skipped[i]=post;Report(post,"Appearance unavailable.");continue;}
                    }
                    var view=views[i]!;
                    if(!Render(view,now,who,lighting)){
                        Close(i);skipped[i]=post;
                        if(!blocked)Report(post,"Portrait slot changed. Close other game previews and retry.");
                        continue;
                    }
                    if(!view.Visible)Report(post,view.Owner==0?"Waiting for the portrait actor.":
                        view.Preview->State!=6?"Waiting for the portrait to load.":
                        view.Settled==0?"Waiting for the model to draw.":"Preparing the speaker…");
                }
            }catch(Exception ex){
                blocked=true;Status="Previews paused after a render error.";
                if(remote)RemoteStatus=Status;
                log.Warning(ex,"Stopping live portraits");
                CloseAll();
            }
            foreach(var row in data.GetExcelSheet<Lumina.Excel.Sheets.Glasses>()){
                if(row.RowId==0 || row.RowId>ushort.MaxValue || (ushort)row.Model==0)continue;
                uint model=row.Model&0xFF_FFFFu;
                facewearByModel.TryAdd(model,(ushort)row.RowId);
                facewearByRow.TryAdd((ushort)row.RowId,model);
            }
        }
        void Close(int index){
            if(views[index] is not {} v)return;
            views[index]=null;
            available[v.Id]=Environment.TickCount64+350;
            if(v.Preview!=null){
                if(v.Setup){
                    // Never let a stale destructor delete another preview's actor.
                    nint current=Occupant(v.Id);
                    if(current!=v.Owner || !SameCamera(v) || ClientFramework.Instance()==null || !client.IsLoggedIn){
                        Restore(v,false);
                        blocked=true;Report(v.Post,"Live previews paused because a game window took the slot.");
                        log.Warning("Lost native portrait ownership. Quarantining it until game exit.");
                        return;
                    }
                    Restore(v,true);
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
