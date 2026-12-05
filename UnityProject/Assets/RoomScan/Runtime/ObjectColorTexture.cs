using System;
using System.Collections.Generic;
using UnityEngine;

namespace RoomScan
{
    public sealed class ObjectColorFrame
    {
        public const int MaxSide=512;
        public Matrix4x4 Projection;
        public Vector4 Intrinsics;
        public Vector3 Camera;
        public Rect Crop;
        public int Width,Height;
        public bool FlipY;
        public float SharpnessWeight { get; private set; }=1;
        public volatile Color32[] Pixels;

        public static ObjectColorFrame Create(Matrix4x4 worldToCamera,Vector3 camera,Vector4 intrinsics,bool flipY,
            Vector3 origin,float halfWidth,float height,int imageWidth,int imageHeight,float turnSpeed=0)
        {
            // Approximate motion blur from headset rotation between passthrough frames.
            const float halfWeightSpeed=25;
            float motion=turnSpeed/halfWeightSpeed;
            var frame=new ObjectColorFrame {
                Projection=worldToCamera*Matrix4x4.Translate(origin),Camera=camera-origin,
                Intrinsics=intrinsics,FlipY=flipY,SharpnessWeight=1/(1+motion*motion)
            };
            Vector2 min=Vector2.one,max=Vector2.zero;
            for(int i=0;i<8;i++)
            {
                var p=new Vector3((i&1)==0?-halfWidth:halfWidth,(i&2)==0?0:height,(i&4)==0?-halfWidth:halfWidth);
                if(!frame.Project(p,out var uv))
                {
                    min=Vector2.zero;max=Vector2.one;
                    break;
                }
                min=Vector2.Min(min,uv);max=Vector2.Max(max,uv);
            }
            min=new Vector2(Mathf.Clamp01(min.x-.025f),Mathf.Clamp01(min.y-.025f));
            max=new Vector2(Mathf.Clamp01(max.x+.025f),Mathf.Clamp01(max.y+.025f));
            float w=(max.x-min.x)*imageWidth,h=(max.y-min.y)*imageHeight;
            if(w<8||h<8) return null;
            float downscale=Mathf.Min(1,MaxSide/Mathf.Max(w,h));
            frame.Crop=new Rect(min,max-min);
            frame.Width=Mathf.Clamp(Mathf.CeilToInt(w*downscale),8,MaxSide);
            frame.Height=Mathf.Clamp(Mathf.CeilToInt(h*downscale),8,MaxSide);
            return frame;
        }

        bool Project(Vector3 point,out Vector2 uv)
        {
            Vector3 camera=Projection.MultiplyPoint3x4(point);
            uv=default;
            if(camera.z<=.05f) return false;
            uv=new Vector2(Intrinsics.x+camera.x/camera.z*Intrinsics.z,Intrinsics.y+camera.y/camera.z*Intrinsics.w);
            if(FlipY) uv.y=1-uv.y;
            return true;
        }

        public bool TryUv(Vector3 point,out Vector2 uv)
        {
            if(!Project(point,out uv)||!Crop.Contains(uv)) return false;
            uv=(uv-Crop.position)/Crop.size;
            return true;
        }
    }

    public sealed class ObjectColorTexture
    {
        public const int MaxDimension=2100;
        public int Width,Height;
        public Color32[] Pixels;
        public Vector2[] Uv;
        public int BlendedTexels { get; private set; }

