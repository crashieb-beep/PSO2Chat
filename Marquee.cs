using System.Numerics;
namespace SignalChat;

public sealed class Marquee<T> {
    public record Slot(T Value,long Start,long Until);
    public readonly Slot?[] Slots=new Slot?[8];
    readonly Queue<(T Card,long At)> waiting=new();
    public void Clear(){Array.Clear(Slots);waiting.Clear();}
    public void Add(T card,long now,int max,long duration){
        Tick(now,max,duration);
        if(!Place(card,now,max,duration)&&waiting.Count<8)waiting.Enqueue((card,now));
    }
    bool Place(T card,long now,int max,long duration){
        for(int i=0;i<max;i++)if(Slots[i]==null){Slots[i]=new(card,now,now+duration);return true;}
        return false;
    }
    public void Tick(long now,int max,long duration){
        for(int i=0;i<8;i++)if(i>=max||Slots[i]?.Until<=now)Slots[i]=null;
        while(waiting.TryPeek(out var w) && (now-w.At>=12000 || Place(w.Card,now,max,duration)))waiting.Dequeue();
    }
    public static (Vector2 Origin,float Scale) Locate(Vector2 view,int index,int limit,float scale,float height){
        int rows=(limit+1)/2;
        float k=Math.Min(Math.Min(view.X*.43f/434,view.Y*.96f/(rows*258)),scale*view.Y/1080f);
        float y=(view.Y-rows*258*k)*Math.Clamp(height,.03f,.85f);
        bool right=index%2==1;
        return(new(right?view.X*.98f-434*k:view.X*.02f,y+(index/2)*258*k),k);
    }
}
