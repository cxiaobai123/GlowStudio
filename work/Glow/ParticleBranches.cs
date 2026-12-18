using static System.MathF;
using static CaptureOneGlow.SpaceEffect;
namespace CaptureOneGlow;

internal static partial class PhotoEffects
{
    // Signed distances are in sprite radii. The transition width follows output resolution.
    private static float AlternateShape(SpaceEffect mode,float x,float y,float soft,bool third,out float shade)
    {
        float ax=Abs(x),ay=Abs(y),r=Sqrt(x*x+y*y),t=Atan2(y,x);
        float E(float v)=>Smooth(.5f+v/soft);
        float L(float v,float w=.035f)=>E(w-Abs(v));
        static float D(float u,float v)=>Sqrt(u*u+v*v);
        float Disk(float u,float v,float radius)=>E(radius-D(u,v));
        float Oval(float u,float v,float a,float b)=>E((1-D(u/a,v/b))*Min(a,b));
        float RingAt(float u,float v,float radius,float w=.036f)=>L(D(u,v)-radius,w);
        float Glow(float d,float k)=>Exp(-Abs(d)*k);
        float Star(float u,float v,int n,float size){
            float angle=Atan2(v,u);
            return E(size*(.61f+.34f*Cos(angle*n))-D(u,v));
        }
        float HeartAt(float u,float v)=>.43f-D(u,v)+.51f*Abs(u)-.33f*v-Max(0,-v-.26f-1.3f*Abs(u));
        float Ray(int n,float len,float w=.038f)=>L(r*Sin(n*t),w)*E(len-r);
        float Hexagon(float u,float v)=>Max(Abs(v),.866f*Abs(u)+.5f*Abs(v));
        float Tri(float u,float v)=>Max(v,.866f*Abs(u)-.5f*v);
        float Floret(float u,float v,float scale,int n){
            float a=Atan2(v,u),d=D(u,v)/scale;
            float b=.72f+.19f*Cos(n*a)-.12f*Pow(Max(0,Cos(n*a)),16);
            return E((b-d)*scale)*(.74f+.22f*Cos(a*n)+.16f*L(d-.23f));
        }
        float Sprig(float u,float v)=>E(.18f*(1-v*v*1.28f)-Abs(u+.08f*v*v))*E(.89f-Abs(v));
        float Gems(float u,float v)=>E(.48f-Abs(u)*1.44f-Abs(v));
        float Tail(float u,float v)=>Glow(u,22)*E(.86f-Abs(v))*(.54f-.46f*v)+Disk(u,v+.61f,.11f);
        float Drop(float u,float v,float z){
            float d=D(u,v);
            return E(z-d)*(.2f+.5f*Glow(d-z,16)+.72f*Disk(u+.32f*z,v+.52f*z,.17f*z)+.36f*Max(0,v/z));
        }
        shade=.92f-.18f*y+.08f*x;
        switch(mode){
            case Ginkgo:{
                float u=third?x:ax-.3f+.48f*y,v=.49f-y;
                float angle=Atan2(Abs(u),v),edge=Min((third?1.14f:.86f)-D(u,v)-.14f*Exp(-80*angle*angle),v-Abs(u)*1.05f);
                return Max(L(x,.028f)*E(y-.36f)*E(.9f-y),E(edge)*(third?Max(L(edge),.15f+.85f*L(v*Sin(16*angle),.032f)):.82f+.17f*Cos(18*angle)));
            }
            case Bamboo:case Willow:case Grass:case Pine:{
                float stem=x-.14f*(1-y*y);
                float side=Abs(stem);
                if((mode==Willow && !third)||(mode==Pine && third)||(mode==Grass && !third)){
                    float n=mode==Pine?27:15;
                    float rib=Sin(n*(y-side*.82f));
                    return Max(L(stem,.025f)*E(.86f-ay),L(rib,mode==Pine?.32f:.64f)*E(.52f-.46f*ay-side)*E(.76f-ay));
                }
                float slope=mode==Pine?.34f:.68f;
                float b=side-slope*(.47f-y);
                float u=mode==Pine?.037f:.16f;
                float fan=E(u*(1-2*y*y)-Abs(b))*E(.68f-ay);
                if(mode==Willow)return fan;
                if(third||mode==Pine)fan=Max(fan,E(u*(1-1.7f*y*y)-Abs(side-.28f*(.6f-y))));
                return Max(fan,mode==Pine?L(stem,.03f)*E(.8f-ay):Sprig(stem,y));
            }
            case Rain:case Drizzle:case Sleet:{
                float width=mode==Drizzle?.028f:.055f;
                float fall=E(.88f-ay)*(.72f+.26f*y);
                if(!third)return fall*(mode==Drizzle?Max(L(x,width),L(ax-.21f,width)*E(.52f-ay)):
                    L(x,width)*E(Sin(y*(mode==Sleet?23:12))+.22f)+Disk(x,y-.67f,.107f));
                if(mode==Drizzle)return .65f*Glow(x-.28f*Sin(3*y),8)*fall;
                return fall*(mode==Rain?L(x-.35f*(1-y*y),width):L(ax-.14f,width));
            }
            case Firefly:case Ember:case StarDust:{
                shade=1.45f;
                if(third)return Tail(x-.17f*Sin(4*y),y)+.27f*Glow(D(x+.12f,y+.61f),5);
                if(mode==Firefly)return Disk(x,y,.18f)+.6f*Oval(ax-.32f,y+.41f*ax,.31f,.15f)+.5f*Glow(r,4);
                if(mode==Ember)return E(.23f*(1-y*y)-Abs(ax-.31f*(.4f-y)))*E(.83f-ay)+.28f*Glow(r,4);
                return Star(x+.24f,y-.17f,4,.55f)+Star(x-.4f,y+.3f,4,.39f)+Disk(x-.37f,y-.46f,.1f);
            }
            case Twinkle:case CrossSpark:case Sparkle:
                shade=1.36f;
                return third?RingAt(0,0,.59f)+.64f*RingAt(0,0,.75f)+Ray(2,.93f)*E(r-.4f)+(mode==CrossSpark?0:Glow(r,6)):
                    Ray(mode==CrossSpark?6:4,.92f,.055f)*(1-r)+.53f*Glow(r,5);
            case Foil:case Confetti:
                shade=.64f+.58f*E(x+y*.52f);
                if(third)return Max(Gems(x+.37f,y-.24f),Max(Gems(x-.32f,y+.28f),Disk(x+.23f,y+.53f,.13f)));
                return mode==Foil?E(.42f-Tri(x,y)):E(.48f-ax)*E(.62f-ay)*E(.24f+ax-y);
            case Bokeh:return .42f*E(third?HeartAt(x,y):.68f-Hexagon(x,y))+.25f*L(third?HeartAt(x,y):.68f-Hexagon(x,y),.043f);
            case Butterfly:case Moth:case Fairy:case Dragonfly:{
                float u=ax-.47f;
                float top=Oval(u,y+ax*(mode==Dragonfly?.39f:.68f),.42f,mode==Dragonfly?.117f:.26f);
                float lower=Oval(ax-.36f,y-.46f*ax,.34f,mode==Dragonfly?.12f:.24f);
                float wing=Max(top,lower);
                if(third){
                    float veins=L(r*Sin(Atan2(y,ax)*12),.024f);
                    wing*=.26f+.52f*veins+.52f*RingAt(ax-.58f,y+.36f,.106f);
                }else if(mode!=Dragonfly)wing=Max(wing,Oval(ax-.31f-.12f*y,y-.42f,.09f,.4f));
                shade=.78f+.34f*Cos(10*ax+3*y);
                return Max(wing,L(x,.037f)*E(.62f-ay));
            }
            case Bubble:case Dew:case Hail:
                if(third&&mode==Bubble)return RingAt(0,0,.68f)+Star(x+.47f,y+.46f,4,.31f)+.09f*E(.65f-r);
                if(!third&&mode==Hail){shade=.51f+.53f*E(x)+.19f*Cos(6*t);return E(.64f-Hexagon(x,y));}
                if(!third&&mode==Dew)return Drop(x*(1.14f-.54f*y),y-.08f,.66f);
                return Drop(x+.22f,y+.14f,.53f)+Drop(x-.44f,y-.25f,.29f)+(third?Drop(x-.32f,y+.6f,.16f):0);
            case Meteor:case Comet:
                shade=1.5f;
                return third?Tail(x-.35f*y*y,y):Tail(ax-(mode==Meteor?.15f:.29f*(y+.63f)),y);
            case Diamond:case Ice:case Crystal:
                shade=.46f+.4f*E(x)+.43f*E(y+.63f*ax)+.18f*Cos(6*t);
                if(third)return Max(E(.85f-ay-3.5f*ax),Gems(ax-.4f-.22f*y,y-.12f));
                if(mode==Ice)return Ray(3,.88f,.065f)+RingAt(0,0,.39f);
                return E(.61f-Hexagon(x,y*.84f));
            case Feather:{
                float u=third?ax-.3f-.31f*y:x-.32f*(1-y*y);
                shade=.68f+.24f*E(u)+.2f*Cos(49*(y+Abs(u)));
                return Max(L(u,.02f)*E(.8f-ay),E(.21f*(1-1.75f*y*y)-Abs(u)+.038f*Cos(37*(y+Abs(u))))*E(.47f-y));
            }
            case Heart:return third?Max(E(HeartAt((x+.26f)*1.35f,y*1.35f)),E(HeartAt((x-.44f)*2.3f,(y+.28f)*2.3f))):L(HeartAt(x,y),.075f);
            case Dandelion:return third?Max(L(ax-.32f+.33f*y,.024f)*E(.65f-ay),Oval(ax-.5f,y+.4f,.34f,.18f)):Ray(15,.78f,.02f)+.44f*RingAt(0,0,.76f,.12f);
            case Crescent:return third?Max(E(.75f-r)*E(D(x-.31f,y+.22f)-.64f),Star(x-.35f,y+.33f,5,.34f)):Disk(x,y,.59f)+.53f*RingAt(0,0,.74f);
            case Prism:case Rune:case Sigil:
                if((mode==Prism&&!third)||(mode==Rune&&third)||(!third&&mode==Sigil))
                    return Max(L(Tri(x,y)-.41f),L(Tri(x,-y)-.41f))+(mode==Rune?RingAt(0,0,.86f):0);
                return Ray(mode==Prism?5:12,.85f)*E(r-.52f)+RingAt(0,0,.49f)+Star(x,y,4,.38f);
            case Rose:case Lotus:case Clover:case Peach:case Daisy:case Sunflower:{
                if(!third && mode==Rose)return E(.78f-r)*(.53f+.54f*L(Sin(3*t+13*r),.42f));
                if(!third && mode==Lotus)return Floret(ax-.4f,y,.56f,7);
                if(!third && mode==Peach)return Oval(x,y+.19f,.36f,.54f)+L(x,.04f)*E(y-.17f)*E(.9f-y);
                if(mode==Clover){
                    float leaf=.53f+.29f*Cos((third?4:3)*t)-r;
                    return third?L(leaf,.058f):E(leaf);
                }
                int n=mode switch{Sunflower=>12,Daisy=>8,Lotus=>7,Peach=>5,_=>6};
                float core=mode==Sunflower?.32f:.16f;
                float outer=.65f+.21f*Cos(n*t);
                float inner=.42f-.15f*Cos(n*t);
                shade=r<core?.42f+.17f*Sin(44*x)*Cos(44*y):.77f+.23f*Cos(n*t);
                return third?Max(.6f*E(outer-r),E(inner-r)):E(outer-r);
            }
            case Music:
                return Max(Max(Oval(ax-.42f,y-.37f,.18f,.129f),L(ax-.27f,.044f)*E(.45f-ay)),L(y+.43f,.065f)*E(.28f-ax))+
                    (third?.58f*L(y-.21f*Round(y/.21f),.022f)*E(.47f-ay)*E(.81f-ax):0);
            case Ring:case Halo:case Portal:{
                if(third)return Glow(r-.71f,24)*E(mode==Halo?x:Cos(9*t)-.05f)+.34f*Glow(r-.54f,26)*E(Sin(5*t));
                if(mode==Portal)return Glow(r-.6f-.17f*Cos(6*t+9*r),18)+RingAt(0,0,.83f);
                return RingAt(0,0,.69f)+.73f*RingAt(0,0,.39f)+(mode==Halo?.53f*RingAt(0,0,.84f):0);
            }
            case Galaxy:case Orbit:case Orb:{
                float orbit=L(D(x,3*y)-.85f,.047f);
                if(!third && mode==Galaxy)return (1-r)*(.19f+.9f*Pow(Abs(Cos(3*t+8*r)),7));
                if(!third && mode==Orb)return Glow(r-.6f-.075f*Sin(6*t),12);
                return third?orbit+Disk(x,y,.32f)+Disk(x-.68f,y-.16f,.11f):orbit+L(D(3*x,y)-.85f,.047f);
            }
            case Lantern:
                shade=.56f+.72f*Glow(x,3)+.14f*Cos(23*x);
                return third?Max(Oval(x,ay-.41f,.34f,.36f),L(x,.04f)*E(.9f-ay)):
                    Max(Oval(x,y+.22f,.49f,.51f),L(x,.066f)*E(y)*E(.93f-y)+L(ax-.16f,.026f)*E(y-.25f)*E(.74f-y));
            case Aurora:
                return third?Glow(y+.3f*Sin(4*x),y>0?3:9)*(.54f+.46f*Cos(69*x))*(1-r*r):
                    Glow(Abs(y-.2f*Sin(5*x))-.23f,14)*(1-r*r);
            case Flare:
                return third?Glow(D(x+.44f,y),6)+.5f*RingAt(x-.38f,y,.27f)+Disk(x-.77f,y,.092f):Glow(Min(ax,ay),32)*(1-r)+Glow(r,7);
            case Beam:return Glow(ax-(third?.33f*(1+y):.27f),17)*(1-r*r);
            case Cloud:
                return third?.43f*Glow(y-.18f*Sin(6*x),11)*(1-r*r):
                    .48f*Max(0,1-r*r)*(.6f+.4f*Cos(8*x+2*y))*(.66f+.34f*Sin(9*y-x));
            case Hex:
                if(third)return L(Hexagon(x,y)-.7f)+Ray(12,.64f)*E(r-.4f);
                return Max(L(Hexagon(x,y)-.28f),Max(L(Hexagon(x,ay-.56f)-.28f),L(Hexagon(ax-.485f,ay-.28f)-.28f)));
            case Lightning:{
                float j=.13f*Sin(12*y)+.057f*Sin(31*y)+.025f*Sin(77*y);
                float d=third?Abs(ax-.23f-j):Min(Abs(x-j),Abs(x-.61f*Max(0,y+.23f)+j*.51f));
                return (Glow(d,42)+.32f*Glow(d,10))*(1-ay*ay);
            }
            case Crown:{
                float rim=Min(.69f-ax,Min(.46f-y,y+.28f+.27f*Cos(9*x)));
                return (third?L(rim,.048f):E(rim))+.54f*L(y-.32f)*E(.67f-ax);
            }
            case Balloon:
                shade=.82f-.29f*x+.27f*L(x+.2f,.074f);
                return third?Max(Max(Oval(ax-.31f,y+.2f,.28f,.37f),Oval(x,y+.5f,.26f,.35f)),L(ax-.3f*(.79f-y),.02f)*E(y)*E(.8f-y)):
                    Max(E(HeartAt(x,y+.17f)),L(x-.055f*Sin(8*y),.018f)*E(y-.22f)*E(.87f-y));
            case Streamer:
                shade=.68f+.38f*Cos(10*y);
                return (third?L(ax-Abs(.37f*Sin(6*y)),.064f):L(x-.38f*Sin(10*y),.15f*Abs(Cos(10*y))+.024f))*E(.84f-ay);
            case Firework:{
                float v=third?y-.84f*x*x+.21f:y;
                float d=D(x,v);
                return L(d*Sin(Atan2(v,x)*16),.026f)*E(.83f-d)*E(d-.14f)*(third?.67f+.33f*Cos(56*d):.48f+.52f*Cos(16*d));
            }
            case Pentagram:return L(.56f+.28f*Cos(5*t)-r,.054f)+(third?Star(x,y,5,.29f):0);
            default:return 0;
        }
    }
}
