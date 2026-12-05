using System;
using System.Collections.Generic;
using UnityEngine;

namespace RoomScan
{
    public static class MeshBoundaryRepair
    {
        struct Edge
        {
            public int Start,End,Count;
        }

        public static int Complete(ObjectMeshData mesh,float step,Func<Vector3,bool> allowsPatch=null,bool refinePlanes=false)
        {
            var edges=new Dictionary<ulong,Edge>();
            var surfaceNormals=new Vector3[mesh.Vertices.Length];
            void Count(int a,int b)
            {
                ulong key=((ulong)(uint)Math.Min(a,b)<<32)|(uint)Math.Max(a,b);
                if(!edges.TryGetValue(key,out Edge edge)) edge=new Edge {Start=a,End=b};
                edge.Count++;
                edges[key]=edge;
            }
            for(int i=0;i<mesh.Indices.Length;i+=3)
            {
                int a=mesh.Indices[i],b=mesh.Indices[i+1],c=mesh.Indices[i+2];
                Count(a,b);Count(b,c);Count(c,a);
                Vector3 normal=Vector3.Cross(mesh.Vertices[b]-mesh.Vertices[a],mesh.Vertices[c]-mesh.Vertices[a]);
                surfaceNormals[a]+=normal;surfaceNormals[b]+=normal;surfaceNormals[c]+=normal;
            }

            int n=mesh.Vertices.Length;
            var next=new int[n];
            var incoming=new int[n];
            var boundary=new bool[n];
            for(int i=0;i<n;i++) next[i]=-1;
            foreach(Edge edge in edges.Values)
            {
                if(edge.Count==2) continue;
                boundary[edge.Start]=boundary[edge.End]=true;
                if(edge.Count!=1) continue;
                next[edge.Start]=next[edge.Start]==-1?edge.End:-2;
                incoming[edge.End]++;
            }
            if(refinePlanes) MeshSurfaceDetail.ReduceSpikes(mesh,boundary,step);
            SmoothInterior(mesh,boundary,step);
            if(refinePlanes) MeshPlaneRegularization.Apply(mesh,boundary,step);

            var visited=new bool[n];
            var loop=new List<int>();
            var added=new List<int>();
            float highest=0;
            foreach(Vector3 p in mesh.Vertices) highest=Mathf.Max(highest,p.y);
            for(int first=0;first<n;first++)
            {
                if(next[first]<0||visited[first]) continue;
                loop.Clear();
                int current=first;
                while(current>=0&&!visited[current]&&incoming[current]==1)
                {
                    visited[current]=true;loop.Add(current);
                    current=next[current];
                }
                if(current!=first||loop.Count<3||loop.Count>250) continue;
                int before=added.Count;
                Stitch(mesh.Vertices,surfaceNormals,loop,highest,step,allowsPatch!=null,added);
                if(mesh.Indices.Length+added.Count>ObjectMeshData.MaxIndices||
                    allowsPatch!=null&&!PatchFits(mesh.Vertices,added,before,allowsPatch))
                    added.RemoveRange(before,added.Count-before);
            }
            if(added.Count==0) return 0;
            int previous=mesh.Indices.Length;
            Array.Resize(ref mesh.Indices,previous+added.Count);
            added.CopyTo(mesh.Indices,previous);
            return added.Count/3;
        }

