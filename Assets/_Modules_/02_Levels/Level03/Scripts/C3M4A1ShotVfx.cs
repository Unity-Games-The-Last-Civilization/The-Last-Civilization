using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace C3TreasurePuzzle
{
    /// <summary>Level03-only pooled presentation. No audio, colliders, damage, or game-state writes.</summary>
    [DefaultExecutionOrder(450), DisallowMultipleComponent]
    public sealed class C3M4A1ShotVfx : MonoBehaviour
    {
        internal const string ScenePath = "Assets/_Modules_/02_Levels/Level03/Scenes/C_Main.unity";
        internal const int Capacity = 12;
        private const float Lifetime = 2f, FlashDuration = .075f, TraceDuration = .065f;
        private static readonly string[] MetalNames={"metal","steel","cast iron","castiron","galvanized","aluminium","aluminum","grate","tread","conveyor","sorting bin","service_route","platform","walkway","handrail","stair","pipe"};
        private static readonly string[] MasonryNames={"concrete","cement","masonry","stone","brick","plaster","asphalt"};
        internal enum Surface { Generic, Metal, Masonry }
        private sealed class Pulse
        {
            public GameObject Root;
            public MeshRenderer Flash, Core, SmokeA, SmokeB, DustA, DustB, Mark, Shell;
            public readonly MeshRenderer[] Chips = new MeshRenderer[5];
            public LineRenderer Trace;
            public readonly LineRenderer[] Sparks = new LineRenderer[6];
            public Light Light;
            public Transform Muzzle, Camera, SurfaceAnchor;
            public Camera Projection;
            public Vector3 Start, End, Normal, Forward, Right, Up, ShellStart, MarkLocal, NormalLocal;
            public float Age, TraceDistance;
            public int Seed;
            public Surface Surface;
            public bool Active, Hit, ShowMuzzle;
        }
        private readonly Pulse[] pool = new Pulse[Capacity];
        // Unity native resources must be created on the main thread, not in a
        // MonoBehaviour field initializer (which can run on the loading thread).
        private MaterialPropertyBlock props;
        private Mesh quad, fragment;
        private Texture2D flashTexture, puffTexture, markTexture;
        private Material flashMat, puffMat, markMat, solidMat, lineMat;
        private int next, serial;
        internal bool Ready { get; private set; }
        internal static bool IsLevel03(Scene scene) => scene.path == ScenePath ||
            (scene.name == "DontDestroyOnLoad" && SceneManager.GetActiveScene().path == ScenePath);
        internal int ActiveCount
        {
            get { int count = 0; foreach (Pulse p in pool) if (p != null && p.Active) count++; return count; }
        }
        private void Awake()
        {
            props = new MaterialPropertyBlock();
            Shader shader = Resources.Load<Shader>("C3M4A1_R5e_Vfx");
            if (!shader || !shader.isSupported)
            {
                Debug.LogError("Level03 R5e particle shader missing or unsupported; using legacy shot presentation.", this);
                return;
            }
            quad = BuildQuad();
            fragment = BuildFragment();
            flashTexture = MakeTexture("R5e irregular flash", 0);
            puffTexture = MakeTexture("R5e soft smoke", 1);
            markTexture = MakeTexture("R5e surface mark", 2);
            flashMat = MaterialFor(shader, flashTexture, true);
            puffMat = MaterialFor(shader, puffTexture, false);
            markMat = MaterialFor(shader, markTexture, false);
            solidMat = MaterialFor(shader, Texture2D.whiteTexture, false);
            lineMat = MaterialFor(shader, Texture2D.whiteTexture, true);
            // Allocate only once per held weapon. No physics objects or AudioSources.
            for (int i = 0; i < Capacity; i++)
            {
                Pulse p = new Pulse { Root = new GameObject("R5e_Presentation_" + i) };
                p.Root.transform.SetParent(transform, false);
                p.Root.SetActive(false);
                pool[i] = p;
                p.Flash = ObjectFor(p, "WarmFlash", quad, flashMat);
                p.Core = ObjectFor(p, "WhiteCore", quad, flashMat);
                p.SmokeA = ObjectFor(p, "MuzzleSmokeA", quad, puffMat);
                p.SmokeB = ObjectFor(p, "MuzzleSmokeB", quad, puffMat);
                p.Trace = Line(p, "BriefWarmTrace");
                p.DustA = ObjectFor(p, "DustA", quad, puffMat);
                p.DustB = ObjectFor(p, "DustB", quad, puffMat);
                p.Mark = ObjectFor(p, "SurfaceMark", quad, markMat);
                p.Shell = ObjectFor(p, "BrassVisual", fragment, solidMat);
                for (int j = 0; j < p.Sparks.Length; j++) p.Sparks[j] = Line(p, "GlowingSpark_" + j);
                for (int j = 0; j < p.Chips.Length; j++) p.Chips[j] = ObjectFor(p, "SurfaceChip_" + j, fragment, solidMat);
                p.Light = new GameObject("WarmMuzzleLight").AddComponent<Light>();
                p.Light.transform.SetParent(p.Root.transform, false);
                p.Light.type = LightType.Point; p.Light.shadows = LightShadows.None;
                p.Light.range = 1.8f; p.Light.color = new Color(1f, .60f, .24f);
                p.Light.enabled = false;
            }
            Ready = true;
        }
        private static Mesh BuildQuad()
        {
            var m = new Mesh { name = "R5e billboard" };
            m.vertices = new[] { new Vector3(-.5f,-.5f,0), new Vector3(.5f,-.5f,0), new Vector3(.5f,.5f,0), new Vector3(-.5f,.5f,0) };
            m.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            m.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            m.triangles = new[] { 0,1,2,0,2,3 }; m.RecalculateBounds(); return m;
        }
        private static Mesh BuildFragment()
        {
            // Faceted abstract prop/particle mesh; purely screen decoration.
            var m = new Mesh { name = "R5e small visual fragment" };
            const int sides = 8;
            Vector3[] vertices = new Vector3[sides * 2 + 2];
            Color[] colors = new Color[vertices.Length];
            Vector2[] uv = new Vector2[vertices.Length];
            int[] tris = new int[sides * 12];
            for (int i = 0; i < sides; i++)
            {
                float a = i * Mathf.PI * 2f / sides;
                Vector3 v = new Vector3(Mathf.Cos(a)*.5f, 0, Mathf.Sin(a)*.5f);
                vertices[i] = v + Vector3.down*.5f; vertices[i+sides] = v + Vector3.up*.5f;
                colors[i] = colors[i+sides] = Color.Lerp(Color.gray,Color.white,.55f+.4f*Mathf.Cos(a));
                int j = (i+1)%sides, k = i*12;
                tris[k]=i; tris[k+1]=j; tris[k+2]=i+sides;
                tris[k+3]=j; tris[k+4]=j+sides; tris[k+5]=i+sides;
                tris[k+6]=2*sides; tris[k+7]=j; tris[k+8]=i;
                tris[k+9]=2*sides+1; tris[k+10]=i+sides; tris[k+11]=j+sides;
            }
            vertices[2*sides]=Vector3.down*.5f; vertices[2*sides+1]=Vector3.up*.5f;
            colors[2*sides]=colors[2*sides+1]=Color.white;
            m.vertices=vertices; m.colors=colors; m.uv=uv; m.triangles=tris; m.RecalculateBounds(); return m;
        }
        private static Texture2D MakeTexture(string label, int kind)
        {
            const int n = 96;
            var texture = new Texture2D(n,n,TextureFormat.RGBA32,false) { name = label, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            Color32[] pixels = new Color32[n*n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                float u = 2f*(x+.5f)/n-1f, v = 2f*(y+.5f)/n-1f;
                float r = Mathf.Sqrt(u*u+v*v), a = Mathf.Atan2(v,u);
                float organic = .83f+.11f*Mathf.Sin(a*5f+.7f)+.06f*Mathf.Cos(a*9f-1.3f);
                float alpha;
                if (kind == 0)
                {
                    float edge = Mathf.Clamp01(1f-r/Mathf.Max(.4f,organic));
                    alpha = Mathf.Pow(edge,.65f)*(.8f+.2f*Mathf.Sin(u*24f+v*19f));
                    alpha += .35f*Mathf.Exp(-r*r*19f);
                }
                else if (kind == 1)
                {
                    float cloud = .72f+.14f*Mathf.Sin(u*13f+v*9f)+.13f*Mathf.Cos(v*17f-u*6f);
                    alpha = Mathf.Pow(Mathf.Clamp01(1f-r*r),2.2f)*cloud;
                }
                else alpha = Mathf.Pow(Mathf.Clamp01(1f-r/Mathf.Max(.46f,organic)),1.25f)*(.7f+.3f*Mathf.Cos(u*39f-v*27f));
                pixels[y*n+x] = new Color32(255,255,255,(byte)Mathf.RoundToInt(Mathf.Clamp01(alpha)*255f));
            }
            texture.SetPixels32(pixels); texture.Apply(false,true); return texture;
        }
        private static Material MaterialFor(Shader shader, Texture texture, bool additive)
        {
            Material m = new Material(shader) { name = "R5e transient " + texture.name, mainTexture = texture };
            m.SetFloat("_DstBlend",(float)(additive?BlendMode.One:BlendMode.OneMinusSrcAlpha)); return m;
        }
        private static MeshRenderer ObjectFor(Pulse pulse,string label,Mesh mesh,Material mat)
        {
            var go = new GameObject(label); go.transform.SetParent(pulse.Root.transform,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=go.AddComponent<MeshRenderer>(); renderer.sharedMaterial=mat;
            renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;renderer.lightProbeUsage=LightProbeUsage.Off;
            renderer.enabled=false;
            return renderer;
        }
        private LineRenderer Line(Pulse pulse,string label)
        {
            var go = new GameObject(label); go.transform.SetParent(pulse.Root.transform,false);
            var line=go.AddComponent<LineRenderer>(); line.sharedMaterial=lineMat;
            line.positionCount=2;line.useWorldSpace=true;line.numCapVertices=2;
            line.shadowCastingMode=ShadowCastingMode.Off;line.receiveShadows=false;
            line.enabled=false;
            return line;
        }
        internal static Surface ClassifyName(string name)
        {
            if (string.IsNullOrEmpty(name)) return Surface.Generic;
            name=name.ToLowerInvariant();
            foreach(string word in MetalNames)
                if(name.Contains(word)) return Surface.Metal;
            foreach(string word in MasonryNames)
                if(name.Contains(word)) return Surface.Masonry;
            return Surface.Generic;
        }
        private static Surface Classify(Collider collider)
        {
            if (!collider) return Surface.Generic;
            var renderer=collider.GetComponent<Renderer>();
            if(renderer && renderer.sharedMaterial)
            {
                Material material=renderer.sharedMaterial;
                Surface s=ClassifyName(material.name);
                if(s==Surface.Generic && material.HasProperty("_MainTex") && material.mainTexture)
                    s=ClassifyName(material.mainTexture.name);
                if(s!=Surface.Generic) return s;
            }
            if(collider.sharedMaterial)
            {
                Surface s=ClassifyName(collider.sharedMaterial.name);
                if(s!=Surface.Generic) return s;
            }
            // Never classify an entire factory root as a metal surface.
            Surface leaf=ClassifyName(collider.name);
            if(leaf!=Surface.Generic) return leaf;
            Transform parent=collider.transform.parent;
            return parent?ClassifyName(parent.name):Surface.Generic;
        }
        private static bool Nearest(Vector3 from,Vector3 to,Transform owner,out RaycastHit nearest)
        {
            nearest=default;Vector3 delta=to-from;float distance=delta.magnitude;
            if(distance<.001f) return false;
            float best=distance+.001f; bool found=false;
            foreach(RaycastHit h in Physics.RaycastAll(from,delta/distance,distance,~0,QueryTriggerInteraction.Ignore))
                if(h.collider && !h.transform.IsChildOf(owner) && h.distance<best)
                {nearest=h;best=h.distance;found=true;}
            return found;
        }
        internal void Fire(Transform eye,Transform muzzle,Transform owner,Vector3 hit,bool surfaceHit,Collider hitCollider,Vector3 hitNormal)
        {
            if(!Ready || !isActiveAndEnabled || !eye || !muzzle || !owner || !IsLevel03(eye.gameObject.scene)) return;
            Pulse p=pool[next]; next=(next+1)%Capacity;
            // Stage a complete shot while hidden, including when a live slot
            // is recycled. No default-sized white mesh may be shown mid-draw.
            Deactivate(p);
            p.Seed=++serial; p.Age=0; p.Muzzle=muzzle; p.Camera=eye;
            p.Projection=eye.GetComponent<Camera>();
            if(!p.Projection)
            {
                FailPresentation(new InvalidOperationException("R5e-1 requires the active camera for VFX projection."));
                return;
            }
            p.Start=muzzle.position;p.End=hit;
            p.Forward=muzzle.forward;p.Right=muzzle.right;p.Up=muzzle.up;
            p.ShowMuzzle=Vector3.Dot(p.Start-eye.position,eye.forward)>.08f &&
                !Nearest(eye.position,p.Start,owner,out _);
            foreach(Collider c in Physics.OverlapSphere(p.Start,.02f,~0,QueryTriggerInteraction.Ignore))
                if(c && !c.transform.IsChildOf(owner)){p.ShowMuzzle=false;break;}
            p.TraceDistance=Vector3.Distance(p.Start,hit);
            if(Nearest(p.Start,hit,owner,out RaycastHit obstruction))
                p.TraceDistance=Mathf.Min(p.TraceDistance,obstruction.distance);
            // The trace may be clipped by visual cover. The actual impact never moves.
            p.Hit=surfaceHit;
            p.Normal=hitNormal.sqrMagnitude>.01f?hitNormal.normalized:(p.Start-hit).normalized;
            if(p.Normal.sqrMagnitude<.01f)p.Normal=-p.Forward;
            p.Surface=Classify(hitCollider);
            p.SurfaceAnchor=hitCollider?hitCollider.transform:null;
            p.MarkLocal=p.SurfaceAnchor?p.SurfaceAnchor.InverseTransformPoint(hit):hit;
            p.NormalLocal=p.SurfaceAnchor?p.SurfaceAnchor.InverseTransformDirection(p.Normal):p.Normal;
            p.ShellStart=p.Start-p.Forward*.42f+p.Right*.10f+p.Up*.025f;
            if(!TryDraw(p))return;
            p.Active=true;
            p.Root.SetActive(true);
        }
        private void LateUpdate()
        {
            foreach(Pulse p in pool)
            {
                if(p==null || !p.Active)continue;
                if(!p.Camera || !p.Projection || !IsLevel03(p.Camera.gameObject.scene)){Deactivate(p);continue;}
                // Newly created pulses must survive at least their initial rendered frame.
                if(p.Age>=Lifetime){Deactivate(p);continue;}
                if(!TryDraw(p))return;
                p.Age+=Time.deltaTime;
            }
        }
        private bool TryDraw(Pulse p)
        {
            try { Draw(p); return true; }
            catch(Exception ex)
            {
                // Surface the underlying failure once, clear *all* visible
                // geometry and prevent a broken pulse from retrying forever.
                FailPresentation(ex);
                return false;
            }
        }
        private void FailPresentation(Exception ex)
        {
            Ready=false;
            Clear();
            Debug.LogException(ex,this);
        }
        private void Tint(Renderer r,Color tint)
        {
            // A domain/scene reload or unexpected missing reference must not
            // leave an enabled renderer at its default white material.
            if(props==null)props=new MaterialPropertyBlock();
            props.Clear();props.SetColor("_Tint",tint);r.SetPropertyBlock(props);
        }
        internal static float ViewportScaleLimit(float depth,float near,float radius,float width,float height)
        {
            if(float.IsNaN(depth) || float.IsInfinity(depth) || float.IsNaN(radius) || float.IsInfinity(radius) ||
                float.IsNaN(width) || float.IsInfinity(width) || float.IsNaN(height) || float.IsInfinity(height) ||
                depth<=near+.04f || radius<=0f) return 0f;
            // At most 22% of either viewport dimension, with a conservative
            // near-plane margin. Preserve the existing world size otherwise.
            float limit=Math.Min(1f,(depth-near-.02f)/radius);
            if(width>.22f)limit=Math.Min(limit,.22f/width);
            if(height>.22f)limit=Math.Min(limit,.22f/height);
            return limit;
        }
        private void Shape(Pulse p,MeshRenderer r,bool on,Vector3 position,Quaternion rotation,Vector3 scale,Color tint)
        {
            r.enabled=false;if(!on)return;
            r.transform.SetPositionAndRotation(position,rotation);r.transform.localScale=scale;
            Camera camera=p.Projection;
            Vector3 projected=camera.WorldToViewportPoint(position);
            // Both authored meshes fit within a unit cube. The world-space
            // bounding sphere also accounts for the weapon parent's scale.
            float radius=.5f*r.transform.lossyScale.magnitude;
            Vector3 horizontal=camera.WorldToViewportPoint(position+camera.transform.right*radius);
            Vector3 vertical=camera.WorldToViewportPoint(position+camera.transform.up*radius);
            float limit=ViewportScaleLimit(projected.z,camera.nearClipPlane,radius,
                2f*Mathf.Abs(horizontal.x-projected.x),2f*Mathf.Abs(vertical.y-projected.y));
            if(limit<=.001f)return;
            r.transform.localScale=scale*limit;
            Tint(r,tint);
            r.enabled=true;
        }
        private static void Segment(LineRenderer r,bool on,Vector3 a,Vector3 b,float width,Color color)
        {
            r.enabled=on;if(!on)return;
            r.SetPosition(0,a);r.SetPosition(1,b);r.startWidth=width;r.endWidth=width*.45f;
            r.startColor=r.endColor=color;
        }
        private static Color Alpha(Color c,float a){c.a=Mathf.Clamp01(a);return c;}
        private void Draw(Pulse p)
        {
            float t=p.Age;
            Quaternion billboard=p.Camera.rotation;
            float flashFade=1f-Mathf.Clamp01(t/FlashDuration);
            bool flash=p.ShowMuzzle && p.Muzzle && t<FlashDuration;
            Vector3 muzzle=p.Muzzle?p.Muzzle.position:p.Start;
            Vector3 forward=p.Muzzle?p.Muzzle.forward:p.Forward;
            Quaternion flashRot=billboard*Quaternion.Euler(0,0,p.Seed*79f);
            Shape(p,p.Flash,flash,muzzle+forward*.045f,flashRot,Vector3.one*(.26f+.10f*flashFade),Alpha(new Color(1,.47f,.12f),flashFade*.92f));
            Shape(p,p.Core,flash,muzzle+forward*.06f,flashRot*Quaternion.Euler(0,0,29),Vector3.one*(.10f+.11f*flashFade),Alpha(new Color(1,.92f,.66f),flashFade));
            p.Light.enabled=flash;p.Light.transform.position=muzzle+forward*.10f;p.Light.intensity=flash?2.4f*flashFade:0;
            Vector3 dir=(p.End-p.Start).normalized;
            float head=Mathf.Min(p.TraceDistance,Mathf.Lerp(p.TraceDistance*.40f,p.TraceDistance,Mathf.Clamp01(t/TraceDuration)));
            float length=Mathf.Min(.52f,head);
            Segment(p.Trace,p.ShowMuzzle && t<TraceDuration && length>.03f,p.Start+dir*(head-length),p.Start+dir*head,.010f,Alpha(new Color(1,.80f,.39f),.9f*(1-t/TraceDuration)));
            float smokeAlpha=(1-Mathf.Clamp01(t/.55f))*.32f;
            bool smoke=p.ShowMuzzle && t<.55f;
            Color smokeColor=Alpha(new Color(.48f,.45f,.40f),smokeAlpha);
            Shape(p,p.SmokeA,smoke,p.Start+p.Forward*(.08f+t*.26f)+Vector3.up*(t*.31f),billboard,Vector3.one*(.11f+t*.28f),smokeColor);
            Shape(p,p.SmokeB,smoke,p.Start+p.Forward*(.15f+t*.36f)+Vector3.up*(.045f+t*.40f)+p.Right*t*.12f,billboard*Quaternion.Euler(0,0,53),Vector3.one*(.13f+t*.32f),Alpha(smokeColor,smokeAlpha*.72f));
            bool shell=p.ShowMuzzle && t<.52f;
            Vector3 shellPosition=p.ShellStart+p.Right*t*.78f+p.Up*(t*.40f-t*t*1.4f)-p.Forward*t*.16f;
            Shape(p,p.Shell,shell,shellPosition,Quaternion.LookRotation(p.Forward,p.Up)*Quaternion.Euler(t*780f,65f+t*390f,t*520f),new Vector3(.024f,.059f,.024f),Alpha(new Color(.68f,.46f,.14f),1));
            bool metal=p.Surface==Surface.Metal;
            Vector3 impact=p.SurfaceAnchor?p.SurfaceAnchor.TransformPoint(p.MarkLocal):p.End;
            Vector3 normal=p.SurfaceAnchor?p.SurfaceAnchor.TransformDirection(p.NormalLocal).normalized:p.Normal;
            Vector3 right=Vector3.Cross(normal,Vector3.up).normalized;
            if(right.sqrMagnitude<.01f)right=Vector3.right;
            Vector3 up=Vector3.Cross(right,normal).normalized;
            impact+=normal*.012f;
            for(int i=0;i<p.Sparks.Length;i++)
            {
                float a=i*Mathf.PI*2f/p.Sparks.Length+p.Seed*.83f;
                Vector3 d=(right*Mathf.Cos(a)+up*Mathf.Sin(a)+normal*.55f).normalized;
                Vector3 pos=impact+d*t*(1.5f+i*.16f)+Vector3.down*t*t*1.7f;
                Segment(p.Sparks[i],p.Hit && metal && t<.19f,pos,pos+d*.065f,.009f,Alpha(new Color(1,.55f,.12f),1-t/.19f));
            }
            float dustAlpha=(1-Mathf.Clamp01(t/.48f))*(metal?.13f:.45f);
            Color dust=Alpha(metal?new Color(.39f,.39f,.37f):new Color(.64f,.58f,.48f),dustAlpha);
            Shape(p,p.DustA,p.Hit && t<.48f,impact+normal*(.035f+t*.14f)+Vector3.up*t*.17f,billboard,Vector3.one*(.09f+t*.34f),dust);
            Shape(p,p.DustB,p.Hit && !metal && t<.48f,impact+normal*(.02f+t*.10f)+right*t*.15f,billboard*Quaternion.Euler(0,0,73),Vector3.one*(.13f+t*.31f),Alpha(dust,dustAlpha*.7f));
            for(int i=0;i<p.Chips.Length;i++)
            {
                float a=p.Seed*.63f+i*2.4f;
                Vector3 d=(right*Mathf.Cos(a)+up*Mathf.Sin(a)+normal*.7f).normalized;
                Vector3 pos=impact+d*t*(.6f+i*.1f)+Vector3.down*t*t*1.6f;
                Shape(p,p.Chips[i],p.Hit && !metal && t<.35f,pos,Quaternion.Euler(t*600+i*47,t*430,t*300),Vector3.one*(.015f+i*.002f),Alpha(new Color(.62f,.57f,.49f),1-t/.35f));
            }
            bool mark=p.Hit && p.Surface!=Surface.Generic && p.SurfaceAnchor && t<Lifetime;
            Shape(p,p.Mark,mark,impact,Quaternion.LookRotation(normal,up),Vector3.one*(metal?.075f:.085f),Alpha(new Color(.12f,.10f,.08f),.77f*Mathf.Clamp01((Lifetime-t)/.4f)));
        }
        private static void Deactivate(Pulse p){p.Active=false;if(p.Root)p.Root.SetActive(false);}
        internal void Clear(){foreach(Pulse p in pool)if(p!=null)Deactivate(p);next=0;}
        private void OnDisable()=>Clear();
        private void OnDestroy()
        {
            Clear();
            foreach(Pulse p in pool) if(p!=null && p.Root) Destroy(p.Root);
            foreach(UnityEngine.Object o in new UnityEngine.Object[]{quad,fragment,flashTexture,puffTexture,markTexture,flashMat,puffMat,markMat,solidMat,lineMat}) if(o)Destroy(o);
            Ready=false;
        }
    }
}
