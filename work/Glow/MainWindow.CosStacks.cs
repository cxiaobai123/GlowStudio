using static CaptureOneGlow.SpaceEffect;

namespace CaptureOneGlow;
public partial class MainWindow
{
    private static FxSet[] CosStacks(){
        SpaceSettings Layer(SpaceEffect mode,int variant,int plane,int count,int size,int amount,int seed,int angle=0,int blur=-1){
            var level=plane==1?ParticleOcclusion.Background:plane==3?ParticleOcclusion.Foreground:ParticleOcclusion.Midground;
            var scene=new FxScene(plane,plane==3?73:55,blur>=0?blur:plane switch{1=>24,3=>66,_=>0},false,Random:true,Occlusion:level);
            return new(mode,amount*.01,.33,angle,.48,.61,.5,.5,null,count,size,seed,variant,Scene:scene);
        }
        FxSet Set(string name,params SpaceSettings[] layers)=>new(name,SpaceSettings.Pack(layers.ToList(),layers.Length-1),false);
        return [
            Set("银杏 · 晴秋",Layer(Ginkgo,0,1,27,152,74,33),Layer(Ginkgo,2,2,24,166,83,48),Layer(Ginkgo,0,3,8,188,48,19)),
            Set("花野 · 晴空",Layer(Peach,0,1,30,106,56,63,blur:6),Layer(Sunflower,0,2,12,132,78,38),Layer(Daisy,0,3,12,138,56,80)),
            Set("蔷薇 · 旧梦",Layer(Rose,0,1,23,106,65,48),Layer(Rose,0,2,17,131,88,60),Layer(Rose,0,3,7,142,48,92)),
            Set("初雪 · 冬日逆光",Layer(Snow,1,1,78,118,60,32),Layer(Snow,0,2,31,158,82,92),Layer(Snow,1,3,8,200,46,17)),
            Set("冰境 · 霜晶魔法",Layer(Bokeh,1,1,24,100,28,113,blur:10),Layer(Ice,1,2,28,106,66,54),Layer(Snow,2,3,14,152,52,260)),
            Set("春日 · 樱吹雪",Layer(Sakura,1,1,21,128,65,28),Layer(Sakura,0,2,33,154,87,18),Layer(Sakura,2,3,10,146,53,39)),
            Set("秋祭 · 枫林落日",Layer(Firefly,0,1,37,160,49,13),Layer(Maple,0,2,26,164,88,27),Layer(Maple,1,3,9,121,66,79)),
            Set("竹影 · 剑客",Layer(Bamboo,1,1,48,168,58,80,blur:4),Layer(Bamboo,0,2,34,188,76,68),Layer(Bamboo,2,3,12,240,56,37)),
            Set("萤森 · 蓝蝶",Layer(Firefly,0,1,54,136,64,60),Layer(Butterfly,1,2,28,124,70,56),Layer(Firefly,0,3,12,212,50,14)),
            Set("夜雨 · 霓虹街头",Layer(Bokeh,0,1,50,132,36,95,blur:12),Layer(Rain,0,2,54,106,64,45,-18),Layer(Drizzle,2,3,14,178,38,35,-18)),
            Set("焰舞 · 战斗余烬",Layer(Ember,0,1,56,146,58,57,-15),Layer(Ember,1,2,30,114,72,16,-20),Layer(Ember,2,3,12,176,46,82,-12)),
            Set("舞台 · 金箔谢幕",Layer(Beam,0,1,26,128,36,43,24),Layer(Foil,0,2,41,158,75,70),Layer(Foil,1,3,16,182,44,99)),
            Set("星河 · 月下祈愿",Layer(Galaxy,1,1,14,184,41,63),Layer(StarDust,1,2,45,101,58,44),Layer(Twinkle,0,3,12,188,46,38)),
            Set("海梦 · 气泡光斑",Layer(Bokeh,0,1,35,137,39,63),Layer(Bubble,0,2,44,135,66,58),Layer(Bubble,1,3,12,151,41,19)),
            Set("花嫁 · 白羽",Layer(Bokeh,2,1,18,86,24,21,blur:6),Layer(Feather,0,2,40,112,82,319),Layer(Feather,1,3,18,165,60,26))
        ];
    }
}
