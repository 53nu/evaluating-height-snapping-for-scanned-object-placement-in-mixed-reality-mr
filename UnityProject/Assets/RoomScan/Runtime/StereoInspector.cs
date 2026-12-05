using UnityEngine;

namespace RoomScan
{
    public sealed class StereoInspector : MonoBehaviour
    {
        public ScanSession Session;
        public bool ShowPreview=true;
        public float ZeroPlane=2;
        public bool HasSelection { get; private set; }
        public Vector3 Selected { get; private set; }
        public float AxialDepth { get; private set; }
        public float PredictedPixels { get; private set; }
        public float NearPlanePixels { get; private set; }
        public Vector3 LeftViewport { get; private set; }
        public Vector3 RightViewport { get; private set; }
        public RenderTexture LeftImage { get; private set; }
        public RenderTexture RightImage { get; private set; }
        Camera left,right;
        GameObject marker;
        Vector3 selectedMapPoint;
        float nextRender;
        public const int ImageWidth=320, ImageHeight=200;

        bool Desktop=>Session.Mode==InputMode.Simulator || Application.isEditor;
        void Start()
        {
            marker=GameObject.CreatePrimitive(PrimitiveType.Sphere); marker.name="Selected reconstructed surface";
            marker.layer=10; Destroy(marker.GetComponent<Collider>());
            marker.transform.localScale=Vector3.one*.025f;
            var material=new Material(Resources.Load<Material>("SourceColor"));
            material.color=new Color(1,.35f,.65f); marker.GetComponent<Renderer>().sharedMaterial=material;
            marker.SetActive(false);
            if(!Desktop) return;
            LeftImage=new RenderTexture(ImageWidth,ImageHeight,24); RightImage=new RenderTexture(ImageWidth,ImageHeight,24);
            left=CreateCamera("Virtual left eye",LeftImage); right=CreateCamera("Virtual right eye",RightImage);
        }

        Camera CreateCamera(string name,RenderTexture target)
        {
            var go=new GameObject(name); go.transform.SetParent(transform,false);
            var camera=go.AddComponent<Camera>(); camera.enabled=false;
            camera.stereoTargetEye=StereoTargetEyeMask.None;
            camera.clearFlags=CameraClearFlags.SolidColor; camera.backgroundColor=new Color(.025f,.04f,.065f);
            camera.nearClipPlane=.05f; camera.farClipPlane=20;
            camera.cullingMask=~(1<<8); // Never render hidden source meshes as reconstructed data.
            camera.allowHDR=false; camera.allowMSAA=false; camera.targetTexture=target;
            return camera;
        }

        public void ClearSelection() { HasSelection=false; if(marker!=null) marker.SetActive(false); }

        public bool Pick(Ray ray)
        {
            float nearest=float.PositiveInfinity;
            Vector3 point=Vector3.zero;
            foreach(var p in Session.Map.Points)
            {
                Vector3 position=Session.MapToWorld.MultiplyPoint3x4(p.position);
                Vector3 normal=Session.MapToWorld.MultiplyVector(p.normal).normalized;
                float denominator=Vector3.Dot(ray.direction,normal);
                if(Mathf.Abs(denominator)<.0001f) continue;
                float t=Vector3.Dot(position-ray.origin,normal)/denominator;
                if(t<.05f || t>=nearest || t>8) continue;
                Vector3 hit=ray.origin+ray.direction*t;
                float radius=Mathf.Clamp(Mathf.Max(p.radius*1.65f,Session.Map.CellSize*.78f),.012f,.085f);
                if((hit-position).sqrMagnitude>radius*radius) continue;
                nearest=t; point=hit;
            }
            if(float.IsInfinity(nearest)) return false;
            Select(point); return true;
        }

        public void Select(Vector3 world)
        {
            Selected=world;selectedMapPoint=Session.MapToWorld.inverse.MultiplyPoint3x4(world); HasSelection=true;
            if(marker!=null) { marker.SetActive(true); marker.transform.position=world; }
        }

        public bool PointerOverPanel()
        {
            if(!ShowPreview || !Desktop) return false;
            Vector2 p=new Vector2(Input.mousePosition.x,Screen.height-Input.mousePosition.y);
            return PanelRect().Contains(p);
        }

        void Update()
        {
            if(!Desktop || Session.AutomatedPreview) return;
            if(Input.GetKeyDown(KeyCode.C)) ShowPreview=!ShowPreview;
            if(Input.GetKeyDown(KeyCode.F)) Pick(new Ray(Session.Viewer.transform.position,Session.Viewer.transform.forward));
            if(Input.GetMouseButtonDown(1) && !PointerOverPanel() && Input.mousePosition.x>420)
                Pick(Session.Viewer.ScreenPointToRay(Input.mousePosition));
        }

