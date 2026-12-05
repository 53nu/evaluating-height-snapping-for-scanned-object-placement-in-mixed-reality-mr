using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace RoomScan
{
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class PointCloudDisplay : MonoBehaviour
    {
        Mesh mesh;
        Material material;
        readonly List<Vector3> vertices = new List<Vector3>();
        readonly List<Vector2> uv = new List<Vector2>();
        readonly List<Color32> colors = new List<Color32>();
        readonly List<int> triangles = new List<int>();
        public float RadiusMultiplier = .7f;
        public int DisplayMode=1; // 0 dots, 1 opaque surfels, 2 depth, 3 predicted disparity
        public Camera AnalysisCamera;
        public StereoFusionRule StereoRule;
        public Matrix4x4 MapToWorld=Matrix4x4.identity;
        public bool UseProcedural;
        public int MinimumObservations=1;
        public int MaximumVisiblePoints=80000;
        public int VisiblePoints { get; private set; }
        public bool ProceduralActive { get; private set; }
        ComputeBuffer pointBuffer;
        GpuPoint[] upload;
        Bounds drawBounds;
        [StructLayout(LayoutKind.Sequential)] struct GpuPoint { public Vector4 positionRadius,normal,color; }
        public void SetMode(int mode) { DisplayMode=mode; if(material!=null) material.SetInt("_DisplayMode",mode); }

        void LateUpdate()
        {
            if(material==null || AnalysisCamera==null) return;
            material.SetMatrix("_MapToWorld",MapToWorld);
            if(!ProceduralActive) transform.SetPositionAndRotation(MapToWorld.GetColumn(3),MapToWorld.rotation);
            material.SetMatrix("_AnalysisView",AnalysisCamera.worldToCameraMatrix);
            float fb=StereoGeometry.FocalPixels(72,1024,640)*.064f;
            if(StereoRule!=null) fb=StereoGeometry.FocalPixels(StereoRule.VerticalFov,1024,640)*StereoRule.Baseline;
            material.SetFloat("_FB",fb);
            if(ProceduralActive && VisiblePoints>0)
                Graphics.DrawMeshInstancedProcedural(mesh,0,material,ScanCoordinates.TransformBounds(drawBounds,MapToWorld),VisiblePoints,null,
                    ShadowCastingMode.Off,false,gameObject.layer,null,LightProbeUsage.Off);
        }

        void Awake()
        {
            ProceduralActive=UseProcedural && SystemInfo.supportsInstancing;
            mesh = new Mesh { name="Accumulated surface points", indexFormat=IndexFormat.UInt32 };
            mesh.MarkDynamic();
            GetComponent<MeshFilter>().sharedMesh = mesh;
            material = new Material(Resources.Load<Shader>(ProceduralActive?"SurfaceDotsProcedural":"SurfaceDots"));
            material.enableInstancing=ProceduralActive;
            if(ProceduralActive)
            {
                mesh.vertices=new[]{new Vector3(-1,-1),new Vector3(1,-1),new Vector3(1,1),new Vector3(-1,1)};
                mesh.uv=new[]{new Vector2(-1,-1),new Vector2(1,-1),new Vector2(1,1),new Vector2(-1,1)};
                mesh.triangles=new[]{0,1,2,0,2,3};
                GetComponent<MeshRenderer>().enabled=false;
            }
            material.SetInt("_DisplayMode",DisplayMode);
            GetComponent<MeshRenderer>().sharedMaterial = material;
            GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            GetComponent<MeshRenderer>().receiveShadows = false;
        }

        public void Rebuild(ScanMap map)
        {
            if(ProceduralActive) { UploadPoints(map); return; }
            vertices.Clear(); uv.Clear(); colors.Clear(); triangles.Clear();
            VisiblePoints=0;
            int stride=Mathf.Max(1,Mathf.CeilToInt(map.Points.Count/(float)Mathf.Max(1,MaximumVisiblePoints)));
            for(int i=0;i<map.Points.Count;i+=stride)
            {
                var p=map.Points[i];
                if(p.observations<MinimumObservations) continue;
                Vector3 n = p.normal;
                Vector3 a = Vector3.Cross(n, Mathf.Abs(n.y) < .9f ? Vector3.up : Vector3.right).normalized;
                Vector3 b = Vector3.Cross(n,a).normalized;
                float r = Radius(p);
                a *= r; b *= r;
                int k = vertices.Count;
                vertices.Add(p.position-a-b); vertices.Add(p.position+a-b);
                vertices.Add(p.position+a+b); vertices.Add(p.position-a+b);
                uv.Add(new Vector2(-1,-1)); uv.Add(new Vector2(1,-1));
                uv.Add(new Vector2(1,1)); uv.Add(new Vector2(-1,1));
                for (int j=0;j<4;j++) colors.Add(p.color);
                triangles.Add(k); triangles.Add(k+1); triangles.Add(k+2);
                triangles.Add(k); triangles.Add(k+2); triangles.Add(k+3);
                VisiblePoints++;
            }
            mesh.Clear(); mesh.SetVertices(vertices); mesh.SetUVs(0,uv); mesh.SetColors(colors);
            mesh.SetTriangles(triangles,0); mesh.RecalculateBounds();
        }

        float Radius(SurfacePoint p) => Mathf.Clamp(p.radius*RadiusMultiplier*(DisplayMode==0?.72f:1.05f),.0025f,.028f);

        void UploadPoints(ScanMap map)
        {
            int required=Mathf.NextPowerOfTwo(Mathf.Max(1024,Mathf.Min(map.Points.Count,Mathf.Max(1,MaximumVisiblePoints))));
            if(upload==null || upload.Length<required)
            {
                pointBuffer?.Dispose(); upload=new GpuPoint[required];
                pointBuffer=new ComputeBuffer(required,48); material.SetBuffer("_Surfels",pointBuffer);
            }
            VisiblePoints=0; Vector3 min=Vector3.one*float.PositiveInfinity,max=Vector3.one*float.NegativeInfinity;
            int stride=Mathf.Max(1,Mathf.CeilToInt(map.Points.Count/(float)Mathf.Max(1,MaximumVisiblePoints)));
            for(int i=0;i<map.Points.Count;i+=stride)
            {
                var p=map.Points[i];
                if(p.observations<MinimumObservations) continue;
                upload[VisiblePoints++]=new GpuPoint {
                    positionRadius=new Vector4(p.position.x,p.position.y,p.position.z,Radius(p)),
                    normal=new Vector4(p.normal.x,p.normal.y,p.normal.z,0),color=p.color };
                min=Vector3.Min(min,p.position); max=Vector3.Max(max,p.position);
            }
            if(VisiblePoints==0) return;
            pointBuffer.SetData(upload,0,0,VisiblePoints);
            drawBounds=new Bounds((min+max)*.5f,max-min+Vector3.one*.1f);
        }

        void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
            if (material != null) Destroy(material);
            pointBuffer?.Dispose();
        }
    }
}
