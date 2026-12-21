namespace SignalChat;

// A synchronized player can already be in the object table while the ID
// lookup is unavailable. Never select a player by display name alone.
internal static class PortraitMatch {
    public static bool Identity(SpeakerKey expected, bool local, ushort slot, ulong id, uint world, string name) =>
        expected.IsValid && slot<400 && local==(slot==0) && expected.ObjectId==id &&
        expected.World==world && expected.Speaker==name;

    // The same native preview slots work for received and local portraits.
    public static ReadOnlySpan<int> Order => [3,0,2,4,7,6,5,1];

    public static ReadOnlySpan<int> RemoteOrder => [5,6,7,1,3,0,2,4];

    internal enum Appearance { Unknown, Matched, DifferentCollection, DifferentModel }
    public static Appearance Compare(bool matchingModels,Guid? source,Guid? preview){
        if(source.HasValue && preview.HasValue && source!=preview)return Appearance.DifferentCollection;
        if(!matchingModels)return Appearance.DifferentModel;
        return source.HasValue && preview.HasValue?Appearance.Matched:Appearance.Unknown;
    }

    // The packed model contains a ushort set, variant and two dyes. Its
    // remaining three bytes are padding and can vary between draw objects.
    public static bool SameGear(ulong a,ulong b)=>((a^b)&0xFF_FFFF_FFFFUL)==0;

    // GlassesIds requires a Lumina row, not a raw model ID. Retain the
    // original row on ambiguous model aliases or an unknown custom set.
    public static ushort Facewear(ulong visible,ushort original,IReadOnlyDictionary<uint,ushort> byModel,
                                  IReadOnlyDictionary<ushort,uint> byRow){
        uint model=(uint)(visible&0xFF_FFFFUL);
        if((ushort)model==0)return 0;
        if(byRow.TryGetValue(original,out var prior) && prior==model)return original;
        return byModel.TryGetValue(model,out var row)?row:original;
    }

    public static bool Color(float r,float g,float b)=>
        float.IsFinite(r) && float.IsFinite(g) && float.IsFinite(b);

    public static bool ShouldRefresh(int changedFrames,long remaining,long age)=>
        changedFrames>=3 && remaining>=900 && age is >=0 and <3600;

    // Never feed a raw model set number to the native preview as an Item row.
    public static uint RemoteItem(IReadOnlyDictionary<(int Slot,ushort Set,byte Variant),uint> rows,
        int slot, ushort set, byte variant, ushort original, byte originalVariant, bool canUseOriginal,
        out bool fallback) {
        fallback=false;
        if(set==0)return 0;
        if(rows.TryGetValue((slot,set,variant),out var item))return item;
        fallback=true;
        return canUseOriginal && original!=0 && rows.TryGetValue((slot,original,originalVariant),out var prior)
            ?prior:0;
    }
}