        void LateUpdate()
        {
            var viewer=Session.Viewer;
            if(viewer==null) return;
            if(HasSelection)
            {
                Selected=Session.MapToWorld.MultiplyPoint3x4(selectedMapPoint);
                if(marker!=null) marker.transform.position=Selected;
                AxialDepth=Vector3.Dot(viewer.transform.forward,Selected-viewer.transform.position);
                float f=StereoGeometry.FocalPixels(Session.StereoRule.VerticalFov,ImageWidth,ImageHeight);
                PredictedPixels=AxialDepth>.05f ? StereoGeometry.Disparity(AxialDepth,f,Session.StereoRule.Baseline,ZeroPlane) : float.NaN;
                NearPlanePixels=AxialDepth>.05f ? StereoGeometry.Disparity(AxialDepth,f,Session.StereoRule.Baseline) : float.NaN;
            }
            if(!Desktop || !ShowPreview || left==null || Time.realtimeSinceStartup<nextRender) return;
            RenderPair(); nextRender=Time.realtimeSinceStartup+.12f;
        }

        public void RenderPair()
        {
            if(left==null || right==null) return;
            var viewer=Session.Viewer.transform;
            float half=Session.StereoRule.Baseline*.5f;
            PositionEye(left,-half); PositionEye(right,half);
            left.Render(); right.Render();
            if(HasSelection)
            {
                LeftViewport=StereoGeometry.Project(left.worldToCameraMatrix,left.projectionMatrix,Selected);
                RightViewport=StereoGeometry.Project(right.worldToCameraMatrix,right.projectionMatrix,Selected);
            }
            void PositionEye(Camera eye,float offset)
            {
                eye.transform.SetPositionAndRotation(viewer.position+viewer.right*offset,viewer.rotation);
                eye.projectionMatrix=StereoGeometry.EyeProjection(Session.StereoRule.VerticalFov,
                    (float)ImageWidth/ImageHeight,.05f,20,offset,ZeroPlane);
            }
        }

        Rect PanelRect()
        {
            float w=Mathf.Min(Screen.width-450,710), h=w*.3125f+112;
            return new Rect(Screen.width-w-20,Screen.height-h-20,w,h);
        }

        void OnGUI()
        {
            if(!Desktop || !ShowPreview || LeftImage==null) return;
            GUI.matrix=Matrix4x4.identity;
            Rect panel=PanelRect();
            GUI.color=new Color(.035f,.055f,.085f,.98f); GUI.DrawTexture(panel,Texture2D.whiteTexture);
            GUI.color=new Color(.85f,.91f,1);
            var label=new GUIStyle(GUI.skin.label) { fontSize=12 };
            float iw=(panel.width-42)*.5f, ih=iw/ImageWidth*ImageHeight;
            GUI.Label(new Rect(panel.x+14,panel.y+8,panel.width-28,20),
                $"VIRTUAL STEREO  {Session.StereoRule.Baseline*1000:F0} mm / parallel off-axis / derived from reconstructed depth",label);
            Rect l=new Rect(panel.x+14,panel.y+34,iw,ih), r=new Rect(l.xMax+14,l.y,iw,ih);
            GUI.DrawTexture(l,LeftImage,ScaleMode.StretchToFill,false); GUI.DrawTexture(r,RightImage,ScaleMode.StretchToFill,false);
            GUI.Label(new Rect(l.x+7,l.y+4,70,20),"LEFT",label); GUI.Label(new Rect(r.x+7,r.y+4,70,20),"RIGHT",label);
            if(HasSelection)
            {
                Mark(l,LeftViewport); Mark(r,RightViewport);
            }
            float y=l.yMax+8;
            GUI.Label(new Rect(panel.x+14,y,panel.width-28,20),HasSelection ?
                $"Selected Z {AxialDepth:F2} m   |   d = {NearPlanePixels:F2} px (infinity zero)   |   on screen {PredictedPixels:+0.00;-0.00;0} px @ 320x200" :
                "Right-click a reconstructed surface, or F to select the centre. Pink marks show the same 3D point.",label);
            GUI.Label(new Rect(panel.x+14,y+23,230,20),$"Zero-parallax plane  {ZeroPlane:F1} m",label);
            ZeroPlane=GUI.HorizontalSlider(new Rect(panel.x+245,y+29,panel.width-265,20),ZeroPlane,.6f,6);
            GUI.Label(new Rect(panel.x+14,y+49,panel.width-28,20),"Predicted virtual-view disparity. Not measured RGB-camera disparity; headset eye settings are unchanged.",label);
            GUI.color=Color.white;
        }

        static void Mark(Rect rect,Vector3 p)
        {
            if(p.z<=0 || p.x<0 || p.x>1 || p.y<0 || p.y>1) return;
            float x=rect.x+p.x*rect.width, y=rect.y+(1-p.y)*rect.height;
            GUI.color=new Color(1,.3f,.65f);
            GUI.DrawTexture(new Rect(x-9,y-1,18,2),Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(x-1,y-9,2,18),Texture2D.whiteTexture);
            GUI.color=Color.white;
        }

        void OnDestroy()
        {
            if(marker!=null) { Destroy(marker.GetComponent<Renderer>().sharedMaterial); Destroy(marker); }
            if(LeftImage!=null) { LeftImage.Release(); Destroy(LeftImage); }
            if(RightImage!=null) { RightImage.Release(); Destroy(RightImage); }
        }
    }
}