        public static ObjectMeshData Apply(ObjectMeshData mesh,IReadOnlyList<ObjectDepthView> views)
        {
            var photos=new List<ObjectDepthView>();
            var pixels=new List<Color32[]>();
            foreach(var view in views)
            {
                var image=view.ColorFrame?.Pixels;
                if(image==null||photos.Count>=TabletopGeometry.ViewSectors) continue;
                photos.Add(view);pixels.Add(image);
            }
            if(photos.Count==0) return mesh;
            const int pitch=ObjectColorFrame.MaxSide+2;
            int columns=Math.Min(4,photos.Count);
            var texture=new ObjectColorTexture {
                Width=columns*pitch,Height=(photos.Count+columns-1)/columns*pitch
            };
            var origins=new Vector2[photos.Count];
            for(int i=0;i<origins.Length;i++) origins[i]=new Vector2(i%columns*pitch+1,i/columns*pitch+1);

            var vertices=new List<Vector3>(mesh.Vertices.Length);
            var colors=new List<Color32>(mesh.Vertices.Length);
            var uv=new List<Vector2>(mesh.Vertices.Length);
            var indices=new int[mesh.Indices.Length];
            var lookup=new Dictionary<(int vertex,int photo),int>();
            var blend=new PhotoBlend(photos,pixels,mesh,texture,origins);
            var candidates=new (int index,float score)[3];
            int textured=0;
            for(int i=0;i<indices.Length;i+=3)
            {
                int a=mesh.Indices[i],b=mesh.Indices[i+1],c=mesh.Indices[i+2];
                Vector3 pa=mesh.Vertices[a],pb=mesh.Vertices[b],pc=mesh.Vertices[c];
                Vector3 cross=Vector3.Cross(pb-pa,pc-pa);
                float area=cross.magnitude;
                Vector3 normal=area>1e-8f?cross/area:Vector3.zero;
                Vector3 centre=(pa+pb+pc)/3;
                for(int k=0;k<candidates.Length;k++) candidates[k]=(-1,0);
                for(int j=0;j<photos.Count;j++)
                {
                    var photo=photos[j].ColorFrame;
                    Vector3 toward=photo.Camera-centre;
                    float facing=Vector3.Dot(normal,toward.normalized);
                    float quality=facing*facing*photo.SharpnessWeight/Mathf.Max(.09f,toward.sqrMagnitude);
                    if(facing<.3f||quality<=candidates[2].score||!SeesSurface(photos[j],centre)||
                        !photo.TryUv(pa,out _)||!photo.TryUv(pb,out _)||!photo.TryUv(pc,out _)) continue;
                    for(int k=0;k<candidates.Length;k++)
                    {
                        if(quality<=candidates[k].score) continue;
                        for(int l=candidates.Length-1;l>k;l--) candidates[l]=candidates[l-1];
                        candidates[k]=(j,quality);
                        break;
                    }
                }
                int best=candidates[0].index;
                Vector2 ua=default,ub=default,uc=default;
                if(best>=0)
                {
                    textured++;
                    var frame=photos[best].ColorFrame;
                    frame.TryUv(pa,out ua);frame.TryUv(pb,out ub);frame.TryUv(pc,out uc);
                    if(candidates[1].index>=0)
                        blend.Bake(pa,pb,pc,ua,ub,uc,candidates);
                }
                indices[i]=Add(a,best,ua);
                indices[i+1]=Add(b,best,ub);
                indices[i+2]=Add(c,best,uc);
                if(vertices.Count>ObjectMeshData.MaxVertices) return mesh;
            }
            if(textured==0) return mesh;
            texture.Uv=uv.ToArray();
            texture.Pixels=blend.Atlas;
            for(int i=0;i<photos.Count;i++)
            {
                var photo=photos[i].ColorFrame;
                int x=(int)origins[i].x,y=(int)origins[i].y;
                for(int row=-1;row<=photo.Height;row++)
                {
                    int source=Mathf.Clamp(row,0,photo.Height-1)*photo.Width;
                    int target=(y+row)*texture.Width+x;
                    for(int col=0;col<photo.Width;col++)
                        if(texture.Pixels[target+col].a==0) texture.Pixels[target+col]=pixels[i][source+col];
                    texture.Pixels[target-1]=texture.Pixels[target];
                    texture.Pixels[target+photo.Width]=texture.Pixels[target+photo.Width-1];
                }
            }
            return new ObjectMeshData {
                Vertices=vertices.ToArray(),Colors=colors.ToArray(),Indices=indices,Texture=texture
            };

            int Add(int vertex,int photo,Vector2 projected)
            {
                if(lookup.TryGetValue((vertex,photo),out int index)) return index;
                index=vertices.Count;
                lookup.Add((vertex,photo),index);
                vertices.Add(mesh.Vertices[vertex]);
                colors.Add(mesh.Colors[vertex]);
                if(photo<0) uv.Add(-Vector2.one);
                else
                {
                    var frame=photos[photo].ColorFrame;
                    Vector2 pixel=origins[photo]+new Vector2(projected.x*frame.Width,projected.y*frame.Height);
                    uv.Add(new Vector2(pixel.x/texture.Width,pixel.y/texture.Height));
                }
                return index;
            }
        }

