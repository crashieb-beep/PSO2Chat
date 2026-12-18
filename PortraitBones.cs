using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using Scene=FFXIVClientStructs.FFXIV.Client.Graphics.Scene;

namespace SignalChat;
public sealed partial class Plugin {
    // A preview can finish animation evaluation before all model matrices
    // are refreshed. Resolve clean local joints into scratch values, without
    // ever asking the game to regenerate its pose or using stale transforms.
    static unsafe bool ChestPoint(hkaPose* body,int joint,out Vector3 point,out float size){
        size=1;
        if(ReadAnchor(body,joint,out point)){
            var s=body->ModelPose.Data[joint].Scale;
            size=Math.Max(s.X,Math.Max(s.Y,s.Z));
            return true;
        }
        int count=body->ModelPose.Length;
        var parents=body->Skeleton->ParentIndices;
        var local=body->LocalPose;
        if(parents.Data==null || parents.Length!=count || local.Data==null || local.Length!=count)return false;
        point=Vector3.Zero;
        var scale=Vector3.One;
        for(int depth=0;depth<48 && (uint)joint<(uint)count;depth++){
            if(body->LocalInSync==0 && (body->BoneFlags.Data==null || body->BoneFlags.Length!=count ||
                (body->BoneFlags.Data[joint] & (uint)hkaPose.BoneFlag.BoneLocalDirty)!=0))return false;
            var tr=local.Data[joint];
            var q=new Quaternion(tr.Rotation.X,tr.Rotation.Y,tr.Rotation.Z,tr.Rotation.W);
            var s=new Vector3(tr.Scale.X,tr.Scale.Y,tr.Scale.Z);
            if(!(q.LengthSquared() is >.8f and <1.2f))return false;
            scale*=s;
            point=Vector3.Transform(point*s,Quaternion.Normalize(q))+new Vector3(tr.Translation.X,tr.Translation.Y,tr.Translation.Z);
            joint=parents.Data[joint];
            if(joint==-1){
                size=Math.Max(scale.X,Math.Max(scale.Y,scale.Z));
                return point.LengthSquared() is >.0001f and <36f;
            }
        }
        return false;
    }

    // Only called with the owned off-screen character once its draw object is ready.
    unsafe void TrackChest(Scene.Human* model,ChestTracking rig,int settled){
        if(model==null)return;
        var sk=model->Skeleton;
        if(sk==null || sk->PartialSkeletons==null || sk->PartialSkeletonCount is <1 or >32)return;
        var body=(hkaPose*)sk->PartialSkeletons[0].HavokPoses[0];
        var map=AnchorMap(body);
        if(map==null)return;
        bool upper=rig.Calibrated?rig.UpperSpine:map.Chest>=0;
        if(!ChestPoint(body,upper?map.Chest:map.Spine,out var chest,out _))return;
        if(!rig.Locked && ChestPoint(body,map.Head,out var head,out float size)){
            Vector3? eyes=null;
            for(int p=0;p<sk->PartialSkeletonCount;p++){
                var pose=(hkaPose*)sk->PartialSkeletons[p].HavokPoses[0];
                var ids=AnchorMap(pose);
                if(ids==null || !ReadAnchor(pose,ids.EyeL,out var l) || !ReadAnchor(pose,ids.EyeR,out var r))continue;
                if(Vector3.DistanceSquared(l,r) is >.000025f and <.09f &&
                   Vector3.DistanceSquared((l+r)*.5f,head) is >.00008f and <.12f){
                    eyes=(l+r)*.5f;
                    break;
                }
            }
            rig.Calibrate(chest,upper,head,eyes,size,model->Customize.Race,settled);
        }
        var t=sk->Transform;
        rig.Follow(chest,new(t.Position.X,t.Position.Y,t.Position.Z),
            new(t.Rotation.X,t.Rotation.Y,t.Rotation.Z,t.Rotation.W),new(t.Scale.X,t.Scale.Y,t.Scale.Z));
    }
}
