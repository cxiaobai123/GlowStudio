using static CaptureOneGlow.SpaceEffect;
namespace CaptureOneGlow;

internal sealed partial class PhotoMotif
{
    // Coordinates are defined against the unmodified source scans. See PhotoLibrary/Sources.md.
    private static PhotoMotif[] BuiltIn(SpaceEffect mode){
        if(mode is Pine or Grass){
            var tiles=new List<PhotoMotif>();
            void Atlas(string name,params (int x,int y,int right,int bottom)[] cuts){
                var rgb=new Source(name+"Color");var mask=new Source(name+"Opacity");
                foreach(var c in cuts)tiles.Add(rgb.Cut(c.x,c.y,c.right,c.bottom,mask));
            }
            if(mode==Pine)Atlas("LeafSet019",(288,60,735,284),(75,315,925,630),(37,650,960,1004));
            else{
                Atlas("Foliage008",(44,61,995,143),(55,161,966,310),(99,352,882,472),(39,502,996,590),(68,640,944,725),(22,758,999,821),(105,920,954,974));
                Atlas("Foliage006",(538,19,570,476),(386,35,426,464),(210,42,252,447),(75,50,119,986),(223,513,265,1020),(630,514,991,984),(389,531,429,1003),(531,542,575,1009));
            }
            return tiles.ToArray();
        }
        if(mode is Bamboo or Willow)return BuiltIn(Grass);
        if(mode==Maple){
            var rgb=new Source("MapleColor");
            var alpha=new Source("MapleOpacity");
            return [rgb.Cut(196,60,1194,1306,alpha),rgb.Cut(1502,76,2597,1304,alpha),
                rgb.Cut(2941,127,3909,1327,alpha),rgb.Cut(2901,1394,3938,2702,alpha),
                rgb.Cut(1580,1449,2520,2672,alpha),rgb.Cut(145,1456,1260,2666,alpha),
                rgb.Cut(2994,2744,3907,4088,alpha),rgb.Cut(184,2760,1172,4037,alpha),
                rgb.Cut(1639,2789,2559,4047,alpha)];
        }
        if(mode is Snow or Ice){
            int[] bottom=[715,488,350,391,300,350,327];
            return Enumerable.Range(0,7).Select(i=>new Source("ice"+i).Cut(0,0,500,bottom[i],method:1)).ToArray();
        }
        if(mode is Crown or Heart or Music or Rune or Clover or Dandelion or Sigil or Pentagram or Lantern or Balloon or Streamer or Aurora or Cloud){
            string name=mode switch{Crown=>"crown1",Heart=>"heart1",Music=>"music1",Rune=>"rune1",Clover=>"clover1",Sigil=>"sigil1",Pentagram=>"pentagram1",Lantern=>"lantern1",Balloon=>"balloon1",Streamer=>"streamer1",Aurora=>"aurora1",Cloud=>"cloud1",_=>"dandelion1"};
            return [new Source(name).Cut(0,0,1024,1024)];
        }
        if(mode is Rain or Firefly or Ember or Twinkle or Foil or Bokeh or Bubble or Meteor or Diamond or Crescent or Prism or Confetti or Ring or Galaxy or CrossSpark or StarDust or Flare or Halo or Beam or Comet or Sparkle or Orb or Sleet or Hail or Drizzle or Dew or Dragonfly or Moth or Fairy or Hex or Lightning or Portal or Crystal or Orbit or Firework){
            string[] names=mode switch{
                Rain=>["rain1"],Firefly=>["firefly1"],Ember=>["ember1"],Twinkle=>["twinkle1"],Foil=>["foil1","foil2"],Bokeh=>["bokeh1","bokeh2","bokeh3"],Bubble=>["bubble1"],Meteor=>["meteor1"],Diamond=>["diamond1"],Crescent=>["crescent1"],Prism=>["prism1"],Confetti=>["confetti1","confetti2","confetti3"],Ring=>["ring1"],Galaxy=>["galaxy1"],CrossSpark=>["crossspark1"],StarDust=>["stardust1"],Flare=>["flare1"],Halo=>["halo1"],Beam=>["beam1"],Comet=>["comet1"],Sparkle=>["sparkle1"],Orb=>["orb1"],Sleet=>["sleet1"],Hail=>["hail1"],Drizzle=>["drizzle1"],Dew=>["dew1"],Dragonfly=>["dragonfly1"],Moth=>["moth1"],Fairy=>["fairy1"],Hex=>["hex1"],Lightning=>["lightning1"],Portal=>["portal1"],Crystal=>["crystal1"],Orbit=>["orbit1"],Firework=>["firework1","firework2","firework3"],_=>["rain1"]};
            return names.Select(n=>new Source(n).Cut(0,0,1024,1024)).ToArray();
        }
        if(mode==Feather)return [
            new Source("feather_single").Cut(0,0,750,1365,method:5),
            new Source("feather_crane").Cut(0,0,1600,1067,method:5)];
        if(mode==Lotus)return [new Source("lotus1").Flower(126,86,82,50,3)];
        if(mode==Peach)return [new Source("peach1").Flower(127,120,42,36,3)];
        if(mode==Butterfly){
            int[] ids=[3,4,5,6,7,8,10],left=[55,68,66,52,59,70,64];
            var sources=ids.Select(id=>new Source("but"+id)).ToArray();
            return sources.Select((s,i)=>s.Cut(left[i],3,490,374,method:2))
                .Concat(sources.Select(s=>s.Cut(98,380,492,750,method:2))).ToArray();
        }
        if(mode==Ginkgo){
            var autumn=new Source("gin3");var spring=new Source("gin10");
            return [
                autumn.Photo(150,207,174,194,212,166,231,169,246,202,260,225,229,213,246,227,219,240,179,245,161,232),
                autumn.Photo(173,601,193,598,207,585,228,585,259,592,267,599,280,595,302,598,315,613,291,667,265,655,243,651,211,630),
                autumn.Photo(699,539,702,531,751,535,817,548,830,541,816,567,800,592,785,602,758,601,730,591,721,580,738,569,714,571),
                autumn.Photo(732,604,771,602,801,612,843,630,826,671,804,699,787,678,752,667,735,647),
                spring.Photo(457,62,494,79,514,57,538,74,552,48,603,34,623,54,594,152,633,67,650,56,689,57,727,93,731,108,700,133,761,128,781,149,666,179,572,207,553,228,527,300,517,305,550,211,541,162,512,114),
                spring.Photo(562,357,609,402,647,404,696,378,743,321,753,319,780,350,800,406,811,420,806,453,784,460,801,468,802,522,782,538,763,535,673,473,744,541,755,574,749,600,724,622,699,629,674,609,659,563,655,613,639,630,605,613,601,597,572,586,552,565,543,532,579,499,599,458,601,410,559,364),
                spring.Photo(184,487,196,478,267,482,341,468,377,451,397,410,407,462,426,485,462,505,529,524,541,539,536,619,518,655,503,664,486,689,459,681,441,613,453,716,428,716,390,702,364,673,376,551,352,656,338,676,297,678,260,655,278,599,222,624,203,599,214,571,194,560)];
        }
        if(mode==Sunflower)return [
            new Source("hel1").Flower(127,89,85,82,4),new Source("sun1").Flower(123,87,81,80,4),
            new Source("hel2").Flower(128,88,83,80,4),new Source("hel5").Flower(125,92,89,90,4),
            new Source("hel9").Flower(115,90,79,61,4)];
        if(mode==Daisy){
            var d=new Source("daisy6");var e=new Source("daisy5");
            return [d.Flower(109,90,32,33,3),d.Flower(152,146,31,33,3),d.Flower(221,82,28,27,3),
                new Source("daisy8").Flower(130,100,66,60,3),
                e.Flower(148,106,14,15,3),e.Flower(112,36,14,13,3),e.Flower(52,103,13,13,3)];
        }
        if(mode==Rose){
            var dried=new Source("rose2");
            return [
                dried.Photo(95,88,107,77,136,74,155,80,174,77,196,94,195,139,189,148,120,146),
                dried.Photo(221,235,251,202,276,165,304,165,321,183,318,226,304,244,268,242),
                dried.Photo(237,383,254,370,312,355,332,356,349,409,337,442,311,445,277,415),
                dried.Photo(520,204,530,162,565,121,591,121,646,108,663,124,645,178,635,206,613,203,586,223,551,222),
                dried.Photo(536,413,536,392,572,387,609,393,655,395,619,415,577,426,549,422),
                dried.Photo(792,581,803,539,827,508,855,502,881,523,882,550,853,579,812,593)];
        }
        var p=new Source("cbs2");var bloom=new Source("cbs4");var white=new Source("cbs13");var bud=new Source("pr4");
        return [
            p.Photo(294,260,315,240,351,210,374,202,406,205,445,226,476,244,500,246,466,261,435,277,397,281,364,275,331,263),
            p.Photo(525,126,557,103,612,73,654,57,683,58,696,76,677,95,641,119,607,132,566,132),
            p.Photo(532,236,558,192,581,162,611,145,632,164,639,195,622,202,580,218),
            p.Photo(394,347,417,342,465,350,515,357,533,375,549,404,527,402,494,424,446,419,409,389,393,365),
            p.Photo(618,398,651,358,689,327,723,316,751,306,765,329,747,347,680,382,646,392),
            p.Photo(480,637,485,560,515,515,557,474,580,443,575,527,557,559,528,617,500,644,489,646),
            p.Photo(168,480,181,456,225,429,247,427,279,442,255,481,220,496,184,501,171,496),
            bloom.Photo(400,470,406,440,402,420,409,387,424,374,439,375,442,353,464,347,480,350,489,342,502,346,515,344,528,352,539,350,545,373,566,391,574,414,564,432,570,461,580,486,563,504,548,505,531,533,511,531,495,526,481,538,460,537,441,528,439,503,418,489,406,485),
            bloom.Photo(611,388,618,341,626,357,634,323,658,298,661,313,689,316,711,330,717,357,706,384,726,390,734,407,726,432,710,445,700,469,688,473,688,483,660,457,643,420,635,439,616,418),
            white.Photo(452,283,472,270,502,272,482,241,487,227,506,225,526,237,551,245,567,255,568,284,592,295,610,311,600,324,580,330,551,323,548,351,533,364,511,365,498,353,504,321,478,323,456,308),
            white.Photo(308,366,325,352,349,347,380,365,384,333,399,323,424,323,437,338,432,359,464,362,475,372,454,401,440,404,455,427,445,447,426,455,408,443,397,414,389,441,367,445,356,430,363,398,324,391),
            bud.Photo(544,599,554,583,566,577,582,577,569,568,572,542,575,528,585,529,591,535,603,537,614,560,618,582,615,608,603,624,586,630,574,622,553,622,543,613),
            bloom.Photo(181,137,195,117,212,118,224,139,218,165,204,178,189,172,181,158),
            bloom.Photo(41,442,53,411,70,399,89,404,106,426,110,452,99,472,83,478,64,473,46,463),
            bloom.Photo(494,265,510,250,535,258,558,296,550,311,524,325,506,316,494,292),
            bud.Photo(482,733,489,722,502,719,515,730,512,743,495,748,484,742),
            bud.Photo(434,722,443,710,456,710,461,719,455,733,441,736)];
    }
}