        sealed class PhotoBlend
        {
            const int AlignmentSamples=112;
            readonly List<ObjectDepthView> photos;
            readonly List<Color32[]> pixels;
            readonly ObjectMeshData mesh;
            readonly ObjectColorTexture texture;
            readonly Vector2[] origins;
            readonly float[][] distances;
            readonly Dictionary<int,(Vector2 offset,Vector3 tint)> alignment=new Dictionary<int,(Vector2,Vector3)>();
            int remaining;
            public readonly Color32[] Atlas;

            public PhotoBlend(List<ObjectDepthView> photos,List<Color32[]> pixels,ObjectMeshData mesh,
                ObjectColorTexture texture,Vector2[] origins)
            {
                this.photos=photos;this.pixels=pixels;this.mesh=mesh;this.texture=texture;this.origins=origins;
                distances=new float[photos.Count][];
                int area=texture.Width*texture.Height;
                Atlas=new Color32[area];
                // Bound the work even if a noisy scan contains many overlapping triangles.
                remaining=area*3;
            }

            public void Bake(Vector3 a,Vector3 b,Vector3 c,Vector2 ua,Vector2 ub,Vector2 uc,
                (int index,float score)[] candidates)
            {
                if(remaining<=0) return;
                int primary=candidates[0].index;
                var frame=photos[primary].ColorFrame;
                var dimensions=new Vector2(frame.Width,frame.Height);
                Vector2 pa=ua*dimensions,pb=ub*dimensions,pc=uc*dimensions;
                Vector2 ab=pb-pa,ac=pc-pa;
                float determinant=Cross(ab,ac);
                if(Mathf.Abs(determinant)<1e-5f) return;
                float za=frame.Projection.MultiplyPoint3x4(a).z,zb=frame.Projection.MultiplyPoint3x4(b).z,
                    zc=frame.Projection.MultiplyPoint3x4(c).z;
                int left=Mathf.Max(0,Mathf.FloorToInt(Mathf.Min(pa.x,Mathf.Min(pb.x,pc.x))));
                int right=Mathf.Min(frame.Width-1,Mathf.CeilToInt(Mathf.Max(pa.x,Mathf.Max(pb.x,pc.x))));
                int bottom=Mathf.Max(0,Mathf.FloorToInt(Mathf.Min(pa.y,Mathf.Min(pb.y,pc.y))));
                int top=Mathf.Min(frame.Height-1,Mathf.CeilToInt(Mathf.Max(pa.y,Mathf.Max(pb.y,pc.y))));
                var distance=distances[primary]??=new float[frame.Width*frame.Height];
                int tileX=(int)origins[primary].x,tileY=(int)origins[primary].y;
                for(int y=bottom;y<=top;y++)
                for(int x=left;x<=right;x++)
                {
                    if(--remaining<0) return;
                    Vector2 offset=new Vector2(x+.5f,y+.5f)-pa;
                    float wb=Cross(offset,ac)/determinant,wc=Cross(ab,offset)/determinant,wa=1-wb-wc;
                    if(wa<0||wb<0||wc<0) continue;
                    // Undo perspective before comparing this texel with other cameras.
                    wa/=za;wb/=zb;wc/=zc;
                    float z=1/(wa+wb+wc);
                    int i=x+y*frame.Width;
                    if(distance[i]>0&&distance[i]<=z) continue;
                    Vector3 point=(wa*a+wb*b+wc*c)*z;
                    if(!SeesSurface(photos[primary],point)) continue;
                    Vector3 first=Rgb(pixels[primary][i]);
                    Vector3 sum=first;
                    float total=1;
                    for(int k=1;k<candidates.Length;k++)
                    {
                        int other=candidates[k].index;
                        if(other<0||!Project(other,point,out Vector2 sample)) continue;
                        var correction=Align(primary,other);
                        var second=Sample(other,sample+correction.offset)+correction.tint;
                        float difference=(first-second).sqrMagnitude;
                        float agreement=1-Mathf.InverseLerp(.008f,.065f,difference);
                        float weight=.65f*(candidates[k].score/candidates[0].score)*agreement;
                        sum+=second*weight;total+=weight;
                    }
                    distance[i]=z;
                    int texel=(x+tileX)+(y+tileY)*texture.Width;
                    if(total>1.02f)
                    {
                        if(Atlas[texel].a==0) texture.BlendedTexels++;
                        Vector3 mixed=sum/total;
                        Atlas[texel]=new Color(mixed.x,mixed.y,mixed.z,1);
                    }
                    else if(Atlas[texel].a>0)
                    {
                        Atlas[texel]=default;
                        texture.BlendedTexels--;
                    }
                }
            }

