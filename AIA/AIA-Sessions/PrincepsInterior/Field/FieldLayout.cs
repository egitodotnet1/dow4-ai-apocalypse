using System;

namespace Princeps.Field;

// Dimensions are in pixels on a 1080-line canvas. Tall windows are limited by the space
// between the two corner groups. Avoid stretching the seals or moving the aiming point.
public readonly record struct FieldLayout(float Unit,float Left,float Right,float Baseline)
{
    public static FieldLayout Fit(int width,int height)
    {
        float unit=Math.Clamp(Math.Min(height/1080f,width/990f),.25f,3.25f);
        return new(unit,-width*.5f,width*.5f,-height*.5f);
    }
    public float Rise(float v)=>Baseline+v*Unit;
    public float Port(float h)=>Left+h*Unit;
    public float Starboard(float h)=>Right-h*Unit;
}

public struct LifeRail
{
    long wearer;
    float freeze,lastMaximum;
    public float Core {get;private set;}
    public float Tail {get;private set;}
    public void Track(long selected,Condition h,float now,float delta)
    {
        float value=h.Fraction;
        if(!h.Valid || selected!=wearer || h.Maximum!=lastMaximum || value>Core)
        {
            wearer=selected;lastMaximum=h.Maximum;
            Core=Tail=value;
            freeze=now;
            return;
        }
        if(value<Core)freeze=now+.16f;
        Core=value;
        if(now>freeze)Tail=Math.Max(Core,Tail-Math.Max(0,delta)*1.58f);
    }
}

public readonly record struct ClipStrip(int Loaded,int Size,bool Reloading,float Progress)
{
    public static ClipStrip For(int count,int capacity,bool reload,float step)
    {
        int size=Math.Clamp(capacity,0,30);
        return new(Math.Clamp(count,0,size),size,reload,Math.Clamp(float.IsFinite(step)?step:0,0,1));
    }
    public int Visible=>Reloading?(int)MathF.Floor(Size*Progress):Loaded;
    public int Tens=>Loaded<10?-1:Loaded/10;
    public int Ones=>Loaded%10;
    public bool Warn=>!Reloading && (Loaded==0 || Loaded*5<=Size);
    public float Interval=>Size==0?0:Math.Min(22,243f/Size);
}
