using System.IO;
using System.Text.Json;

namespace CaptureOneGlow;

// Opt-in history and explicit favourites are distinct. Never save image paths, photos or masks.
internal static class PromptShelf
{
    private static string FileName(bool favorite) =>
        Path.Combine(PresetLibrary.Home,favorite?"favorite-prompts.json":"recent-prompts.json");

    internal static string[] Read(bool favorite)
    {
        string file=FileName(favorite);
        try
        {
            if(!File.Exists(file)) return [];
            return (JsonSerializer.Deserialize<string[]>(File.ReadAllText(file))??[])
                .Where(p=>!string.IsNullOrWhiteSpace(p)).Distinct().ToArray();
        }
        catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException)
        {
            GlowLog.Write("prompts.read",error:ex);
            return [];
        }
    }

    internal static void Change(string text,bool favorite,bool remove)
    {
        text=text.Trim();
        if(text.Length==0) return;
        var existing=Read(favorite).Where(p=>p!=text).ToList();
        if(!remove) existing.Insert(0,text);
        Directory.CreateDirectory(PresetLibrary.Home);
        string file=FileName(favorite),tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(tmp,JsonSerializer.Serialize(favorite?existing:existing.Take(20)));
            File.Move(tmp,file,true);
        }
        finally {FileSafety.DeleteTemporary(tmp);}
    }

    internal static void Remember(string text)
    {
        try { Change(text,false,false); }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            GlowLog.Write("prompts.remember",error:ex);
        }
    }

    internal static void ClearHistory() => File.Delete(FileName(false));
}