            (Vector2 offset,Vector3 tint) Align(int primary,int other)
            {
                int key=primary*photos.Count+other;
                if(alignment.TryGetValue(key,out var cached)) return cached;
                var pairs=new List<(Vector2 pixel,Vector3 color)>();
                int stride=Math.Max(1,mesh.Vertices.Length/(AlignmentSamples*5));
                for(int i=0;i<mesh.Vertices.Length&&pairs.Count<AlignmentSamples;i+=stride)
                {
                    Vector3 point=mesh.Vertices[i];
                    if(!Project(primary,point,out var first)||!Project(other,point,out var second)) continue;
                    pairs.Add((second,Sample(primary,first)));
                }
                Vector2 best=Vector2.zero;
                Vector3 tint=Vector3.zero;
                if(pairs.Count>=16)
                {
                    float initial=Score(Vector2.zero,out tint),bestError=initial;
                    for(int y=-2;y<=2;y++)
                    for(int x=-2;x<=2;x++)
                    {
                        Vector2 shift=new Vector2(x,y);
                        float error=Score(shift,out var bias);
                        if(error>=bestError||error>=initial*.88f) continue;
                        best=shift;bestError=error;tint=bias;
                    }
                }
                alignment.Add(key,(best,tint));
                return (best,tint);

                float Score(Vector2 shift,out Vector3 bias)
                {
                    Vector3 sum=Vector3.zero;
                    float squares=0;
                    foreach(var pair in pairs)
                    {
                        Vector3 delta=pair.color-Sample(other,pair.pixel+shift);
                        sum+=delta;squares+=delta.sqrMagnitude;
                    }
                    bias=sum/pairs.Count;
                    bias=new Vector3(Mathf.Clamp(bias.x,-.13f,.13f),Mathf.Clamp(bias.y,-.13f,.13f),Mathf.Clamp(bias.z,-.13f,.13f));
                    return squares/pairs.Count-2*Vector3.Dot(bias,sum/pairs.Count)+bias.sqrMagnitude;
                }
            }

            bool Project(int photo,Vector3 point,out Vector2 pixel)
            {
                var frame=photos[photo].ColorFrame;
                pixel=default;
                if(!frame.TryUv(point,out var uv)||!SeesSurface(photos[photo],point)) return false;
                pixel=new Vector2(uv.x*frame.Width-.5f,uv.y*frame.Height-.5f);
                return pixel.x>=2&&pixel.y>=2&&pixel.x<frame.Width-3&&pixel.y<frame.Height-3;
            }

            Vector3 Sample(int photo,Vector2 position)
            {
                var frame=photos[photo].ColorFrame;
                int x=(int)position.x,y=(int)position.y;
                int i=x+y*frame.Width;
                float u=position.x-x,v=position.y-y;
                var colors=pixels[photo];
                Vector3 a=Vector3.LerpUnclamped(Rgb(colors[i]),Rgb(colors[i+1]),u);
                Vector3 b=Vector3.LerpUnclamped(Rgb(colors[i+frame.Width]),Rgb(colors[i+frame.Width+1]),u);
                return Vector3.LerpUnclamped(a,b,v);
            }

            static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
            static Vector3 Rgb(Color32 c)=>new Vector3(c.r,c.g,c.b)/255;
        }

        static bool SeesSurface(ObjectDepthView view,Vector3 point)
        {
            Vector4 clip=view.Projection*new Vector4(point.x,point.y,point.z,1);
            if(clip.w<=0) return false;
            float u=(clip.x/clip.w*.5f+.5f)*view.Width;
            float v=(clip.y/clip.w*.5f+.5f)*view.Height;
            if(u<1||u>=view.Width-1||v<1||v>=view.Height-1) return false;
            int i=(int)u+(int)v*view.Width;
            float near=Mathf.Min(view.Depth[i],Mathf.Min(view.Depth[i-1],view.Depth[i+1]));
            near=Mathf.Min(near,Mathf.Min(view.Depth[i-view.Width],view.Depth[i+view.Width]));
            float far=Mathf.Max(view.Depth[i],Mathf.Max(view.Depth[i-1],view.Depth[i+1]));
            far=Mathf.Max(far,Mathf.Max(view.Depth[i-view.Width],view.Depth[i+view.Width]));
            float slack=Mathf.Max(.013f,clip.w*.017f);
            return near>0&&far-near<slack*2&&Mathf.Abs(view.Depth[i]-clip.w)<slack;
        }
    }
}
