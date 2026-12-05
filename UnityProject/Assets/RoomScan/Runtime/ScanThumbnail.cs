using UnityEngine;

namespace RoomScan
{
    public static class ScanThumbnail
    {
        public const int Size=112;
        static readonly Quaternion Orientation=Quaternion.Euler(17,-29,0);

        // A small orthographic raster with a depth buffer runs on the inventory worker.
        public static Color32[] Build(SurfacePoint[] source,ObjectMeshData mesh=null)
        {
            var image=new Color32[Size*Size];
            var depth=new float[image.Length];
            System.Array.Fill(depth,float.PositiveInfinity);
            if(mesh!=null&&DrawMesh(mesh,image,depth)) return image;

            System.Array.Clear(image,0,image.Length);
            System.Array.Fill(depth,float.PositiveInfinity);
            var points=new Vector3[source.Length];
            for(int i=0;i<points.Length;i++) points[i]=source[i].position;
            float scale=Frame(points);
            for(int i=0;i<points.Length;i++)
            {
                Vector3 p=points[i];
                int x=Mathf.RoundToInt(p.x),y=Mathf.RoundToInt(p.y);
                int radius=Mathf.Clamp(Mathf.RoundToInt(source[i].radius*scale),1,4);
                Color color=source[i].color.gamma;color.a=1;
                for(int dy=-radius;dy<=radius;dy++)
                for(int dx=-radius;dx<=radius;dx++)
                {
                    int px=x+dx,py=y+dy;
                    if(dx*dx+dy*dy>radius*radius||px<0||px>=Size||py<0||py>=Size) continue;
                    int index=py*Size+px;
                    if(p.z>=depth[index]) continue;
                    depth[index]=p.z;image[index]=color;
                }
            }
            return image;
        }

        static float Frame(Vector3[] points)
        {
            Vector2 min=Vector2.one*float.PositiveInfinity,max=Vector2.one*float.NegativeInfinity;
            for(int i=0;i<points.Length;i++)
            {
                points[i]=Orientation*points[i];
                min=Vector2.Min(min,points[i]);max=Vector2.Max(max,points[i]);
            }
            Vector2 centre=(min+max)*.5f;
            float scale=(Size-16)/Mathf.Max(.015f,Mathf.Max(max.x-min.x,max.y-min.y));
            for(int i=0;i<points.Length;i++)
            {
                var point=points[i];
                points[i]=new Vector3((point.x-centre.x)*scale+(Size-1)*.5f,
                    (point.y-centre.y)*scale+(Size-1)*.5f,point.z*scale);
            }
            return scale;
        }

        static bool DrawMesh(ObjectMeshData mesh,Color32[] image,float[] depth)
        {
            if(mesh.Vertices.Length<3||mesh.Indices.Length<3) return false;
            var projected=(Vector3[])mesh.Vertices.Clone();
            Frame(projected);
            var texture=mesh.Texture;
            var light=new Vector3(-.35f,.55f,-.76f).normalized;
            int budget=1_500_000,painted=0;
            for(int i=0;i<mesh.Indices.Length;i+=3)
            {
                int first=mesh.Indices[i],second=mesh.Indices[i+1],third=mesh.Indices[i+2];
                Vector3 a=projected[first],b=projected[second],c=projected[third];
                Vector3 ab=b-a,ac=c-a;
                float determinant=Cross(ab,ac);
                if(Mathf.Abs(determinant)<.02f) continue;
                int left=Mathf.Max(0,Mathf.CeilToInt(Mathf.Min(a.x,Mathf.Min(b.x,c.x))));
                int right=Mathf.Min(Size-1,Mathf.FloorToInt(Mathf.Max(a.x,Mathf.Max(b.x,c.x))));
                int bottom=Mathf.Max(0,Mathf.CeilToInt(Mathf.Min(a.y,Mathf.Min(b.y,c.y))));
                int top=Mathf.Min(Size-1,Mathf.FloorToInt(Mathf.Max(a.y,Mathf.Max(b.y,c.y))));
                if(left>right||bottom>top) continue;
                budget-=(right-left+1)*(top-bottom+1);
                if(budget<0) return false;

                Vector3 normal=Vector3.Cross(ab,ac).normalized;
                if(normal.z>0) normal=-normal;
                float shade=.76f+.24f*Mathf.Clamp01(Vector3.Dot(normal,light));
                Color ca=((Color)mesh.Colors[first]).gamma,cb=((Color)mesh.Colors[second]).gamma,cc=((Color)mesh.Colors[third]).gamma;
                bool textured=texture!=null&&texture.Uv[first].x>=0&&texture.Uv[second].x>=0&&texture.Uv[third].x>=0;
                if(textured) shade=.91f+.09f*Mathf.Clamp01(Vector3.Dot(normal,light));
                for(int y=bottom;y<=top;y++)
                for(int x=left;x<=right;x++)
                {
                    var offset=new Vector2(x-a.x,y-a.y);
                    float wb=Cross(offset,ac)/determinant,wc=Cross(ab,offset)/determinant,wa=1-wb-wc;
                    if(wa<0||wb<0||wc<0) continue;
                    float z=wa*a.z+wb*b.z+wc*c.z;
                    int pixel=y*Size+x;
                    if(z>=depth[pixel]) continue;
                    if(float.IsPositiveInfinity(depth[pixel])) painted++;
                    depth[pixel]=z;
                    Color color;
                    if(textured)
                    {
                        Vector2 uv=wa*texture.Uv[first]+wb*texture.Uv[second]+wc*texture.Uv[third];
                        int u=Mathf.Clamp((int)(uv.x*texture.Width),0,texture.Width-1);
                        int v=Mathf.Clamp((int)(uv.y*texture.Height),0,texture.Height-1);
                        color=texture.Pixels[v*texture.Width+u];
                    }
                    else color=wa*ca+wb*cb+wc*cc;
                    image[pixel]=new Color(color.r*shade,color.g*shade,color.b*shade,1);
                }
            }
            return painted>=16;
        }

        static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
    }
}
