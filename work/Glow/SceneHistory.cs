namespace CaptureOneGlow;

internal sealed partial class SceneDraft
{
    internal readonly List<SceneTurn> Turns=[];
    internal int CurrentTurn, Rewriting, GuideRoleA, GuideRoleB=1;
    internal string? ProjectPath;
    internal FileVersion? SavedVersion;
    internal bool Results;
    internal SceneState? Baseline;
    internal SuperConfig? Super;
}

internal sealed record SuperConfig(int Model,int Factor,double Detail,bool LockColor,double Sharp=10,bool Protect=true);

// Records hold immutable pixel arrays and mask revisions by reference. Navigation never
// recomputes the older images from the current stack or from the text of the prompt.
internal sealed record SceneForm(int Mode,int Subject,int Preset,int Count,int Selected,int Engine,
    int Resolution,bool Fast,bool FromOriginal,bool UseGuide,int? Seed,double Variation,
    string Prompt,string FileName,ScenePlate? Reference,ScenePlate? Second=null,string SecondName="",SceneRecipe? Restored=null,int RoleA=0,int RoleB=1)
{
    internal static SceneForm Read(SceneDraft d)=>new(d.Mode,d.Subject,d.Preset,d.Count,d.Selected,
        d.Engine,d.Resolution,d.Fast,d.FromOriginal,d.UseGuide,d.FixedSeed,d.Variation,d.Prompt,d.FileName,d.Reference,d.Second,d.SecondName,d.Restored,d.GuideRoleA,d.GuideRoleB);

    internal void Apply(SceneDraft d)
    {
        d.Mode=Mode;d.Subject=Subject;d.Preset=Preset;d.Count=Count;d.Selected=Selected;
        d.Engine=Engine;d.Resolution=Resolution;d.Fast=Fast;d.FromOriginal=FromOriginal;
        d.UseGuide=UseGuide;d.FixedSeed=Seed;d.Variation=Variation;d.Prompt=Prompt;
        d.GuideRoleA=Math.Clamp(RoleA,0,5);d.GuideRoleB=Math.Clamp(RoleB,0,5);
        d.Second=Second;d.SecondName=SecondName;d.Restored=Restored;
        d.FileName=FileName;d.Reference=Reference;d.DefaultsApplied=true;
    }
}

internal sealed record SceneState(RegionMask? Region,ProtectionMask? Hand,BloomSettings Settings,
    SceneForm Form,int Person,GlowArea Area,double[][] Points)
{
    internal static SceneState Capture(BatchItem item)=>new(item.Regions,item.GetProtectionMask(),
        item.Adjustments?.Current??PresetLibrary.Default,SceneForm.Read(item.CompositeDraft),
        item.LocalPerson,item.LocalArea,item.RegionCorrections.ToArray());

    internal void Restore(BatchItem item)
    {
        item.Regions=Region;
        item.RestoreProtection(Hand);
        item.Adjustments=new AdjustmentHistory(Settings){Edited=true};
        item.LocalPerson=Person;item.LocalArea=Area;
        item.PartHistories.Clear();item.PreviousLook.Clear();item.PreviousFace=null;
        item.RegionCorrections.Clear();item.RegionCorrections.AddRange(Points);
        var d=item.CompositeDraft;
        d.Undo.Clear();d.Redo.Clear();
        Form.Apply(d);
    }
}

internal sealed record SceneTurn(int Id,int Parent,int RevisionOf,string Name,SceneState Before,SceneState After,
    bool CanRewrite,SuperConfig? Super=null)
{
    internal string Caption=>$"第 {Id} 轮 · {Name}"+(RevisionOf>0?$" · 改自 {RevisionOf}":Parent>0?$" · 接 {Parent}":"");

    internal static void Append(BatchItem item,string name,SceneState before,bool rewrite,SuperConfig? super=null)
    {
        var d=item.CompositeDraft;
        int id=d.Turns.Count+1;
        d.Baseline=SceneState.Capture(item);
        d.Turns.Add(new(id,d.CurrentTurn,d.Rewriting,name,before,d.Baseline,rewrite,super));
        d.CurrentTurn=id;
        d.Rewriting=0;
        d.Results=true;
    }

    internal static void KeepManualChanges(BatchItem item)
    {
        var d=item.CompositeDraft;
        if(d.Baseline is not { } previous) return;
        var live=SceneState.Capture(item);
        if(previous.Region==live.Region && previous.Hand==live.Hand && previous.Settings==live.Settings) return;
        int id=d.Turns.Count+1;
        d.Turns.Add(new(id,d.CurrentTurn,0,"手动调整",previous,live,false,d.Super));
        d.CurrentTurn=id;
        d.Baseline=live;
    }
}
