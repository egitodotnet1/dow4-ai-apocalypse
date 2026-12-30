using System;
using KingArt.GameCore;
using KingArt.Cursor;
using UnityEngine;
using Cursor=UnityEngine.Cursor;

namespace Princeps.Ground;

internal sealed partial class Lease
{
    // A locked cursor can retain the last hardware arrow in Windows capture.
    // Give Unity an empty cursor shape too. Leave DW4's texture array intact.
    CursorManager cursorStyle;
    Texture2D clearPointer;
    int lastShape=-1;
    bool hadPointer;
    float nextShape;
    internal int PointerWrites {get;private set;}
    internal bool PointerReturned {get;private set;}

    static Texture2D MakePointer()
    {
        var blank=new Texture2D(32,32,TextureFormat.RGBA32,false,false);
        try
        {
            blank.name="Princeps sight";
            blank.SetPixels32(new Color32[32*32]);
            blank.Apply(false,false);
            return blank;
        }
        catch
        {
            UnityEngine.Object.Destroy(blank);
            throw;
        }
    }
    void BlankPointer()
    {
        try
        {
            cursorStyle=ServiceLocator.GetService<ICursorManager>()?.TryCast<CursorManager>();
            clearPointer=MakePointer();
            undo.Push(ReturnPointer);
            RefreshPointer(true);
        }
        catch(Exception error){Record.Fault("sight pointer",error);}
    }

    void RefreshPointer(bool force)
    {
        if(!clearPointer)return;
        try { WritePointer(force); }
        catch(Exception error)
        {
            ReturnPointer();
            Record.Fault("sight refresh",error);
        }
    }
    void WritePointer(bool force)
    {
        int state=cursorStyle==null?-1:(int)cursorStyle.CursorState;
        if(!force && state==lastShape && Time.unscaledTime<nextShape)return;
        nextShape=Time.unscaledTime+.35f;
        lastShape=state;
        Cursor.SetCursor(clearPointer,Vector2.zero,CursorMode.Auto);
        hadPointer=true;
        PointerWrites++;
    }

    void ReturnPointer()
    {
        try
        {
            if(!hadPointer)return;
            hadPointer=false;
            Texture2D shape=null;
            Vector2 spot=Vector2.zero;
            if(cursorStyle!=null)
            {
                int i=(int)cursorStyle.CursorState;
                var states=cursorStyle._cursors;
                if(states!=null && i>=0 && i<states.Length && states[i])
                {
                    shape=states[i];
                    spot=cursorStyle._hotSpot;
                }
            }
            Cursor.SetCursor(shape,spot,CursorMode.Auto);
            PointerReturned=true;
        }
        catch
        {
            Cursor.SetCursor(null,Vector2.zero,CursorMode.Auto);
            throw;
        }
        finally
        {
            if(clearPointer)UnityEngine.Object.Destroy(clearPointer);
            clearPointer=null;
            cursorStyle=null;
        }
    }
}