        static void SmoothInterior(ObjectMeshData mesh,bool[] boundary,float step)
        {
            var vertices=mesh.Vertices;
            var indices=mesh.Indices;
            var original=(Vector3[])vertices.Clone();
            var proposed=new Vector3[vertices.Length];
            var normals=new Vector3[vertices.Length];
            var firstNormals=new Vector3[vertices.Length];
            var faceNormals=new Vector3[indices.Length/3];
            var offsets=new float[vertices.Length];
            var weights=new float[vertices.Length];
            float lowest=float.PositiveInfinity;
            foreach(Vector3 point in original) lowest=Mathf.Min(lowest,point.y);
            for(int i=0;i<vertices.Length;i++)
                boundary[i]|=vertices[i].y<=lowest+step;

            float maxMove=step*.50f;
            for(int pass=0;pass<2;pass++)
            {
                Array.Clear(normals,0,normals.Length);
                Array.Clear(firstNormals,0,firstNormals.Length);
                Array.Clear(offsets,0,offsets.Length);
                Array.Clear(weights,0,weights.Length);

                for(int i=0;i<indices.Length;i+=3)
                {
                    int a=indices[i],b=indices[i+1],c=indices[i+2];
                    Vector3 cross=Vector3.Cross(vertices[b]-vertices[a],vertices[c]-vertices[a]);
                    float area=cross.magnitude;
                    Vector3 normal=area>1e-8f?cross/area:Vector3.zero;
                    faceNormals[i/3]=normal;
                    if(normal==Vector3.zero) continue;
                    Observe(a,normal);Observe(b,normal);Observe(c,normal);
                }
                for(int i=0;i<vertices.Length;i++) normals[i]=normals[i].normalized;
                for(int i=0;i<indices.Length;i+=3)
                {
                    Vector3 normal=faceNormals[i/3];
                    if(normal==Vector3.zero) continue;
                    int a=indices[i],b=indices[i+1],c=indices[i+2];
                    Vector3 centre=(vertices[a]+vertices[b]+vertices[c])/3;
                    Accumulate(a,normal,centre);Accumulate(b,normal,centre);Accumulate(c,normal,centre);
                }
                for(int i=0;i<vertices.Length;i++)
                {
                    proposed[i]=vertices[i];
                    if(weights[i]<=0) continue;
                    float move=Mathf.Clamp(.75f*offsets[i]/weights[i],-step*.32f,step*.32f);
                    Vector3 displacement=vertices[i]+normals[i]*move-original[i];
                    proposed[i]=original[i]+Vector3.ClampMagnitude(displacement,maxMove);
                }
                if(!ApplyPositions(vertices,proposed,indices,faceNormals)) break;
            }

            void Observe(int index,Vector3 normal)
            {
                if(boundary[index]) return;
                if(firstNormals[index]==Vector3.zero) firstNormals[index]=normal;
                if(Vector3.Dot(normal,firstNormals[index])<.65f) boundary[index]=true;
                normals[index]+=normal;
            }

            void Accumulate(int index,Vector3 faceNormal,Vector3 centre)
            {
                if(boundary[index]) return;
                Vector3 normal=normals[index];
                Vector3 delta=centre-vertices[index];
                float agreement=Mathf.InverseLerp(.8f,1,Vector3.Dot(normal,faceNormal));
                float weight=agreement*agreement/(1+delta.sqrMagnitude/(step*step));
                offsets[index]+=weight*Vector3.Dot(normal,delta);
                weights[index]+=weight;
            }

        }

        internal static bool ApplyPositions(Vector3[] vertices,Vector3[] proposed,int[] indices,Vector3[] faceNormals)
        {
            // Revert local moves that would invert skinny triangles. A rejected move can affect a neighbouring face.
            for(int attempt=0;attempt<3;attempt++)
            {
                bool intact=true;
                for(int i=0;i<indices.Length;i+=3)
                {
                    Vector3 normal=faceNormals[i/3];
                    if(normal==Vector3.zero) continue;
                    int a=indices[i],b=indices[i+1],c=indices[i+2];
                    if(Vector3.Dot(normal,Vector3.Cross(proposed[b]-proposed[a],proposed[c]-proposed[a]))>1e-10f) continue;
                    proposed[a]=vertices[a];proposed[b]=vertices[b];proposed[c]=vertices[c];
                    intact=false;
                }
                if(!intact) continue;
                Array.Copy(proposed,vertices,vertices.Length);
                return true;
            }
            return false;
        }

        static bool PatchFits(Vector3[] vertices,List<int> indices,int start,Func<Vector3,bool> allowsPatch)
        {
            for(int i=start;i<indices.Count;i+=3)
            {
                Vector3 a=vertices[indices[i]],b=vertices[indices[i+1]],c=vertices[indices[i+2]];
                if(!allowsPatch((a+b+c)/3)) return false;
                if((a-b).sqrMagnitude>.0004f&&!allowsPatch((a+b)*.5f)) return false;
                if((b-c).sqrMagnitude>.0004f&&!allowsPatch((b+c)*.5f)) return false;
                if((c-a).sqrMagnitude>.0004f&&!allowsPatch((c+a)*.5f)) return false;
            }
            return true;
        }

