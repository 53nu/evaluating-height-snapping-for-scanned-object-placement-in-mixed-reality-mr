using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace RoomScan
{
    public static class TexturedDepthMesh
    {
        public static Mesh Build(RgbdFrame f,int stride,out int rejected)
        {
            RgbdFrame.Validate(f.info,f.samples);
            stride=Mathf.Max(1,stride);
            int w=f.info.width,h=f.info.height;
            var vertices=new List<Vector3>(); var uv=new List<Vector2>(); var indices=new List<int>();
            var remap=new Dictionary<int,int>();
            int rejectedCount=0;
            void AddTriangle(int a,int b,int c)
            {
                var p=f.samples[a];var q=f.samples[b];var r=f.samples[c];
                Vector3 pa=p.position,pb=q.position,pc=r.position;
                if(p.position.w<.5f || q.position.w<.5f || r.position.w<.5f) { rejectedCount++;return; }
                float za=f.CameraPoint(pa).z,zb=f.CameraPoint(pb).z,zc=f.CameraPoint(pc).z;
                float nearest=Mathf.Min(za,Mathf.Min(zb,zc));
                float jump=Mathf.Max(za,Mathf.Max(zb,zc))-nearest;
                float maxEdge=.06f+nearest*.10f;
                Vector3 cross=Vector3.Cross(pb-pa,pc-pa);
                Vector2 ua=f.Uv(pa),ub=f.Uv(pb),uc=f.Uv(pc);
                bool InImage(Vector2 p) => float.IsFinite(p.x)&&float.IsFinite(p.y)&&p.x>=0&&p.x<=1&&p.y>=0&&p.y<=1;
                if(nearest<.05f || jump>.045f+nearest*.035f ||
                    (pa-pb).sqrMagnitude>maxEdge*maxEdge || (pa-pc).sqrMagnitude>maxEdge*maxEdge || (pb-pc).sqrMagnitude>maxEdge*maxEdge ||
                    cross.sqrMagnitude<1e-12f || Vector3.Dot((Vector3)p.normalRadius,(Vector3)q.normalRadius)<.5f ||
                    Vector3.Dot((Vector3)p.normalRadius,(Vector3)r.normalRadius)<.5f || !InImage(ua)||!InImage(ub)||!InImage(uc))
                { rejectedCount++;return; }
                int Vertex(int input,Vector3 position,Vector2 tex)
                {
                    if(remap.TryGetValue(input,out int existing)) return existing;
                    int index=vertices.Count; remap.Add(input,index); vertices.Add(position);uv.Add(tex);return index;
                }
                int ia=Vertex(a,pa,ua),ib=Vertex(b,pb,ub),ic=Vertex(c,pc,uc);
                if(Vector3.Dot(cross,f.info.cameraPosition-(pa+pb+pc)/3)<0) { int temp=ib;ib=ic;ic=temp; }
                indices.Add(ia);indices.Add(ib);indices.Add(ic);
            }
            for(int y=0;y+stride<h;y+=stride) for(int x=0;x+stride<w;x+=stride)
            {
                int a=y*w+x,b=a+stride,c=a+w*stride,d=c+stride;
                // Choose the diagonal with the smaller depth change to reduce edge bridging.
                float ad=Mathf.Abs(f.CameraPoint(f.samples[a].position).z-f.CameraPoint(f.samples[d].position).z);
                float bc=Mathf.Abs(f.CameraPoint(f.samples[b].position).z-f.CameraPoint(f.samples[c].position).z);
                if(ad<bc) { AddTriangle(a,b,d);AddTriangle(a,d,c); }
                else { AddTriangle(a,b,c);AddTriangle(b,d,c); }
            }
            var mesh=new Mesh { name="RGB textured depth keyframe",indexFormat=IndexFormat.UInt32 };
            mesh.SetVertices(vertices);mesh.SetUVs(0,uv);mesh.SetTriangles(indices,0);mesh.RecalculateBounds();
            rejected=rejectedCount;return mesh;
        }
    }

}
