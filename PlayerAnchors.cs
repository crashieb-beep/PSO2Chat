using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.Havok.Animation.Rig;
using Scene = FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using NativeCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace SignalChat;
public sealed partial class Plugin {
    // Only managed indices and bind orientations survive a draw. Never retain an actor
    // or pose pointer, or ask Havok to recompute a dirty model pose during UI drawing.
    readonly Dictionary<(nint,nint,int),AnchorBones> anchorBones = new();
    sealed class AnchorBones {
        public int Chest=-1, Spine=-1, EyeL=-1, EyeR=-1, Head=-1, LowerL=-1, LowerR=-1, LowerA=-1, LowerB=-1, UpperL=-1, UpperR=-1;
        public readonly List<int> Ears=new();
        public Quaternion BindHead=Quaternion.Identity;
    }

    unsafe AnchorBones? AnchorMap(hkaPose* pose){
        if(pose==null || pose->Skeleton==null || pose->ModelPose.Data==null)return null;
        var sk=pose->Skeleton;
        var bones=sk->Bones;
        if(bones.Data==null || bones.Length is <1 or >1024 || pose->ModelPose.Length!=bones.Length)return null;
        var key=((nint)sk,(nint)bones.Data,bones.Length);
        if(anchorBones.TryGetValue(key,out var map))return map;
        map=new();
        for(int i=0;i<bones.Length;i++){
            var name=bones.Data[i].Name.String;
            switch(name){
                case "j_sebo_c":map.Chest=i;break;
                case "j_sebo_b":map.Spine=i;break;
                case "j_f_eye_l":map.EyeL=i;break;
                case "j_f_eye_r":map.EyeR=i;break;
                case "j_kao":map.Head=i;break;
                case "j_f_dlip_01_l":map.LowerL=i;break;
                case "j_f_dlip_01_r":map.LowerR=i;break;
                case "j_f_dlip_a":map.LowerA=i;break;
                case "j_f_dlip_b":map.LowerB=i;break;
                case "j_f_ulip_01_l":map.UpperL=i;break;
                case "j_f_ulip_01_r":map.UpperR=i;break;
                default:
                    if(name!=null && (name.StartsWith("j_mimi_",StringComparison.Ordinal) ||
                                       name.StartsWith("j_f_mimi_",StringComparison.Ordinal)))map.Ears.Add(i);
                    break;
            }
        }
        if(map.Head>=0 && sk->ReferencePose.Data!=null && sk->ParentIndices.Data!=null &&
           sk->ReferencePose.Length==bones.Length && sk->ParentIndices.Length==bones.Length){
            var bind=Quaternion.Identity;
            int i=map.Head;
            for(int depth=0;depth<32 && (uint)i<(uint)bones.Length;depth++){
                var r=sk->ReferencePose.Data[i].Rotation;
                var q=new Quaternion(r.X,r.Y,r.Z,r.W);
                if(!(q.LengthSquared() is >.8f and <1.2f))break;
                bind=q*bind;
                i=sk->ParentIndices.Data[i];
                if(i==-1){map.BindHead=Quaternion.Normalize(bind);break;}
            }
        }
        if(anchorBones.Count>=128)anchorBones.Clear();
        anchorBones.Add(key,map);
        return map;
    }

    static unsafe bool ReadAnchor(hkaPose* pose,int i,out Vector3 local){
        local=default;
        if((uint)i>=(uint)pose->ModelPose.Length)return false;
        if(pose->ModelInSync==0 && (pose->BoneFlags.Data==null ||
           pose->BoneFlags.Length!=pose->ModelPose.Length ||
           (pose->BoneFlags.Data[i] & (uint)hkaPose.BoneFlag.BoneModelDirty)!=0))return false;
        var t=pose->ModelPose.Data[i].Translation;
        local=new(t.X,t.Y,t.Z);
        return local.LengthSquared() is >.0001f and <36f;
    }

    static unsafe bool LipCenter(hkaPose* pose,int left,int right,Vector3 head,out Vector3 center){
        center=default;
        bool a=ReadAnchor(pose,left,out var l), b=ReadAnchor(pose,right,out var r);
        if(!a && !b)return false;
        if(a && b && Vector3.DistanceSquared(l,r)>.015f)return false;
        center=a && b?(l+r)*.5f:a?l:r;
        return Vector3.DistanceSquared(center,head) is >.0009f and <.09f;
    }