        static void Stitch(Vector3[] vertices,Vector3[] surfaceNormals,List<int> loop,float highest,float step,
            bool hasDepthEvidence,List<int> added)
        {
            Vector3 min=vertices[loop[0]],max=min,normal=Vector3.zero;
            Vector3 origin=min;
            for(int i=0;i<loop.Count;i++)
            {
                Vector3 p=vertices[loop[i]],q=vertices[loop[(i+1)%loop.Count]];
                min=Vector3.Min(min,p);max=Vector3.Max(max,p);
                normal+=Vector3.Cross(p-origin,q-origin);
            }
            Vector3 extent=max-min;
            if(normal.sqrMagnitude<1e-12f) return;
            normal.Normalize();
            // Complete an underside only where the observed rim is low, nearly horizontal and closed.
            bool underside=highest>.065f&&max.y<=.044f&&extent.y<=.026f&&Mathf.Abs(normal.y)>=.90f;
            float previousLimit=Mathf.Min(.036f,step*5);
            bool widerHole=!underside&&extent.magnitude>previousLimit;
            if(widerHole)
            {
                if(!hasDepthEvidence||extent.magnitude>Mathf.Min(.068f,step*12)) return;
                int aligned=0;
                foreach(int index in loop)
                {
                    Vector3 rim=surfaceNormals[index];
                    if(Vector3.Dot(-normal,rim)>.45f*rim.magnitude) aligned++;
                }
                if(aligned*4<loop.Count*3) return;
            }

            // A single noisy rim vertex should not set the reference height of the entire patch.
            Vector3 centre=Vector3.zero;
            foreach(int index in loop) centre+=vertices[index];
            centre/=loop.Count;
            Vector3 axis=Vector3.Cross(normal,Mathf.Abs(normal.y)>.8f?Vector3.right:Vector3.up).normalized;
            Vector3 second=Vector3.Cross(normal,axis);
            var flat=new Vector2[loop.Count];
            var remaining=new List<int>(loop.Count);
            for(int i=0;i<loop.Count;i++)
            {
                Vector3 offset=vertices[loop[i]]-centre;
                float tolerance=underside?.024f:widerHole?Mathf.Min(.014f,step*2.5f):.006f;
                if(Mathf.Abs(Vector3.Dot(normal,offset))>tolerance) return;
                flat[i]=new Vector2(Vector3.Dot(offset,axis),Vector3.Dot(offset,second));
                remaining.Add(i);
            }
            for(int i=0;i<flat.Length;i++)
            for(int j=i+2;j<flat.Length;j++)
            {
                if(i==0&&j==flat.Length-1) continue;
                Vector2 a=flat[i],b=flat[(i+1)%flat.Length],c=flat[j],d=flat[(j+1)%flat.Length];
                if(Cross(b-a,c-a)*Cross(b-a,d-a)<0&&Cross(d-c,a-c)*Cross(d-c,b-c)<0) return;
            }

            const float epsilon=1e-9f;
            int start=added.Count;
            while(remaining.Count>=3)
            {
                bool found=false;
                for(int i=0;i<remaining.Count;i++)
                {
                    int a=remaining[(i+remaining.Count-1)%remaining.Count],b=remaining[i],c=remaining[(i+1)%remaining.Count];
                    if(Cross(flat[b]-flat[a],flat[c]-flat[b])<=epsilon) continue;
                    bool occupied=false;
                    foreach(int other in remaining)
                    {
                        if(other==a||other==b||other==c) continue;
                        Vector2 p=flat[other];
                        if(Cross(flat[b]-flat[a],p-flat[a])>=-epsilon&&
                            Cross(flat[c]-flat[b],p-flat[b])>=-epsilon&&
                            Cross(flat[a]-flat[c],p-flat[c])>=-epsilon)
                        { occupied=true;break; }
                    }
                    if(occupied) continue;
                    // Reverse the old boundary winding so adjacent faces share opposite edges.
                    added.Add(loop[a]);added.Add(loop[c]);added.Add(loop[b]);
                    remaining.RemoveAt(i);found=true;break;
                }
                if(found) continue;
                added.RemoveRange(start,added.Count-start);
                return;
            }
        }

        static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
    }
}
