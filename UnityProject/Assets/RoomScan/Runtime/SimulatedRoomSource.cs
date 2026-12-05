using UnityEngine;

namespace RoomScan
{
    public sealed class SimulatedRoomSource : MonoBehaviour
    {
        public ScanSession Session;
        public Camera Viewer;
        public Transform Geometry;
        public bool AutoTour=true;
        public int Width=96, Height=64;
        public float CaptureRate=5;
        float nextCapture, yaw, pitch, started;
        bool truth;

        void Start() { started=Time.realtimeSinceStartup; SetGroundTruth(false); }

        void Update()
        {
            float dt=Time.unscaledDeltaTime;
            float horizontal=Session.AutomatedPreview?0:Input.GetAxisRaw("Horizontal");
            float vertical=Session.AutomatedPreview?0:Input.GetAxisRaw("Vertical");
            bool down=!Session.AutomatedPreview && Input.GetKey(KeyCode.Q), up=!Session.AutomatedPreview && Input.GetKey(KeyCode.E);
            bool mouse=!Session.AutomatedPreview && Input.GetMouseButton(0) && Input.mousePosition.x>420 && (Session.Stereo==null || !Session.Stereo.PointerOverPanel());
            bool moving=Mathf.Abs(horizontal)+Mathf.Abs(vertical)>0 || down || up;
            if(mouse || moving) AutoTour=false;
            if(AutoTour)
            {
                float t=Time.realtimeSinceStartup-started;
                yaw=15+t*13; pitch=8+8*Mathf.Sin(t*.25f);
                Viewer.transform.position=new Vector3(.8f*Mathf.Sin(t*.18f),1.5f,-.5f+.7f*Mathf.Cos(t*.18f));
            }
            else
            {
                if(mouse) { yaw+=Input.GetAxis("Mouse X")*2; pitch=Mathf.Clamp(pitch-Input.GetAxis("Mouse Y")*2,-75,75); }
                Vector3 flatForward=Quaternion.Euler(0,yaw,0)*Vector3.forward;
                Vector3 flatRight=Quaternion.Euler(0,yaw,0)*Vector3.right;
                Vector3 motion=flatForward*vertical+flatRight*horizontal;
                motion+=Vector3.up*((up?1:0)-(down?1:0));
                Viewer.transform.position+=motion*dt*(Input.GetKey(KeyCode.LeftShift)?2:1);
                Vector3 p=Viewer.transform.position;
                Viewer.transform.position=new Vector3(Mathf.Clamp(p.x,-2.5f,2.5f),Mathf.Clamp(p.y,.35f,2.6f),Mathf.Clamp(p.z,-2.5f,2.5f));
            }
            Viewer.transform.rotation=Quaternion.Euler(pitch,yaw,0);
            if(Session.Scanning && (Session.Frames==null || !Session.Frames.Replaying) && Time.realtimeSinceStartup>=nextCapture)
            { nextCapture=Time.realtimeSinceStartup+1/CaptureRate; CaptureNow(); }
        }