    unsafe bool PlayerAnchors(IPlayerCharacter who,out Vector3 mouth,out Vector3 crown,out float height){
        mouth=crown=default;
        height=1.65f;
        if(who==null || who.Address==0 || !who.IsValid() || who.ObjectIndex>=400)return false;
        var feet=who.Position;
        if(!float.IsFinite(feet.LengthSquared()))return false;
        mouth=feet+Vector3.UnitY*(height*.915f);
        crown=feet+Vector3.UnitY*(height+.045f);
        if(!ChatButtonSupported)return true;

        var actor=(NativeCharacter*)who.Address;
        var draw=actor->DrawObject;
        if(draw==null || !actor->IsReadyToDraw() || !draw->IsVisible)return false;
        float measured=actor->GetHeight();
        if(measured is >.45f and <4f)height=measured;
        mouth=feet+Vector3.UnitY*(height*(height<1.2f?.83f:.915f));
        crown=feet+Vector3.UnitY*(height+.035f);
        if(draw->GetObjectType()!=Scene.ObjectType.CharacterBase)return true;
        var model=(Scene.CharacterBase*)draw;
        if(model->GetModelType()!=Scene.CharacterBase.ModelType.Human)return true;
        var race=((Scene.Human*)model)->Customize.Race;
        float allowance=race switch {4=>.060f, 8=>.180f, 6 or 7=>.040f, _=>.025f};
        crown=feet+Vector3.UnitY*(height+allowance);

        var sk=model->Skeleton;
        if(sk==null || sk->PartialSkeletons==null || sk->PartialSkeletonCount is <1 or >32)return true;
        var body=(hkaPose*)sk->PartialSkeletons[0].HavokPoses[0];
        var map=AnchorMap(body);
        if(map==null || !ReadAnchor(body,map.Head,out var head))return true;
        var tr=sk->Transform;
        var scale=new Vector3(tr.Scale.X,tr.Scale.Y,tr.Scale.Z);
        var rotation=new Quaternion(tr.Rotation.X,tr.Rotation.Y,tr.Rotation.Z,tr.Rotation.W);
        var origin=new Vector3(tr.Position.X,tr.Position.Y,tr.Position.Z);
        if(!(rotation.LengthSquared() is >.8f and <1.2f) || !(scale.X is >.01f and <8f) ||
           !(scale.Y is >.01f and <8f) || !(scale.Z is >.01f and <8f))return true;
        rotation=Quaternion.Normalize(rotation);
        Vector3 World(Vector3 p)=>origin+Vector3.Transform(p*scale,rotation);
        var pivot=World(head);
        if(!(Vector3.DistanceSquared(pivot,feet)<25))return true;

        var hr=body->ModelPose.Data[map.Head].Rotation;
        var current=new Quaternion(hr.X,hr.Y,hr.Z,hr.W);
        var turn=current.LengthSquared() is >.8f and <1.2f
            ?Quaternion.Normalize(current*Quaternion.Inverse(map.BindHead)):Quaternion.Identity;
        float unit=race==3?1.12f:Math.Clamp(height/(1.65f*scale.Y),.83f,1.27f);
        // The head pivot follows emotes and sitting. Use a rounded skull envelope
        // instead of rotating a long vertical offset below the hair when bowing.
        var skull=World(head+Vector3.Transform(new Vector3(0,.052f,.025f)*unit,turn));
        float skullY=skull.Y+.116f*unit*scale.Y;
        float earY=float.NegativeInfinity;
        var lips=head+Vector3.Transform(new Vector3(0,-.032f,race==7?.09f:.05f)*unit,turn);
        int priority=0;
        for(int p=0;p<sk->PartialSkeletonCount;p++){
            var pose=(hkaPose*)sk->PartialSkeletons[p].HavokPoses[0];
            var indices=AnchorMap(pose);
            if(indices==null)continue;
            // Face partials share the base pose's model space. Applying the head
            // transform a second time here would make the pointer drift with turns.
            if(priority<3 && LipCenter(pose,indices.LowerL,indices.LowerR,head,out var lip)){
                lips=lip;priority=3;
            }else if(priority<2 && LipCenter(pose,indices.LowerA,indices.LowerB,head,out lip)){
                lips=lip;priority=2;
            }else if(priority<1 && LipCenter(pose,indices.UpperL,indices.UpperR,head,out lip)){
                lips=lip;priority=1;
            }
            foreach(int i in indices.Ears)
                if(ReadAnchor(pose,i,out var ear) && Vector3.DistanceSquared(ear,head)<.36f)
                    earY=MathF.Max(earY,World(ear).Y);
        }
        mouth=World(lips);
        float extra=race==8 && earY>skullY+.08f?.035f:allowance;
        crown=new(skull.X,MathF.Max(skullY+extra,earY+.025f),skull.Z);
        return true;
    }
}
