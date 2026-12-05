using System;
using System.Collections.Generic;
using UnityEngine;

namespace RoomScan
{
    internal static class MeshSurfaceDetail
    {
        public static void ReduceSpikes(ObjectMeshData mesh,bool[] boundary,float step)
        {
            var vertices=mesh.Vertices;
            var indices=mesh.Indices;
            var links=new List<int>[vertices.Length];
            for(int i=0;i<indices.Length;i+=3)
            {
                int a=indices[i],b=indices[i+1],c=indices[i+2];
                Connect(a,b);Connect(a,c);Connect(b,a);Connect(b,c);Connect(c,a);Connect(c,b);
            }

            var normals=new Vector3[vertices.Length];
            var faces=new Vector3[indices.Length/3];
            var proposed=(Vector3[])vertices.Clone();
            var offsets=new List<float>(16);
            float lowest=float.PositiveInfinity;
            foreach(Vector3 vertex in vertices) lowest=Mathf.Min(lowest,vertex.y);
            for(int pass=0;pass<2;pass++)
            {
                Array.Clear(normals,0,normals.Length);
                for(int i=0;i<indices.Length;i+=3)
                {
                    int a=indices[i],b=indices[i+1],c=indices[i+2];
                    Vector3 cross=Vector3.Cross(vertices[b]-vertices[a],vertices[c]-vertices[a]);
                    float area=cross.magnitude;
                    faces[i/3]=area>1e-8f?cross/area:Vector3.zero;
                    normals[a]+=cross;normals[b]+=cross;normals[c]+=cross;
                }
                for(int i=0;i<normals.Length;i++) normals[i]=normals[i].normalized;
                Array.Copy(vertices,proposed,vertices.Length);
                for(int i=0;i<vertices.Length;i++)
                {
                    var ring=links[i];
                    if(boundary[i]||vertices[i].y<=lowest+step||ring==null||ring.Count<4) continue;
                    Vector3 axis=Vector3.zero;
                    foreach(int neighbour in ring) axis+=normals[neighbour];
                    if(axis.sqrMagnitude<ring.Count*ring.Count*.62f) continue;
                    axis.Normalize();
                    if(Vector3.Dot(axis,normals[i])<.80f) continue;

                    offsets.Clear();
                    foreach(int neighbour in ring)
                    {
                        if(Vector3.Dot(axis,normals[neighbour])<.77f) continue;
                        Vector3 delta=vertices[neighbour]-vertices[i];
                        if(delta.sqrMagnitude<=step*step*16) offsets.Add(Vector3.Dot(delta,axis));
                    }
                    if(offsets.Count<4||offsets.Count*4<ring.Count*3) continue;
                    offsets.Sort();
                    float spread=offsets[offsets.Count*3/4]-offsets[offsets.Count/4];
                    float middle=(offsets[offsets.Count/2]+offsets[(offsets.Count-1)/2])*.5f;
                    // Preserve coherent curvature and real creases. Only move a local height outlier.
                    if(spread>step*.7f||Mathf.Abs(middle)<=Mathf.Max(step*.22f,spread*1.5f)) continue;
                    proposed[i]+=axis*Mathf.Clamp(middle*.72f,-step*.65f,step*.65f);
                }
                if(!MeshBoundaryRepair.ApplyPositions(vertices,proposed,indices,faces)) break;
            }

            void Connect(int vertex,int neighbour)
            {
                var ring=links[vertex]??=new List<int>(8);
                if(!ring.Contains(neighbour)) ring.Add(neighbour);
            }
        }
    }
}
