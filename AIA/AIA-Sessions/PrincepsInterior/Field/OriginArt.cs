using System;
using System.IO;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace Princeps.Field;

// Only named art with the original checksums is accepted. No assembly from the
// optional package is loaded. The source folder can be removed as a single unit.
public sealed class OriginArt
{
    const string Female="Suit/Female/";
    public readonly string Directory;
    public readonly Vector3[] Rest=new Vector3[46];
    public readonly string[] Names=new string[46];
    public readonly Matrix4x4[] Bind=new Matrix4x4[46];
    public readonly Dictionary<string,Panel> Body=new();
    public readonly Panel Rifle,Pistol;

    public OriginArt(string directory)
    {
        Directory=directory;
        using(var b=Reader(Female+"Fitting.mesh"))
        {
            Expect(Header(b)=="VND6" && b.ReadInt32()==Rest.Length);
            for(int i=0;i<Rest.Length;i++)
            {
                Names[i]=b.ReadString();
                float F()=>b.ReadSingle();
                Bind[i]=Matrix4x4.Transpose(new(F(),F(),F(),F(),F(),F(),F(),F(),F(),F(),F(),F(),F(),F(),F(),F()));
                Expect(Matrix4x4.Invert(Bind[i],out var m));
                Rest[i]=m.Translation;
            }
            Expect(Names[8]=="L_Hand_ADJ" && Names[29]=="R_Hand_ADJ" && Names[22]=="Pelvis_ADJ");
            int count=b.ReadInt32();
            Expect(count==17);
            for(int i=0;i<count;i++)
            {
                string name=b.ReadString();
                Body.Add(name,new Panel(b,name,true));
            }
            Trailer(b);
        }
        Rifle=Piece("Rifle");
        Pistol=Piece("Pistol");
    }

    Panel Piece(string name)
    {
        using var r=Reader("Guns/"+name+".mesh");
        Expect(Header(r)=="VGUN");
        var mesh=new Panel(r,name,false);
        Trailer(r);
        return mesh;
    }
    static void Expect(bool good)
    {
        if(!good)throw new InvalidDataException("Unsupported Vindicare Origin art");
    }
    static string Header(BinaryReader r)=>Encoding.ASCII.GetString(r.ReadBytes(4));
    static void Trailer(BinaryReader r)=>Expect(Header(r)=="DONE" && r.BaseStream.Position==r.BaseStream.Length);
    BinaryReader Reader(string relative)=>new(new MemoryStream(Data(relative),false),Encoding.UTF8);
    public byte[] Data(string relative)=>Model.Pinned(Path.Combine(Directory,relative),Digest(relative));

    static string Digest(string path)=>path switch
    {
        "Guns/Pistol.mesh"=>"c911e3087652e0feca4e00e05cd71a3bc3c12fa453a5a8d6a975610579f390a2",
        "Guns/Pistol_d.png"=>"a5dee3d713cf059e7322de09d3672414e0a59b7a81f00088ce356b816b1970bc",
        "Guns/Pistol_m.png"=>"d628075d928ff226522a0c7bf81fde922701e6db3825f456ff532a07127aa90d",
        "Guns/Pistol_n.png"=>"6ad17796b7c55b86e4332a4b6430a1eabc30c0cfea9eb09e007183800039c15a",
        "Guns/Rifle.mesh"=>"3f40249e288973f55431c7d6efbf9b72538e1d3e274d82eb72c07589f366e3c9",
        "Guns/Rifle_d.png"=>"4a8c62274b924575d5cd90489b467f2150ee03b2402bc0f30a2a966eb2e46613",
        "Guns/Rifle_m.png"=>"662133ecddabd69b3ffdd6905d4a56d18fa7f5d50e4f4d28a93a1d6aef46bfa9",
        "Guns/Rifle_n.png"=>"6bbdaced489b6be006ae086721d0cb4f00454146b4445188a3bd167046cfcb95",
        "Suit/Female/Fitting.mesh"=>"21d9c8ae6bcb67f6d41284d9d7b21aab561114ebd8db59a103c0c2561afcce13",
        "Suit/Female/d.dds"=>"703af2b5e82bfd9a9b3e4d6546206b7745ea5566353ed90a0bc3b4044a6884ce",
        "Suit/Female/m.dds"=>"b32e3204fe07a6ae4e123cdee4a51bf255bdd47102bece3780bb255f9ed76976",
        "Suit/Female/n.dds"=>"f18573520d7611f92f0037faa6e3fb054532fc7465ce68acfdcb13d80531ebc2",
        _=>throw new InvalidDataException("Unknown Vindicare asset")
    };

    public sealed class Panel
    {
        public readonly string Name;
        public readonly Vector3[] Position,Normal;
        public readonly Vector4[] Tangent,Weights;
        public readonly Vector2[] UV;
        public readonly byte[] Joints;
        public readonly int[] Tri;
        public readonly int Split;
        public readonly Vector3 Bore;
        internal Panel(BinaryReader r,string name,bool skin)
        {
            Name=name;
            int n=r.ReadInt32(),count=r.ReadInt32();
            Split=r.ReadInt32();
            Expect(n>0 && n<30000 && count>0 && count<=120000 && count%3==0 && Split>=0 && Split<=count && Split%3==0);
            Position=new Vector3[n]; Normal=new Vector3[n]; Tangent=new Vector4[n];
            UV=new Vector2[n]; Tri=new int[count];
            Weights=skin?new Vector4[n]:Array.Empty<Vector4>();
            float F()=>r.ReadSingle();
            Vector4 Four()=>new(F(),F(),F(),F());
            if(!skin)Bore=new(0,F(),F());
            for(int i=0;i<n;i++)
            {
                Position[i]=new(F(),F(),F());
                Normal[i]=new(F(),F(),F());
                Tangent[i]=Four();
                UV[i]=new(F(),F());
                if(skin)Weights[i]=Four();
            }
            Joints=skin?r.ReadBytes(n*4):Array.Empty<byte>();
            for(int i=0;i<count;i++)
            {
                int vertex=r.ReadInt32();
                if((uint)vertex>=(uint)n)throw new InvalidDataException("Bad vertex");
                Tri[i]=vertex;
            }
        }
    }
}