        public int CaptureNow()
        {
            Session.BeginObservation(new Pose(Viewer.transform.position,Viewer.transform.rotation));
            bool photo=Session.Frames!=null && Session.Frames.ReserveFrame();
            var samples=photo?new CaptureSample[Width*Height]:null;
            int count=0;
            for(int y=0;y<Height;y++) for(int x=0;x<Width;x++)
            {
                Ray ray=Viewer.ViewportPointToRay(new Vector3((x+.5f)/Width,(y+.5f)/Height,0));
                if(!Physics.Raycast(ray,out var hit,7,1<<8,QueryTriggerInteraction.Ignore)) continue;
                var renderer=hit.collider.GetComponent<Renderer>();
                Color c=renderer!=null && renderer.sharedMaterial.HasProperty("_Color") ? renderer.sharedMaterial.color : Color.white;
                if(renderer!=null && renderer.sharedMaterial.HasProperty("_MainTex") && renderer.sharedMaterial.mainTexture is Texture2D texture)
                    c=texture.GetPixelBilinear(hit.textureCoord.x,hit.textureCoord.y);
                float radius=Mathf.Clamp(hit.distance*Mathf.Tan(Viewer.fieldOfView*.5f*Mathf.Deg2Rad)/Height,.012f,.065f);
                Session.Map.Integrate(hit.point,hit.normal,c,radius);
                if(photo) samples[y*Width+x]=new CaptureSample {
                    position=new Vector4(hit.point.x,hit.point.y,hit.point.z,1),
                    normalRadius=new Vector4(hit.normal.x,hit.normal.y,hit.normal.z,radius),color=c };
                count++;
            }
            if(photo)
            {
                float fy=.5f/Mathf.Tan(Viewer.fieldOfView*.5f*Mathf.Deg2Rad);
                Texture2D image=CapturePhoto();
                Session.Frames.Accept(new RgbdFrame {samples=samples,image=image,info=new RgbdFrameInfo {
                    source="SIMULATED ROOM / NOT A REAL SCAN",rgbTimestampUtc=System.DateTime.UtcNow.ToString("O"),
                    timing="Synthetic RGB rendering and raycast grid from the same camera pose",
                    width=Width,height=Height,rgbWidth=image.width,rgbHeight=image.height,depthWidth=Width,depthHeight=Height,
                    cameraPosition=Viewer.transform.position,cameraRotation=Viewer.transform.rotation,
                    captureSeconds=Time.realtimeSinceStartupAsDouble,rgbProjection=new Vector4(.5f,.5f,fy/Viewer.aspect,fy) } });
            }
            Session.CapturedFrames++; return count;
        }

        Texture2D CapturePhoto()
        {
            int width=640,height=Mathf.RoundToInt(width/Viewer.aspect);
            var rt=RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            var go=new GameObject("Synthetic photo camera");var camera=go.AddComponent<Camera>();
            camera.CopyFrom(Viewer);camera.enabled=false;camera.cullingMask=1<<8;camera.targetTexture=rt;camera.aspect=Viewer.aspect;
            camera.transform.SetPositionAndRotation(Viewer.transform.position,Viewer.transform.rotation);
            bool wasTruth=truth;var previous=RenderTexture.active;
            var image=new Texture2D(width,height,TextureFormat.RGBA32,false);
            try
            {
                SetGroundTruth(true);camera.Render();RenderTexture.active=rt;
                image.ReadPixels(new Rect(0,0,width,height),0,0);image.Apply(false);return image;
            }
            catch { Destroy(image);throw; }
            finally { SetGroundTruth(wasTruth);RenderTexture.active=previous;RenderTexture.ReleaseTemporary(rt);Destroy(go); }
        }

        public void ToggleGroundTruth() { SetGroundTruth(!truth); }
        public void SetView(Vector3 position,Vector3 angles)
        {
            AutoTour=false; yaw=angles.y; pitch=angles.x;
            Viewer.transform.SetPositionAndRotation(position,Quaternion.Euler(angles));
        }
        void SetGroundTruth(bool visible)
        {
            truth=visible;
            if(Geometry!=null) foreach(var r in Geometry.GetComponentsInChildren<Renderer>()) r.enabled=visible;
        }

