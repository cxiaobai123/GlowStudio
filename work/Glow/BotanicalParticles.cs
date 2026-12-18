using static System.MathF;
namespace CaptureOneGlow;

internal static partial class PhotoEffects
{
    // Radial lobes share a petiole. Each lobe has a tapered spine and staggered secondary veins.
    private static float MapleBlade(float x,float y,float aa,int variant,out float shade){
        float Edge(float d)=>Smooth(.5f+d/aa);
        float u=x+.035f*Sin(y*5),v=.22f-y;
        float r=Sqrt(u*u+v*v),angle=Atan2(u,v);
        bool broad=variant==1;
        float step=broad?.94f:.652f;
        int index=Math.Clamp((int)Round(angle/step),broad?-1:-3,broad?1:3);
        float local=angle-index*step;
        float length=(broad?1.04f:1.12f)-Abs(index)*(broad?.18f:.176f)+.022f*Sin(index*5);
        float along=r*Cos(local),across=r*Sin(local);
        float t=Math.Clamp(along/length,0,1);
        float bend=across+.032f*Sin(PI*t)*Cos(index*13);
        float veins=t*8.7f-Abs(bend)*4.5f+(bend>0?.24f:0)+.13f*Sin(t*16+index);
        float tooth=veins-Floor(veins);
        float width=(broad?.333f:.172f)*Pow(Max(0,Sin(PI*Pow(t,.82f))),.79f)
            +.064f*(1-t)+(.018f-.039f*tooth)*Sin(PI*t);
        float d=Min(Min(along+.034f,length-along),width-Abs(bend));
        float spine=Edge(.014f*(1-.65f*t)-Abs(bend));
        float lateral=Edge(.006f-Abs(tooth-.43f)*.095f)*Sin(PI*t);
        float ribs=Max(spine,lateral*.66f);
        float stem=Edge(.018f-.009f*y-Abs(x-.14f*(y-.22f)*(y-.22f)))*Edge(y-.19f)*Edge(.93f-y);
        float grain=.039f*Sin(137*x+23*Sin(21*y))+.028f*Cos(94*y+14*x);
        shade=.65f+.16f*Sin(bend*15)+.16f*t+grain+.37f*ribs+.11f*Edge(.024f-d);
        float blade=Max(Edge(d),Edge(.14f-r));
        if(variant==2)blade*=Max(.12f+.77f*ribs,Edge(.019f-Abs(d)));
        return Max(stem*.81f,blade);
    }

    private static float SakuraPetal(float x,float y,float aa,out float shade){
        float t=Math.Clamp((.74f-y)/1.53f,0,1);
        float mid=x+.14f*Sin(4.1f*t)-.04f;
        float arch=Max(0,Sin(PI*Pow(t,1.36f)));
        float width=.51f*Pow(arch,.58f)*(.91f+.09f*Cos(t*9));
        float notch=.17f*Exp(-190*mid*mid);
        float d=Min(width-Abs(mid),Min(.74f-y,y+.79f-notch+.037f*Sin(10*mid)));
        float ridge=mid/(.13f+width);
        float vein=Pow(Max(0,Cos(18*ridge+1.2f*Sin(5*t))),9);
        float fold=Exp(-64*(ridge-.62f)*(ridge-.62f));
        shade=.55f+.48f*t+.19f*fold+.11f*vein*(1-t)+.12f*Sin(ridge*4+t*1.8f);
        return Smooth(.5f+d/aa)*(.94f-.18f*Abs(ridge));
    }
    private static float Cherry(float x,float y,float aa,int variant,out float shade){
        if(variant==0)return SakuraPetal(x,y,aa,out shade);
        if(variant==2){
            float a=SakuraPetal((x+.24f)*1.8f,(y-.13f)*1.46f,aa*1.6f,out float s1);
            float b=SakuraPetal((x-.24f)*1.57f+.7f*y,(y+.14f)*1.52f-.63f*x,aa*1.6f,out float s2);
            shade=Mix(.8f*s1,s2,b);return a+b*(1-a);
        }
        float r=Sqrt(x*x+y*y),theta=Atan2(x,-y);
        float sector=Round(theta*5/(2*PI));
        float angle=theta-sector*2*PI/5;
        float a1=SakuraPetal(r*Sin(angle)*1.8f,.68f-r*Cos(angle)*(1.66f+.093f*Sin(sector*4)),aa*1.7f,out shade);
        float filament=Smooth(.5f+(.01f-r*Abs(Sin(theta*7+r*3)))/aa)*Smooth(.5f+(.235f-r)/aa);
        float center=Smooth(.5f+(.123f-r)/aa);
        shade=Mix(shade,.53f,center)+.53f*filament;
        return Max(a1,Max(filament,center));
    }

    private static float Frost(float x,float y,float aa,int variant,out float shade){
        float r=Sqrt(x*x+y*y),t=Atan2(y,x);
        float a=t-Round(t*3/PI)*PI/3;
        float u=r*Cos(a),v=r*Abs(Sin(a));
        float Edge(float d)=>Smooth(.5f+d/aa);
        shade=.82f+.12f*Cos(6*t)+.19f*Sin(33*u+5*v);
        if(variant==1){
            float d=r*(1+.098f*Sin(7*t)+.063f*Sin(13*t));
            shade=.9f+.16f*Cos(y*6);
            return .54f*Exp(-5*d*d)+.39f*Smooth(.5f+(.49f-d)/(.24f+aa));
        }
        if(variant==2){
            float cut=.67f+.19f*Cos(a*6);
            float body=Edge(cut-r);
            float edge=Edge(.029f-Min(Abs(r-cut),Abs(u-.35f)));
            shade+=.29f*edge+.16f*Cos(12*t);
            return body*(.18f+.72f*Max(edge,Edge(.042f-v)));
        }
        float arm=Edge(.057f-.033f*u-v)*Edge(.913f-u);
        for(int j=0;j<3;j++){
            float root=.21f+.213f*j;
            float branch=Edge(.029f-Abs((u-root)*1.35f-v))*Edge(.205f-.041f*j-v)*Edge(u-root);
            arm=Max(arm,branch);
        }
        float hex=Edge(.026f-Abs(.866f*u+.5f*v-.172f));
        return Max(Max(arm,hex),.17f*Exp(-5*r*r));
    }
}
