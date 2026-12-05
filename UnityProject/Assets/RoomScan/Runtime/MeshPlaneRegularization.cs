using System.Collections.Generic;
using UnityEngine;

namespace RoomScan
{
    internal static class MeshPlaneRegularization
    {
        public static void Apply(ObjectMeshData mesh,bool[] protectedVertices,float step)
        {
            var vertices=mesh.Vertices;
            var indices=mesh.Indices;
            if(vertices.Length<48) return;
            var neighbours=new List<int>[vertices.Length];
            var normals=new Vector3[vertices.Length];
            var faces=new Vector3[indices.Length/3];
            for(int i=0;i<indices.Length;i+=3)
            {
                int a=indices[i],b=indices[i+1],c=indices[i+2];
                Vector3 cross=Vector3.Cross(vertices[b]-vertices[a],vertices[c]-vertices[a]);
                float area=cross.magnitude;
                faces[i/3]=area>1e-8f?cross/area:Vector3.zero;
                Add(a,b,c);Add(b,c,a);Add(c,a,b);

                void Add(int index,int first,int second)
                {
                    normals[index]+=cross;
                    var links=neighbours[index]??=new List<int>(8);
                    links.Add(first);links.Add(second);
                }
            }
            for(int i=0;i<normals.Length;i++) normals[i]=normals[i].normalized;

            var proposed=(Vector3[])vertices.Clone();
            var visited=new bool[vertices.Length];
            var patch=new List<int>();
            float minSpan=Mathf.Max(.044f,step*8);
            bool changed=false;
            for(int seed=0;seed<vertices.Length;seed++)
            {
                if(visited[seed]||protectedVertices[seed]||normals[seed]==Vector3.zero) continue;
                Vector3 axis=normals[seed],origin=vertices[seed];
                patch.Clear();
                patch.Add(seed);
                visited[seed]=true;
                for(int cursor=0;cursor<patch.Count;cursor++)
                    foreach(int next in neighbours[patch[cursor]])
                    {
                        if(visited[next]||protectedVertices[next]||
                            Vector3.Dot(normals[next],axis)<.87f||
                            Mathf.Abs(Vector3.Dot(vertices[next]-origin,axis))>step*1.6f) continue;
                        visited[next]=true;
                        patch.Add(next);
                    }

                if(patch.Count<32||!FitPlane(vertices,normals,patch,axis,minSpan,step,out Vector3 centre,out Vector3 normal)) continue;
                foreach(int index in patch)
                {
                    // Taper to zero at real creases and open boundaries.
                    bool touchesBoundary=false;
                    foreach(int linked in neighbours[index])
                        if(protectedVertices[linked]) { touchesBoundary=true;break; }
                    float distance=Vector3.Dot(vertices[index]-centre,normal);
                    float correction=Mathf.Clamp(distance,-step,step)*(touchesBoundary?.25f:.90f);
                    proposed[index]=vertices[index]-normal*correction;
                }
                changed=true;
            }
            if(changed) MeshBoundaryRepair.ApplyPositions(vertices,proposed,indices,faces);
        }

        static bool FitPlane(Vector3[] vertices,Vector3[] normals,List<int> patch,Vector3 axis,float minSpan,float step,
            out Vector3 centre,out Vector3 normal)
        {
            centre=Vector3.zero;
            normal=axis;
            foreach(int index in patch) centre+=vertices[index];
            centre/=patch.Count;
            Vector3 u=Vector3.Cross(axis,Mathf.Abs(axis.y)>.8f?Vector3.right:Vector3.up).normalized;
            Vector3 v=Vector3.Cross(axis,u);
            float uu=0,vv=0,uv=0,uh=0,vh=0;
            Vector2 min=Vector2.zero,max=Vector2.zero;
            foreach(int index in patch)
            {
                Vector3 delta=vertices[index]-centre;
                float x=Vector3.Dot(delta,u),y=Vector3.Dot(delta,v),h=Vector3.Dot(delta,axis);
                uu+=x*x;vv+=y*y;uv+=x*y;uh+=x*h;vh+=y*h;
                min=Vector2.Min(min,new Vector2(x,y));max=Vector2.Max(max,new Vector2(x,y));
            }
            float determinant=uu*vv-uv*uv;
            if(max.x-min.x<minSpan||max.y-min.y<minSpan||determinant<1e-9f) return false;
            normal=(axis-u*((uh*vv-vh*uv)/determinant)-v*((vh*uu-uh*uv)/determinant)).normalized;
            int aligned=0;
            float residual=0;
            foreach(int index in patch)
            {
                if(Vector3.Dot(normals[index],normal)>.97f) aligned++;
                float distance=Vector3.Dot(vertices[index]-centre,normal);
                residual+=distance*distance;
            }
            return aligned*5>=patch.Count*4&&residual/patch.Count<=step*step*.42f;
        }
    }
}
