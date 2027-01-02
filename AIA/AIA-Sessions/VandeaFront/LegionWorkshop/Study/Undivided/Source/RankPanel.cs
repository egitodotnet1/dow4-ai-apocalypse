// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using Object=UnityEngine.Object;
using TypeOf=Il2CppInterop.Runtime.Il2CppType;

namespace Demeisen.Chaos;

// One optional child of the actual setup/result view. No replacement canvas,
// changes to the native progress bar, or simulated input. No update in battle.
internal static partial class RankPanel{
    static readonly Color Gold=new(.93f,.78f,.51f),Ink=new(.057f,.061f,.074f),Warm=new(.93f,.91f,.86f);
    static readonly Color Faint=new(.65f,.65f,.66f),Iron=new(.137f,.145f,.161f),Bronze=new(.43f,.312f,.16f);
    static RankBook book;
    static TMP_FontAsset face;
    static RectTransform sheet,pop;
    static Texture2D art,emblem;
    static int owner,earned,from,rank,choice,award;
    static WinScore amount;
    static bool result,showReward;
    static readonly Color Accent=new(.335f,.119f,.115f);
    static void Remove(RectTransform value){
        if(!value)return;
        value.gameObject.SetActive(false);
        Object.Destroy(value.gameObject);
    }
    internal static void Clear(){
        if(sheet)Remove(sheet);
        if(art)Object.Destroy(art);
        if(emblem)Object.Destroy(emblem);
        sheet=pop=null;art=emblem=null;owner=0;book=null;face=null;routePage=-1;
    }
    static RectTransform Rect(Transform parent,string tag,float x,float y,float w,float h){
        var obj=new GameObject("Chaos • "+tag,TypeOf.Of<RectTransform>());
        obj.layer=parent.gameObject.layer;
        obj.hideFlags=HideFlags.HideAndDontSave;
        var t=obj.GetComponent<RectTransform>();
        t.SetParent(parent,false);
        t.pivot=t.anchorMin=t.anchorMax=new Vector2(0,1);
        t.sizeDelta=new Vector2(w,h);t.anchoredPosition=new Vector2(x,-y);
        t.localScale=Vector3.one;
        return t;
    }
    static RectTransform Block(Transform parent,string tag,Color color,float x,float y,float w,float h,bool clickable=false){
        var t=Rect(parent,tag,x,y,w,h);
        var image=t.gameObject.AddComponent<Image>();
        image.color=color;image.raycastTarget=clickable;image.maskable=false;
        return t;
    }
    static void Label(Transform parent,string txt,float x,float y,float w,float h,float size,Color color,
                      TextAlignmentOptions align=TextAlignmentOptions.MidlineLeft,bool bold=false){
        var t=Rect(parent,"text",x,y,w,h);
        var label=t.gameObject.AddComponent<TextMeshProUGUI>();
        label.raycastTarget=false;label.richText=false;
        if(face)label.font=face;
        label.maskable=false;label.alignment=align;label.color=color;
        label.fontSizeMax=size;label.fontSizeMin=Mathf.Min(14f,size);label.enableAutoSizing=true;
        if(bold)label.fontStyle=FontStyles.Bold;
        label.text=txt;
    }
    static RectTransform Button(Transform parent,string caption,float x,float y,float w,float h,Color color,Action action,float size=18){
        var t=Block(parent,"action",color,x,y,w,h,true);
        var click=t.gameObject.AddComponent<Button>();
        click.targetGraphic=t.gameObject.GetComponent<Image>();
        var colors=ColorBlock.defaultColorBlock;
        colors.highlightedColor=new Color(1.32f,1.31f,1.2f);
        colors.selectedColor=Color.white;colors.pressedColor=new Color(.78f,.76f,.76f);click.colors=colors;
        if(caption.Length>0)Label(t,caption,5,2,w-10,h-4,size,Warm,TextAlignmentOptions.Center,true);
        UnityAction listener=(Action)(()=>{
            if(!sheet||!t||!t.gameObject.activeInHierarchy)return;
            try{action();}catch(Exception e){Clear();Plugin.Warn("reward selection",e);}
        });
        click.onClick.AddListener(listener);
        return t;
    }
    static void Close(){
        Remove(pop);pop=null;
        if(art)Object.Destroy(art);art=null;
    }
    static void Select(int n,int index=0,bool reward=false){
        rank=Math.Clamp(n,1,RankBook.Last);choice=index;showReward=reward;routePage=-1;
        Open();
    }
    static Texture2D Stamp(RectTransform ground,RankPortrait unit,float w,float h){
        var frame=Rect(ground,"portrait",0,0,w,h);
        var target=frame.gameObject.AddComponent<RawImage>();
        target.raycastTarget=false;target.maskable=false;
        var tex=unit.Load();
        try{
            target.texture=tex;
            unit.Fit(target,w/h);
            return tex;
        }catch{Object.Destroy(tex);throw;}
    }
    static void Picture(Transform panel,string id){
        var portrait=RankPortrait.Select(rank,null);
        bool alternate=portrait.Unit!=id&&File.Exists(Path.Combine(Plugin.Pack,"portraits",PlateBank.Figure(id)+".png"));
        bool useReward=showReward&&alternate;
        var unit=useReward?new RankPortrait(id):portrait;
        string title=unit.Dies?"Dies Irae":book.Title(unit.Unit);
        Block(panel,"gilt",Bronze,708,166,276,404);
        var ground=Block(panel,"mount",new Color(.043f,.031f,.028f),710,168,272,400);
        art=Stamp(ground,unit,272,400);
        var strip=Block(panel,"plate",new Color(.04f,.035f,.035f,.92f),710,525,272,43);
        Label(strip,title,5,1,262,40,18,Gold,TextAlignmentOptions.Center,true);
        if(alternate){
            Button(panel,useReward?"SHOW RANK PORTRAIT":"SHOW REWARD ART",708,582,276,40,Iron,()=>{
                showReward=!useReward;
                Open();
            },15);
        }
        Label(panel,useReward?"REWARD":"RANK PORTRAIT",708,135,276,25,16,Gold,TextAlignmentOptions.Center);
    }
    static string Progress(){
        if(!amount.Valid)return "Preview   •   Waiting for verified Chaos progress";
        string gain=award==3?"Victory +3":award==1?"Defeat +1":result?"No points added":"Victory +3   /   Defeat +1";
        string head=from>0&&from<earned?$"Chaos rank {from} → {earned}":$"Chaos rank {earned}";
        string goal=amount.Complete?"Maximum rank":$"{amount.WinsLeft} more "+(amount.WinsLeft==1?"win":"wins")+" to rank 42";
        return $"{head}     •     {gain}     •     {amount.Display} / 126 points     •     {goal}";
    }
    static void Open(){
        Close();
        var row=book.At(rank);var ids=row.Rewards;
        choice=Math.Clamp(choice,0,ids.Length-1);
        string key=ids[choice];
        var card=book.Reward(rank,key,TrainingOrders.Ready);
        pop=Block(sheet,"backdrop",new Color(.018f,.015f,.016f,.90f),0,0,1600,900,true);
        Block(pop,"edge",Bronze,79,79,1442,742);
        var panel=Block(pop,"reward book",Ink,81,81,1438,738,true);
        Block(panel,"fillet",Accent,0,0,1438,6);
        Label(panel,"CHAOS UNDIVIDED",34,23,584,40,26,Gold,TextAlignmentOptions.MidlineLeft,true);
        Label(panel,row.Summary.ToUpperInvariant(),570,22,660,46,20,Gold,TextAlignmentOptions.MidlineRight,true);
        Button(panel,"CLOSE",1269,23,135,44,Iron,Close);
        var directions=Muster.For(key);
        Label(panel,Progress(),34,65,directions==null?1370:1166,34,19,Warm);
        if(directions!=null)Button(panel,routePage<0?"BUILD ORDER":"REWARD CARD",1214,72,190,31,
            routePage<0?Iron:Accent,()=>{routePage=routePage<0?0:-1;Open();},16);
        Block(panel,"divider",Bronze,34,110,1370,3);
        if(amount.Valid)Block(panel,"rank progress",Gold,34,110,1370*amount.Fraction,3);
        Label(panel,"FACTION RANK",34,135,302,29,17,Gold);
        for(int i=1;i<=RankBook.Last;i++){
            int n=i;
            int x=34+(n-1)%6*53,y=179+(n-1)/6*51;
            bool unlocked=n<=earned;
            Color c=n==rank?Accent:unlocked?new Color(.26f,.212f,.151f):Iron;
            Button(panel,n.ToString(),x,y,47,45,c,()=>Select(n));
            if(unlocked)Block(panel,"earned",Gold,x,y+42,47,3);
        }
        if(rank>1)Button(panel,"PREVIOUS",34,555,148,43,Iron,()=>Select(rank-1),16);
        if(rank<RankBook.Last)Button(panel,"NEXT",192,555,154,43,Iron,()=>Select(rank+1),16);
        string status=rank==RankBook.TitanLevel?"RESERVED":earned==0?"PREVIEW":rank<=earned?rank>from&&from>0?"NEW":"EARNED":"LOCKED";
        Label(panel,$"RANK {rank}   /   {status}",373,135,311,29,18,Gold);
        int first=choice/8*8;
        int limit=Math.Min(first+8,ids.Length);
        for(int index=first;index<limit;index++){
            int j=index;
            Button(panel,book.Title(ids[j]),373,179+50*(j-first),308,45,j==choice?Accent:Iron,()=>Select(rank,j,true),17);
        }
        if(first>0)Button(panel,"PREVIOUS",373,586,145,38,Iron,()=>Select(rank,first-8,true),15);
        if(ids.Length>8)
            Label(panel,$"{first/8+1} / {(ids.Length+7)/8}",522,586,52,38,15,Gold,TextAlignmentOptions.Center);
        if(limit<ids.Length)Button(panel,"MORE",579,586,102,38,Iron,()=>Select(rank,limit,true),15);
        if(routePage>=0&&directions!=null)RoutePane(panel,directions);
        else{
        Picture(panel,key);
        Label(panel,card.Title,1010,149,389,65,25,Gold,TextAlignmentOptions.MidlineLeft,true);
        Label(panel,card.Price,1010,212,390,39,20,Warm);
        int y0=263;
        foreach(var need in card.Match){
            Label(panel,need.Label.ToUpperInvariant(),1010,y0,390,18,15,Gold);
            int height=Muster.Height(need.Text,card.Match.Length);
            Label(panel,need.Text,1010,y0+20,390,height,17,Warm,TextAlignmentOptions.TopLeft);
            y0+=height+25;
        }
        }
        Block(panel,"divider",Bronze,34,643,1370,1);
        Label(panel,$"Rank {rank}    •    {WinFlow.Track.Required(rank)} points",34,661,362,44,23,Gold);
        Label(panel,rank==RankBook.TitanLevel?"This portrait marks the planned Titan slot.":
              row.Training?"Training bonuses apply to orders placed after earning the rank. Match requirements still apply.":
              "One rank unlocks all listed rewards. Buildings, marks, research and force limits still apply in each match.",
              406,653,994,64,19,Faint);
    }
    static void Entry(string title,int start){
        float x=result?595:1113,y=result?789:32,w=410,h=54;
        Block(sheet,"outer shadow",new Color(.01f,.01f,.01f,.85f),x-4,y-3,w+8,h+8);
        Block(sheet,"outer rim",Bronze,x-2,y-2,w+4,h+4);
        var hot=Button(sheet,"",x,y,w,h,Iron,()=>Select(start));
        Block(hot,"top",new Color(.42f,.433f,.442f),1,0,w-2,1);
        Block(hot,"base",Ink,1,h-2,w-2,2);
        Block(hot,"field",new Color(.035f,.028f,.029f,.62f),5,5,w-10,h-10);
        Block(hot,"ribbon",Accent,5,5,5,h-10);
        float left=15;
        if(earned>0&&!result){
            Block(hot,"seal",Bronze,14,3,48,48);
            var mount=Block(hot,"profile",Ink,15,4,46,46);
            emblem=Stamp(mount,RankPortrait.Select(earned,null),46,46);
            left=67;
        }
        Label(hot,title,left,2,w-left-15,amount.Valid?26:h-4,18,Gold,TextAlignmentOptions.Center,true);
        if(amount.Valid){
            string note=award==3?"Victory +3":award==1?"Defeat +1":amount.Complete?"Maximum rank":result?"No points added":"Victory +3   /   Defeat +1";
            Label(hot,$"{amount.Display} / 126 points    •    {note}",left,27,w-left-15,21,15,Warm,TextAlignmentOptions.Center);
            Block(hot,"track",Bronze,left,49,w-left-15,2);
            if(amount.Fraction>0)Block(hot,"rank progress",Gold,left,49,(w-left-15)*amount.Fraction,2);
        }
        Block(hot,"end",Bronze,w-11,9,2,h-18);
    }
    internal static bool Present(GameObject view,RankBook catalogue,bool atResult,WinScore score,int prior,int gained){
        int current=score.Rank;
        if(!view||!view.activeInHierarchy)return false;
        var host=view.GetComponent<RectTransform>();
        if(!host||host.rect.width<320||host.rect.height<180)return false;
        if(!sheet||owner!=view.GetInstanceID()||amount!=score||from!=prior||atResult!=result||award!=gained){
            Clear();book=catalogue;result=atResult;owner=view.GetInstanceID();
            earned=current;from=prior;amount=score;award=gained;
            face=TMP_Settings.defaultFontAsset;
            if(!face){
                var labels=view.GetComponentsInChildren<TextMeshProUGUI>(false);
                foreach(var label in labels)if(label&&label.font){face=label.font;break;}
            }
            if(!face){Clear();return false;}
            sheet=Rect(host,"rewards",0,0,1600,900);
            sheet.pivot=sheet.anchorMin=sheet.anchorMax=new Vector2(.5f,.5f);
            sheet.anchoredPosition=Vector2.zero;
            string title=earned>from&&from>0?$"RANK {earned}    •    NEW REWARDS":
                earned==0?"CHAOS UNDIVIDED    •    PREVIEW":"CHAOS UNDIVIDED    •    RANK "+earned;
            int start=earned==0?1:earned>from&&from>0?from+1:Math.Min(RankBook.Last,earned+1);
            Entry(title,start);
        }
        sheet.localScale=Vector3.one*Mathf.Min(host.rect.width/1600,host.rect.height/900);
        return true;
    }
}
