namespace SignalChat;

// A synchronized player can already be in the object table while the ID
// lookup is unavailable. Never select a player by display name alone.
internal static class PortraitMatch {
    public static bool Identity(SpeakerKey expected, bool local, ushort slot, ulong id, uint world, string name) =>
        expected.IsValid && slot<400 && local==(slot==0) && expected.ObjectId==id &&
        expected.World==world && expected.Speaker==name;

    // The same native preview slots work for received and local portraits.
    public static ReadOnlySpan<int> Order => [3,0,2,4,7,6,5,1];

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
