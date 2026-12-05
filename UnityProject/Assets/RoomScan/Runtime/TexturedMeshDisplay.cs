using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace RoomScan
{
    public sealed class TexturedMeshDisplay : MonoBehaviour
    {
        public int MaximumPatches=12,SampleStride=2;
        public int PatchCount=>patches.Count;
        public int TriangleCount { get; private set; }
        public int RejectedTriangles { get; private set; }
        public bool Visible=true;
        sealed class Patch { public RgbdFrame frame;public Mesh mesh;public Material material;public GameObject go; }
        readonly List<Patch> patches=new List<Patch>();
        public void SetVisible(bool value)
        {
            Visible=value;foreach(var p in patches) p.go.SetActive(value);
        }
        // Nearby views replace an entire patch. This is bounded keyframe accumulation, not a watertight fused atlas.
        public void Add(RgbdFrame frame)
        {
            Mesh mesh=null;Material material=null;GameObject go=null;
            try
            {
                mesh=TexturedDepthMesh.Build(frame,SampleStride,out int rejected);
                if(mesh.vertexCount==0) { Destroy(mesh);frame.ReleaseImage();return; }
                for(int i=patches.Count-1;i>=0;i--)
                    if(Vector3.Distance(patches[i].frame.info.cameraPosition,frame.info.cameraPosition)<.18f &&
                        Quaternion.Angle(patches[i].frame.info.cameraRotation,frame.info.cameraRotation)<12) Remove(i);
                while(patches.Count>=Mathf.Max(1,MaximumPatches)) Remove(0);
                material=new Material(Resources.Load<Shader>("TexturedSurface"));material.mainTexture=frame.image;
                go=new GameObject("Frozen RGB surface");go.transform.SetParent(transform,false);
                go.AddComponent<MeshFilter>().sharedMesh=mesh;
                var renderer=go.AddComponent<MeshRenderer>();renderer.sharedMaterial=material;
                renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
                go.SetActive(Visible);
                patches.Add(new Patch {frame=frame,mesh=mesh,material=material,go=go});
                RejectedTriangles+=rejected;UpdateCounts();
            }
            catch
            {
                if(mesh!=null) Destroy(mesh);if(material!=null) Destroy(material);if(go!=null) Destroy(go);
                frame.ReleaseImage();throw;
            }
        }
        void Remove(int index)
        {
            var p=patches[index];patches.RemoveAt(index);p.frame.ReleaseImage();
            p.go.SetActive(false);Destroy(p.mesh);Destroy(p.material);Destroy(p.go);
        }
        void UpdateCounts() { TriangleCount=0;foreach(var p in patches) TriangleCount+=(int)p.mesh.GetIndexCount(0)/3; }
        public void Clear() { while(patches.Count>0) Remove(patches.Count-1);TriangleCount=0;RejectedTriangles=0; }
        void OnDestroy() { Clear(); }
    }
}
