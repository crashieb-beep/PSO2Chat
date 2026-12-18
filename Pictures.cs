using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
namespace SignalChat;

public sealed partial class Plugin {
    readonly FileDialogManager dialog=new();
    readonly Dictionary<string,(IDalamudTextureWrap Texture, long Used)> images=new();
    Task<SymbolArt>? preparing;
    SymbolArt? candidate;
    int viewMode, page;
    string pictureName="My picture",search="";
    string? confirm;
    static readonly string[] Views=["Favorites","Saved","Recent"];
    IEnumerable<SymbolArt> Quick()=>shelf.Where(a=>favorites.Contains(a.Key)).Concat(recent).Concat(shelf.Where(a=>!favorites.Contains(a.Key)));
    void Browse(){
        if(preparing!=null)return;
        dialog.OpenFileDialog("Choose a picture","Images{.png,.jpg,.jpeg,.PNG,.JPG,.JPEG}",(bool ok,string path)=>{
            if(!ok||string.IsNullOrEmpty(path))return;
            if(preparing!=null)return;
            candidate=null;tab=2;pictureName="My picture";
            notice="Preparing a compact copy on this PC...";
            preparing=Task.Run(()=>{
                var input=ImageInput.Load(path);
                return ArtCode.Import(input.Rgba,input.Width,input.Height);
            });
        });
    }
    void PictureTick(){
        if(preparing is {IsCompleted:true} task){
            preparing=null;
            try{
                candidate=task.GetAwaiter().GetResult();
                notice="This preview uses the same bytes friends will receive.";
            }catch(Exception e){
                notice=e is InvalidDataException?"Try a clear, smaller JPG or PNG with a tighter crop.":"Cannot read the picture. Choose a local JPG or PNG.";
                log.Warning("Picture import failed ({Type})",e.GetType().Name);
            }
        }
        var now=Environment.TickCount64;
        foreach(var k in images.Where(kv=>now-kv.Value.Used>8000).Select(kv=>kv.Key).ToArray()){
            images[k].Texture.Dispose();images.Remove(k);
        }
        dialog.Draw();
    }
    ImTextureID Texture(SymbolArt a){
        string cacheKey=a.Key;
        if(!images.TryGetValue(cacheKey,out var entry)){
            if(images.Count>=32){
                var oldest=images.MinBy(t=>t.Value.Used);
                if(oldest.Value.Used>=Environment.TickCount64-32)return default;
                oldest.Value.Texture.Dispose();images.Remove(oldest.Key);
            }
            try{
                var img=WebPicture.Decode(a.Bytes);
                entry=(textures.CreateFromRaw(RawImageSpecification.Rgba32(img.Width,img.Height),img.Rgba,"PSO2 Chat picture"),0);
            }catch{return default;}
        }
        images[cacheKey]=(entry.Texture,Environment.TickCount64);
        return entry.Texture.Handle;
    }
    void Paint(SymbolArt a,Vector2 p,Vector2 box,float opacity=1f){
        var handle=Texture(a);if(handle.Handle==0)return;
        var sz=new Vector2(a.Width,a.Height)*Math.Min(box.X/a.Width,box.Y/a.Height);
        Vector2 tl=p+(box-sz)*.5f;
        uint ink=0xffffffu|((uint)(255f*Math.Clamp(opacity,0,1))<<24);
        ImGui.GetWindowDrawList().AddImage(handle,tl,tl+sz,Vector2.Zero,Vector2.One,ink);
    }
    void Thumb(SymbolArt pic,Vector2 sz){
        if(ImGui.IsRectVisible(sz)){
            var p=ImGui.GetCursorScreenPos();ImGui.GetWindowDrawList().AddRectFilled(p,p+sz,0xff251b11u,5);
            Paint(pic,p,sz);
        }
        ImGui.Dummy(sz);
    }
    void ClosePictures(){
        dialog.Reset();
        foreach(var e in images.Values)e.Texture.Dispose();
        images.Clear();
        var p=preparing;
        if(p!=null)_=p.ContinueWith(t=>{_ = t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
    }
    bool Store(SymbolArt a,bool pin=true){
        var stored=shelf.FirstOrDefault(x=>x.Key==a.Key);
        if(stored==null){
            if(protect||shelf.Count>=ChatInput.SavedLimit){notice="Cannot save. Check library capacity.";return false;}
            stored=a;recent.RemoveAll(x=>x.Key==a.Key);shelf.Insert(0,a);
        }

        if(pin)favorites.Add(stored.Key);
        Changed();notice=pin?"Saved to favorites.":"Added to saved pictures.";return true;
    }
    void QuickPost(SymbolArt a){
        var post=new Message("",-1,a);
        if(prefs.Snow && snow.Ready){if(ImGui.Button("Share to pairs"))Send(post);Same();}
        if(ImGui.Button("Copy cue"))CopyCue(post);
    }
    void Library(){
        if(ActionButton("Import picture"))Browse();Same();
        for(int i=0;i<Views.Length;i++){
            string label=Views[i]+"  "+(i==0?favorites.Count:i==1?shelf.Count:recent.Count);
            if(viewMode==i?ActionButton(label):ImGui.Button(label)){viewMode=i;page=0;confirm=null;}
            Same();
        }
        ImGui.SetNextItemWidth(156);if(ImGui.InputTextWithHint("##search","Find a picture",ref search,41))page=0;
        ImGui.SetNextItemWidth(240);ImGui.InputTextWithHint("##import","Paste a friend's picture code",ref import,ArtCode.MaxCodeLength+2);
        Same();if(ImGui.Button("Save code")){
            if(ArtCode.Decode(import.Trim()) is {} a){Store(a);import="";viewMode=0;page=0;}
            else notice="That is not a valid picture code.";
        }
        Same();ImGui.TextDisabled("A picture code includes the full compressed image.");
        var list=(viewMode==2?recent:shelf).Where(a=>(viewMode!=0||favorites.Contains(a.Key))
            && (a.Name.Contains(search,StringComparison.OrdinalIgnoreCase)||a.Key.Contains(search,StringComparison.OrdinalIgnoreCase))).ToArray();
        int pages=Math.Max(1,(list.Length+7)/8);page=Math.Clamp(page,0,pages-1);
        if(pages>1){
            if(ImGui.Button("< Back"))page=Math.Max(0,page-1);
            Same();ImGui.TextDisabled($"{page+1} / {pages}");Same();
            if(ImGui.Button("More >"))page=Math.Min(page+1,pages-1);
        }
        if(list.Length==0){
            ImGui.Spacing();ImGui.TextWrapped(viewMode==2?"Recent holds up to 24 received pictures. Save a picture to keep it.":"Choose Import picture to start your library. Try a different search if nothing appears.");
        }
        foreach(var a in list.Skip(page*8).Take(8)){
            ImGui.PushID(a.Key);ImGui.Separator();Thumb(a,new(190,104));Same();ImGui.BeginGroup();
            if(viewMode!=2){ImGui.TextColored(Amber,PictureShortcut(shelf.IndexOf(a)+1));Same();}
            Header(a.Name);Same();ImGui.TextDisabled($"{a.Width} × {a.Height}    {a.Bytes.Length:N0} B    {a.Key}");
            if(ActionButton("Use symbol")){Pick(a);tab=0;}
            Same();if(ImGui.Button("Preview"))Add(new(Speaker,"Local preview",new("",-1,a),true));
            Same();QuickPost(a);
            if(viewMode==2){if(ImGui.Button("Save & favorite"))Store(a);}
            else if(ImGui.Button(favorites.Contains(a.Key)?"Unfavorite":"Favorite")){
                if(!favorites.Add(a.Key))favorites.Remove(a.Key);Changed();
            }
            Same();if(ImGui.Button("Copy picture code")){ImGui.SetClipboardText(ArtCode.Encode(a));notice="Copied image data. Share only with someone who should see it.";}
            Same();
            if(ImGui.Button(confirm==a.Key?"Confirm removal":"Remove")){
                if(confirm!=a.Key)confirm=a.Key;
                else{
                    shelf.Remove(a);recent.Remove(a);favorites.Remove(a.Key);
                    if(selected?.Key==a.Key)Pick(null);
                    confirm=null;Changed();
                }
            }
            ImGui.EndGroup();ImGui.PopID();
        }
    }
    void Upload(){
        if(ActionButton("Choose PNG or JPEG"))Browse();
        Same();ImGui.TextDisabled("Local file   /   16 MiB max   /   24 megapixels max");
        ImGui.Spacing();
        if(preparing!=null){Header("Preparing preview...");return;}
        if(candidate is not {} pic){
            ImGui.TextWrapped("Choose a picture to see exactly what will be shared. Only a compact copy is saved. Use a tight crop so important details remain visible at chat size.");
            return;
        }
        Header("RECIPIENT PREVIEW");
        Thumb(pic,new(360,180));ImGui.Spacing();
        ImGui.TextUnformatted($"{pic.Width} × {pic.Height} px    /    {pic.Bytes.Length:N0} bytes    /    WebP quality {pic.Quality}");
        if(Math.Max(pic.Width,pic.Height)<144)ImGui.TextColored(Amber,"Small result. A closer crop can improve readability.");
        ImGui.TextWrapped("Your original stays untouched. The local name and file information are never sent.");
        ImGui.SetNextItemWidth(300);ImGui.InputText("Picture name",ref pictureName,41);
        bool pin=ActionButton("Save & favorite");Same();bool save=ImGui.Button("Save to library");Same();
        if(ImGui.Button("Cancel")){candidate=null;notice="Discarded preview.";return;}
        if(pin||save){
            pic.Name=SafeName(pictureName);
            if(Store(pic,pin)){candidate=null;tab=1;viewMode=pin?0:1;page=0;search="";}
        }
    }
}
