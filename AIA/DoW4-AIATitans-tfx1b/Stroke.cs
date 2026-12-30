using System;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace AIATitans
{
    // One confirmed visual event. The owning puppet tracks visibility and lifetime.
    internal sealed class Stroke : IDisposable
    {
        // HDRP materials are shared only while a stroke is live. No render state
        // on the original model, native effect or game material is modified.
        private sealed class Ink
        {
            internal Material Edge, Core;
            private int users;

            private static Material Make(Shader shader, Color color, bool core)
            {
                var m = new Material(shader);
                try
                {
                    m.name = core ? "AIA Titan ember" : "AIA Titan corona";
                    string tint = m.HasProperty("_UnlitColor") ? "_UnlitColor" : "_BaseColor";
                    if (!m.HasProperty(tint) || !m.HasProperty("_EmissiveColor"))
                        throw new InvalidOperationException("Incompatible HDRP emissive material");
                    m.SetColor(tint, new Color(.15f * color.r, .15f * color.g, .15f * color.b, color.a));
                    m.SetColor("_EmissiveColor", color);
                    void Set(string key, float value) { if (m.HasProperty(key)) m.SetFloat(key, value); }
                    Set("_EmissiveExposureWeight", 0f);
                    Set("_SurfaceType", 1f);
                    Set("_BlendMode", 0f);
                    Set("_SrcBlend", 1f);
                    Set("_DstBlend", 10f);
                    Set("_AlphaSrcBlend", 1f);
                    Set("_AlphaDstBlend", 10f);
                    Set("_ZWrite", 0f);
                    Set("_TransparentZWrite", 0f);
                    Set("_CullMode", 0f);
                    Set("_CullModeForward", 0f);
                    m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    m.renderQueue = core ? 3002 : 3001;
                    return m;
                }
                catch { Object.Destroy(m); throw; }
            }

            internal void Acquire(string style)
            {
                if (users == 0)
                {
                    var shader = Shader.Find("HDRP/Unlit");
                    if (!shader || !shader.isSupported) shader = Shader.Find("HDRP/Lit");
                    if (!shader || !shader.isSupported)
                        throw new InvalidOperationException("Titan FX requires an HDRP shader");
                    var colors=style switch
                    {
                        "hellstrike" => (new Color(2.2f,.007f,.028f,.71f),new Color(5.6f,.31f,.185f,1f)),
                        "volcano" => (new Color(.008f,1.2f,2.85f,.68f),new Color(1.9f,5.9f,6.2f,1f)),
                        "laser" => (new Color(.025f,1.85f,.004f,.68f),new Color(2.5f,6.1f,.38f,1f)),
                        "plasma" => (new Color(.01f,1.15f,3.2f,.8f),new Color(3.85f,6.05f,6.7f,1f)),
                        "vulcan" => (new Color(2.8f,.7f,.006f,.7f),new Color(6.4f,4.6f,2.9f,1f)),
                        _ => (new Color(2.8f,.085f,.008f,.7f),new Color(6.4f,2.1f,.26f,1f))
                    };
                    Edge=Make(shader,colors.Item1,false);
                    try { Core=Make(shader,colors.Item2,true); }
                    catch { Object.Destroy(Edge); Edge = null; throw; }
                }
                users++;
            }

            internal void Release()
            {
                if (--users != 0) return;
                if (Core) Object.Destroy(Core);
                if (Edge) Object.Destroy(Edge);
                Core = Edge = null;
            }
        }

        private static readonly Ink BeamInk=new(), BoltInk=new(), VolcanoInk=new(), LaserInk=new(), PlasmaInk=new(), VulcanInk=new();
        internal static bool IsRay(string id)=>id=="hellstrike"||id=="volcano"||id=="laser";
        private readonly bool tracer;
        private readonly Ink ink;
        private readonly bool beam;
        private readonly Transform tip;
        private readonly float duration, width, trail;
        private Vector3 origin, axis, control1, control2, destination;
        private int cycle;
        private readonly float[] arc;
        private readonly Vector3[] path;
        private readonly Vector3 launch;
        private readonly LineRenderer edge, core, flash;
        private GameObject root;
        private bool disposed;
        private const int Segments = 48, Knots = 6;

        // Read the actual renderer sample, even if a later pose update moved
        // the socket after Step. Traveling shots retain the first world sample.
        internal Vector3 Start
        {
            get
            {
                if (!beam) return launch;
                CheckAttachment();
                return WorldStart();
            }
        }

        private Vector3 WorldStart() => core.useWorldSpace ? core.GetPosition(0) :
            core.transform.TransformPoint(core.GetPosition(0));

        private void CheckAttachment()
        {
            if (disposed || !tip || !root || !edge || !core || !flash ||
                (beam && (root.transform.parent != tip || core.transform.parent != root.transform ||
                flash.transform.parent != root.transform)))
                throw new InvalidOperationException("Titan stroke lost its socket or renderer");
        }

        internal Stroke(string part, Transform tip, Vector3 end, float duration)
        {
            if (!tip || !float.IsFinite(duration) || duration <= 0f)
                throw new ArgumentException("Missing visual origin or duration");
            this.tip = tip;
            this.duration = duration;
            origin = tip.position;
            axis = tip.forward.normalized;
            destination = end;
            float distance = Vector3.Distance(origin, end);
            if (!float.IsFinite(distance) || distance < .05f || !(axis.sqrMagnitude > .99f))
                throw new ArgumentException("Invalid visual endpoints");
            beam=IsRay(part);
            tracer=part=="vulcan";
            bool tail = part == "tail";
            width=part switch { "hellstrike"=>1.18f, "volcano"=>.84f, "laser"=>.30f, "vulcan"=>.16f, "plasma"=>1.22f, "apoc"=>.4f, "tail"=>.86f, _=>throw new ArgumentException("Unknown Titan effect") };
            trail=tail?5.2f:tracer?1.8f:part=="plasma"?2.2f:3.2f;
            if (!beam)
            {
                // The first tangent coincides with the bore. Raise the second
                // control above the back before the flight bends down. All four
                // points are frozen in world space, even if the vehicle turns.
                control1 = origin + axis * MathF.Min(distance * .27f, tail ? 16f : 10f);
                var guide = Vector3.Lerp(origin, end, .53f);
                guide.y = MathF.Max(origin.y, end.y) +
                    (tail ? Math.Clamp(distance * .23f, 35f, 58f) : Math.Clamp(distance * .16f, 9f, 32f));
                control2 = guide;
                // Direct fire uses a short transition from the mounted axis.
                if(tracer || part=="plasma"){
                    control1=origin+axis*MathF.Min(distance*.08f,1.4f);
                    control2=Vector3.Lerp(origin,end,.62f);
                }
                arc = new float[Segments + 1];
                path = new Vector3[Segments + 1];
                Rebuild();
            }
            ink=part switch { "hellstrike"=>BeamInk,"laser"=>LaserInk,"volcano"=>VolcanoInk,"plasma"=>PlasmaInk,"vulcan"=>VulcanInk,_=>BoltInk };
            ink.Acquire(part);
            try
            {
                root = new GameObject("UAPort Titan visual " + part);
                root.SetActive(false);
                if (beam)
                {
                    // The model applies its own 1.62 scale. Cancel that scale in
                    // the ribbon so its width stays in world units.
                    var scale = tip.lossyScale;
                    if (!float.IsFinite(scale.sqrMagnitude) || MathF.Abs(scale.x) < .0001f ||
                        MathF.Abs(scale.y) < .0001f || MathF.Abs(scale.z) < .0001f)
                        throw new InvalidOperationException("Invalid Titan socket scale");
                    root.transform.SetParent(tip, false);
                    root.transform.localPosition = Vector3.zero;
                    root.transform.localScale = new Vector3(1f/scale.x, 1f/scale.y, 1f/scale.z);
                }
                var model = tip.GetComponentInParent<MeshRenderer>(true);
                root.layer = model ? model.gameObject.layer : tip.gameObject.layer;
                uint mask = model ? model.renderingLayerMask : 1u;
                edge = Ribbon(root, ink.Edge, beam ? 2 : Knots, mask);
                core = Ribbon(Child("core"), ink.Core, beam ? 2 : Knots, mask);
                flash = Ribbon(Child("flare"), ink.Core, 2, mask);
                Step(0f, end);
                launch = WorldStart();
                if (!(Vector3.Distance(launch, origin) < .01f))
                    throw new InvalidOperationException("Titan stroke start failed readback");
                root.SetActive(true);
            }
            catch { Dispose(); throw; }
        }

        private GameObject Child(string name)
        {
            var go = new GameObject("UAPort Titan " + name);
            try
            {
                go.transform.SetParent(root.transform, false);
                go.layer = root.layer;
                return go;
            }
            catch { Object.Destroy(go); throw; }
        }

        private LineRenderer Ribbon(GameObject go, Material material, int knots, uint mask)
        {
            var line = go.AddComponent(Il2CppType.Of<LineRenderer>()).Cast<LineRenderer>();
            line.sharedMaterial = material;
            line.renderingLayerMask = mask;
            line.useWorldSpace = !beam;
            line.alignment = LineAlignment.View;
            line.generateLightingData = true;
            line.numCapVertices = 0;
            line.loop = false;
            line.positionCount = knots;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        private void Rebuild()
        {
            path[0]=origin;
            for(int i=1;i<=Segments;i++){
                path[i]=Curve((float)i/Segments);
                arc[i]=arc[i-1]+Vector3.Distance(path[i-1],path[i]);
            }
        }
        private Vector3 Curve(float t)
        {
            float u = 1f - t;
            return u*u*u*origin + 3f*u*u*t*control1 + 3f*u*t*t*control2 + t*t*t*destination;
        }

        // Reparameterize the curve by length to keep the tail short even at
        // high speed and to avoid a stationary streak near the top of the arc.
        private Vector3 AtDistance(float d)
        {
            if (d <= 0) return origin;
            if (d >= arc[Segments]) return destination;
            int i = 1;
            while (i < Segments && arc[i] < d) i++;
            float f = (d - arc[i-1]) / MathF.Max(1e-6f, arc[i] - arc[i-1]);
            return Vector3.Lerp(path[i - 1], path[i], f);
        }

        private void Point(int index, Vector3 value)
        {
            edge.SetPosition(index, value);
            core.SetPosition(index, value);
        }

        internal void Step(float elapsed, Vector3 end)
        {
            if (disposed) return;
            CheckAttachment();
            if (!float.IsFinite(elapsed)) throw new InvalidOperationException("Invalid stroke clock");
            elapsed = MathF.Max(elapsed, 0f);
            float pulse = 1f + .055f * MathF.Sin(elapsed * 37f);
            var socket = tip.position;
            if (beam)
            {
                if (!float.IsFinite((end-socket).sqrMagnitude))
                    throw new ArgumentException("Invalid beam endpoint");
                Point(0, Vector3.zero);
                Point(1, root.transform.InverseTransformPoint(end));
                edge.startWidth = edge.endWidth = width * pulse;
                core.startWidth = core.endWidth = width * .31f * pulse;
            }
            else
            {
                // Each tracer in the same visual burst leaves the current socket.
                // Freeze its world path only until the next visible tracer.
                if(tracer && elapsed<duration){
                    int bursts=Math.Clamp((int)MathF.Round(duration/.25f),1,12);
                    float phase=elapsed*bursts/duration;
                    if((int)phase!=cycle){
                        cycle=(int)phase;
                        origin=socket;
                        axis=tip.forward.normalized;
                        destination=end;
                        float dist=Vector3.Distance(end,socket);
                        if(!float.IsFinite(dist) || dist<.05f)throw new InvalidOperationException("Invalid tracer target");
                        control1=origin+axis*MathF.Min(dist*.08f,1.4f);
                        control2=Vector3.Lerp(origin,destination,.62f);
                        Rebuild();
                        elapsed=0;
                    }else elapsed=(phase-cycle)*duration;
                }
                float length = arc[Segments];
                float head = MathF.Min(length, MathF.Max(.5f * width, length * (elapsed / duration)));
                float back = MathF.Max(0f, head - trail);
                for (int i = 0; i < Knots; i++)
                    Point(i, AtDistance(back + (head - back) * i / (Knots - 1)));
                edge.startWidth = .03f * width;
                edge.endWidth = width;
                core.startWidth = .012f * width;
                core.endWidth = .55f * width;
            }
            float flare = beam ? pulse : MathF.Max(0f, 1f - elapsed / (tracer?.55f:.13f));
            flash.enabled = flare > 0f;
            if (flare > 0f)
            {
                var flareEnd = socket + (beam ? (end-socket).normalized : tip.forward) * (width * .78f * flare);
                flash.SetPosition(0, beam ? Vector3.zero : socket);
                flash.SetPosition(1, beam ? flash.transform.InverseTransformPoint(flareEnd) : flareEnd);
                flash.startWidth = width * 1.18f * flare;
                flash.endWidth = width * .23f * flare;
            }
        }

        private void ReleaseDetached(LineRenderer line)
        {
            if (!line) return;
            var child = line.transform;
            if (!child || (root && child.parent == root.transform)) return;
            line.enabled = false;
            Object.Destroy(child.gameObject);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try
            {
                // Normally the hierarchy is destroyed in one operation. If a
                // socket was recycled, reclaim any detached child we created.
                ReleaseDetached(core);
                ReleaseDetached(flash);
                if (root) { root.SetActive(false); Object.Destroy(root); }
                root = null;
            }
            finally { ink.Release(); }
        }
    }
}