        public static Transform CreateRoom()
        {
            var root=new GameObject("Synthetic room (not camera data)");
            Color wall=new Color(.56f,.69f,.78f), floor=new Color(.25f,.35f,.42f);
            Add(root.transform,"Floor",new Vector3(0,-.08f,0),new Vector3(6,.16f,6),floor);
            Add(root.transform,"Back wall",new Vector3(0,1.5f,3),new Vector3(6,3,.12f),wall);
            Add(root.transform,"Left wall",new Vector3(-3,1.5f,0),new Vector3(.12f,3,6),new Color(.42f,.57f,.67f));
            Add(root.transform,"Right wall",new Vector3(3,1.5f,0),new Vector3(.12f,3,6),new Color(.35f,.55f,.57f));
            Add(root.transform,"Front wall",new Vector3(0,1.5f,-3),new Vector3(6,3,.12f),wall);
            Add(root.transform,"Desk top",new Vector3(-.8f,.85f,1.3f),new Vector3(1.8f,.12f,.85f),new Color(.75f,.46f,.25f));
            foreach(float x in new[]{-1.52f,-.08f}) foreach(float z in new[]{1.02f,1.58f})
                Add(root.transform,"Desk leg",new Vector3(x,.4f,z),new Vector3(.09f,.8f,.09f),new Color(.25f,.28f,.32f));
            Add(root.transform,"Chair seat",new Vector3(.9f,.5f,.6f),new Vector3(.65f,.12f,.65f),new Color(.93f,.49f,.24f));
            Add(root.transform,"Chair back",new Vector3(.9f,.95f,.9f),new Vector3(.65f,.85f,.1f),new Color(.93f,.49f,.24f));
            foreach(float x in new[]{.65f,1.15f}) foreach(float z in new[]{.35f,.85f})
                Add(root.transform,"Chair leg",new Vector3(x,.23f,z),new Vector3(.07f,.46f,.07f),new Color(.35f,.38f,.44f));
            Add(root.transform,"Blue box",new Vector3(-1.2f,1.15f,1.3f),new Vector3(.4f,.48f,.4f),new Color(.21f,.55f,.96f));
            Add(root.transform,"Mint sphere",new Vector3(-.4f,1.18f,1.25f),new Vector3(.48f,.48f,.48f),new Color(.34f,.95f,.73f),PrimitiveType.Sphere);
            Add(root.transform,"Shelf",new Vector3(2.4f,.9f,-1.2f),new Vector3(.7f,1.8f,1.1f),new Color(.53f,.36f,.26f));
            for(int x=0;x<5;x++) for(int y=0;y<3;y++)
                Add(root.transform,"Wall tile",new Vector3(-1.2f+x*.6f,1.5f+y*.38f,2.92f),new Vector3(.4f,.24f,.035f),
                    (x+y)%2==0?new Color(.94f,.65f,.33f):new Color(.23f,.66f,.62f));
            Physics.SyncTransforms(); return root.transform;
        }

        static void Add(Transform root,string name,Vector3 p,Vector3 scale,Color color,PrimitiveType type=PrimitiveType.Cube)
        {
            var o=GameObject.CreatePrimitive(type); o.name=name; o.layer=8;
            o.transform.SetParent(root,false); o.transform.position=p; o.transform.localScale=scale;
            var template=Resources.Load<Material>("SourceColor");
            var material=template!=null ? new Material(template) : new Material(Shader.Find("Unlit/Color")); material.color=color;
            o.GetComponent<Renderer>().sharedMaterial=material;
            if(name=="Back wall" || name=="Desk top" || name=="Floor")
            {
                var image=new Texture2D(128,128,TextureFormat.RGBA32,false);image.wrapMode=TextureWrapMode.Repeat;
                var pixels=new Color[128*128];
                for(int y=0;y<128;y++) for(int x=0;x<128;x++)
                {
                    float checker=((x/16+y/16)%2==0)?1:.65f;
                    if(x%16==0 || y%16==0) checker=.25f;
                    pixels[y*128+x]=new Color(color.r*checker,color.g*checker,color.b*checker,1);
                }
                image.SetPixels(pixels);image.Apply();
                material.shader=Resources.Load<Shader>("TexturedSurface");material.mainTexture=image;
                Object.Destroy(o.GetComponent<Collider>());
                o.AddComponent<MeshCollider>().sharedMesh=o.GetComponent<MeshFilter>().sharedMesh;
            }
        }
    }
}
