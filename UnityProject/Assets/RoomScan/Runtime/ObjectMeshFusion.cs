using System.Collections.Generic;
using System.Collections;
using UnityEngine;

namespace RoomScan
{
    public sealed class ObjectDepthView
    {
        public Matrix4x4 Projection;
        public int Width,Height,Valid,SideSamples,TopSamples,Azimuth=-1;
        public float CoverageScore;
        public float[] Depth,SceneDepth,Confidence;
        public Bounds ObservedBounds;
        public Color32[] Colors;
        public ObjectColorFrame ColorFrame;
        internal Vector3 Camera;
        internal TemporalDepthFusion.Sample[] NearbyDepth;
        BitArray horizontal;

        internal ObjectDepthView WithDepth(float[] depth)
        {
            var refined=(ObjectDepthView)MemberwiseClone();
            refined.Depth=depth;
            refined.NearbyDepth=null;
            return refined;
        }

        public static ObjectDepthView Capture(CaptureSample[] samples,int width,int height,Matrix4x4 projection,
            Vector3 origin,float halfWidth,float cropHeight,Vector3? camera=null,ScanSupportPlane support=default)
        {
            var view=new ObjectDepthView {
                Projection=projection*Matrix4x4.Translate(origin),Width=width,Height=height,
                Depth=new float[width*height],SceneDepth=new float[width*height],
                Confidence=new float[width*height],Colors=new Color32[width*height],
                horizontal=new BitArray(width*height)
            };
            view.Camera=(camera??origin)-origin;
            var regionQuality=new float[TabletopGeometry.RegionCount];
            Vector4 depthRow=view.Projection.GetRow(3);
            Vector3 min=Vector3.one*float.PositiveInfinity,max=Vector3.one*float.NegativeInfinity;
            for(int i=0;i<view.Depth.Length;i++)
            {
                var sample=samples[i];
                if(Mathf.Abs(sample.position.w)<.5f) continue;
                Vector3 point=(Vector3)sample.position-origin;
                float depth=depthRow.DotPoint(point);
                if(!float.IsFinite(depth)||depth<=0) continue;
                view.SceneDepth[i]=depth;
                if(sample.position.w<.5f||
                    !TabletopGeometry.IncludesObjectPoint(point,halfWidth,cropHeight,sample.normalRadius,support)) continue;
                var c=sample.color;
                view.Depth[i]=depth;
                view.horizontal[i]=Mathf.Abs(sample.normalRadius.y)>.70f;
                view.Colors[i]=new Color(c.x,c.y,c.z,c.w);
                Vector3 toCamera=view.Camera-point;
                float facing=camera.HasValue?Mathf.Abs(Vector3.Dot((Vector3)sample.normalRadius,toCamera.normalized)):1;
                view.Confidence[i]=ObjectMeshFusion.ObservationWeight(depth,facing,sample.position.w);
                if(sample.position.w>=.9f&&facing>=.35f&&Mathf.Abs(sample.normalRadius.y)<.78f)
                    view.SideSamples++;
                if(sample.position.w>=.9f&&facing>=.35f&&sample.normalRadius.y>.55f)
                    view.TopSamples++;
                int region=TabletopGeometry.SampleRegion(point,halfWidth,cropHeight);
                regionQuality[region]+=view.Confidence[i];
                min=Vector3.Min(min,point);max=Vector3.Max(max,point);
                view.Valid++;
            }
            foreach(float quality in regionQuality)
                view.CoverageScore+=Mathf.Min(quality,8)/8;
            if(view.Valid>0) view.ObservedBounds=new Bounds((min+max)*.5f,max-min);
            return view;
        }

        internal ObjectDepthView WithoutSupport(ScanSupportPlane support,float cropHeight)
        {
            if(support.Inliers==0||horizontal==null) return this;
            var rays=new TemporalDepthFusion.DepthRays(Projection);
            if(!rays.Valid) return this;
            float[] cleaned=null;
            for(int i=0;i<Depth.Length;i++)
            {
                if(Depth[i]<=0) continue;
                var uv=new Vector2((i%Width+.5f)/Width,(i/Width+.5f)/Height);
                if(!support.Excludes(rays.Unproject(uv,Depth[i]),horizontal[i],cropHeight)) continue;
                cleaned??=(float[])Depth.Clone();
                cleaned[i]=0;
            }
            return cleaned==null?this:WithDepth(cleaned);
        }
    }

    public sealed class ObjectMeshData
    {
        public const int MaxVertices=150000,MaxIndices=900000;
        public Vector3[] Vertices;
        public Color32[] Colors;
        public int[] Indices;
        public ObjectColorTexture Texture;
    }

    public static class ObjectMeshFusion
    {
        // Perspective reprojection stores positive camera-space depth in clip W.
        internal static float DotPoint(this Vector4 row,Vector3 point)
            =>row.x*point.x+row.y*point.y+row.z*point.z+row.w;

        public static float ObservationWeight(float depth,float facing,float quality)
        {
            float range=.55f/Mathf.Max(.55f,depth);
            return (.15f+.85f*facing*facing)*range*range*(quality>=.9f?1:.50f);
        }

        public static ObjectMeshData Build(IReadOnlyList<ObjectDepthView> views,Bounds bounds,
            ScanSupportPlane support=default,float cropHeight=.30f,bool allowSingleView=false)
        {
            int minimumViews=allowSingleView?1:2;
            if(views.Count<minimumViews) return null;
            var stable=new ObjectDepthView[views.Count];
            for(int i=0;i<stable.Length;i++) stable[i]=TemporalDepthFusion.Refine(views[i]).WithoutSupport(support,cropHeight);
            var cleanup=new ObjectScanCleanup(stable);
            var checkedViews=cleanup.FilterViews(ref bounds,true);
            if(checkedViews.Count<minimumViews) return null;
            Vector3 size=bounds.size;
            float step=Mathf.Max(.0045f,Mathf.Max(size.x,Mathf.Max(size.y,size.z))/88);
            // A coarser retry keeps complex scans within the headset's mesh upload budget.
            ObjectMeshData mesh=new Volume(bounds,step).Build(checkedViews,out bool overBudget);
            if(overBudget)
            {
                step*=1.6f;
                mesh=new Volume(bounds,step).Build(checkedViews,out _);
            }
            if(mesh==null) return null;
            mesh=RemoveFragments(mesh);
            MeshBoundaryRepair.Complete(mesh,step,cleanup.AllowsHoleRepair,refinePlanes:true);
            return mesh;
        }

        public static ObjectMeshData RemoveFragments(ObjectMeshData mesh)
        {
            int count=mesh.Vertices.Length;
            int[] parent=new int[count];
            for(int i=0;i<count;i++) parent[i]=i;
            int Root(int i)
            {
                while(parent[i]!=i) { parent[i]=parent[parent[i]];i=parent[i]; }
                return i;
            }
            for(int i=0;i<mesh.Indices.Length;i+=3)
            {
                int anchor=Root(mesh.Indices[i]);
                parent[Root(mesh.Indices[i+1])]=anchor;
                parent[Root(mesh.Indices[i+2])]=anchor;
            }

            float[] area=new float[count];
            int[] faceCount=new int[count];
            int largest=0;
            for(int i=0;i<mesh.Indices.Length;i+=3)
            {
                int root=Root(mesh.Indices[i]);
                Vector3 a=mesh.Vertices[mesh.Indices[i]],b=mesh.Vertices[mesh.Indices[i+1]],c=mesh.Vertices[mesh.Indices[i+2]];
                area[root]+=Vector3.Cross(b-a,c-a).magnitude;
                faceCount[root]++;
                if(area[root]>area[largest]) largest=root;
            }

            // Keep the main surface and substantial detached pieces, such as separate observed legs.
            bool Keep(int root)=>root==largest||(faceCount[root]>=32&&area[root]>=area[largest]*.025f);
            var indices=new List<int>(mesh.Indices.Length);
            for(int i=0;i<mesh.Indices.Length;i+=3)
            {
                if(!Keep(Root(mesh.Indices[i]))) continue;
                indices.Add(mesh.Indices[i]);indices.Add(mesh.Indices[i+1]);indices.Add(mesh.Indices[i+2]);
            }
            if(indices.Count==mesh.Indices.Length) return mesh;

            var vertices=new List<Vector3>();var colors=new List<Color32>();
            for(int i=0;i<count;i++) parent[i]=-1;
            for(int i=0;i<indices.Count;i++)
            {
                int old=indices[i];
                if(parent[old]<0)
                {
                    parent[old]=vertices.Count;
                    vertices.Add(mesh.Vertices[old]);colors.Add(mesh.Colors[old]);
                }
                indices[i]=parent[old];
            }
            return new ObjectMeshData {Vertices=vertices.ToArray(),Colors=colors.ToArray(),Indices=indices.ToArray()};
        }

        sealed class Volume
        {
            readonly float step,band;
            readonly int width,height,depth,slice;
            readonly Vector3 min;
            readonly float[] distance,weights;
            readonly ushort[] freeSectors;
            readonly ushort[] surfaceSectors;
            const int VertexBudget=65000,IndexBudget=390000;
            // The RGB channels accumulate color. W tracks only observations that include usable color.
            readonly Vector4[] colors;
            readonly List<Vector3> vertices=new List<Vector3>();
            readonly List<Color32> vertexColors=new List<Color32>();
            readonly List<int> indices=new List<int>();
            readonly Dictionary<ulong,int> edges=new Dictionary<ulong,int>();
            readonly int[] corners=new int[8],inside=new int[4],outside=new int[4];
            // Use a consistent cube diagonal so neighboring cells share polygon edges.
            static readonly int[,] Tetrahedra={{0,1,3,7},{0,3,2,7},{0,2,6,7},{0,6,4,7},{0,4,5,7},{0,5,1,7}};

            public Volume(Bounds bounds,float step)
            {
                this.step=step;
                band=step*2.5f;
                min=bounds.min-Vector3.one*band;
                min.y=Mathf.Max(0,min.y);
                Vector3 size=bounds.max+Vector3.one*band-min;
                width=Mathf.CeilToInt(size.x/step)+1;height=Mathf.CeilToInt(size.y/step)+1;depth=Mathf.CeilToInt(size.z/step)+1;
                slice=width*height;
                distance=new float[slice*depth];weights=new float[distance.Length];colors=new Vector4[distance.Length];
                freeSectors=new ushort[distance.Length];surfaceSectors=new ushort[distance.Length];
            }

            public ObjectMeshData Build(IReadOnlyList<ObjectDepthView> views,out bool overBudget)
            {
                overBudget=false;
                var azimuthCounts=new int[TabletopGeometry.ViewSectors];
                foreach(var view in views)
                    if(view.Azimuth>=0) azimuthCounts[view.Azimuth]++;
                foreach(var view in views)
                    Integrate(view,view.Azimuth<0?1:1f/azimuthCounts[view.Azimuth]);
                for(int i=0;i<distance.Length;i++)
                {
                    if(weights[i]>0) distance[i]/=weights[i];
                    if(colors[i].w>0) colors[i]/=colors[i].w;
                    // Require independent views before carving away a competing surface layer.
                    if(weights[i]>0&&distance[i]<0&&!ObjectScanCleanup.HasSeparatedDirections(surfaceSectors[i])&&
                        ObjectScanCleanup.HasSeparatedDirections(freeSectors[i]))
                    {
                        distance[i]=.38f;
                        colors[i]=Vector4.zero;
                    }
                }
                SmoothObservedField();
                for(int z=0;z<depth-1;z++)
                for(int y=0;y<height-1;y++)
                for(int x=0;x<width-1;x++)
                {
                    int index=z*slice+y*width+x;
                    for(int i=0;i<8;i++) corners[i]=index+(i&1)+((i>>1)&1)*width+((i>>2)&1)*slice;
                    // Skip unobserved cells and cells away from the zero crossing.
                    int observed=0,negative=0;
                    foreach(int c in corners)
                        if(weights[c]>0) { observed++;if(distance[c]<0) negative++; }
                    if(observed<4||negative==0||negative==observed) continue;
                    for(int i=0;i<6;i++) Extract(i);
                    if(vertices.Count>VertexBudget||indices.Count>IndexBudget)
                    { overBudget=true;return null; }
                }
                if(indices.Count<12) return null;
                return new ObjectMeshData {Vertices=vertices.ToArray(),Colors=vertexColors.ToArray(),Indices=indices.ToArray()};
            }

            void SmoothObservedField()
            {
                // Regularize the surface in observed space without propagating into a missing side.
                var smooth=new float[distance.Length];
                for(int z=1;z<depth-1;z++)
                for(int y=1;y<height-1;y++)
                for(int x=1;x<width-1;x++)
                {
                    int i=z*slice+y*width+x;
                    if(weights[i]<=0||Mathf.Abs(distance[i])>.8f) continue;
                    float sum=0;
                    int n=0;
                    Add(i-1);Add(i+1);Add(i-width);Add(i+width);Add(i-slice);Add(i+slice);
                    if(n>=4) smooth[i]=Mathf.Clamp((sum/n-distance[i])*.58f,-.30f,.30f);
                    void Add(int k)
                    {
                        if(weights[k]<=0||Mathf.Abs(distance[k]-distance[i])>.75f) return;
                        sum+=distance[k];n++;
                    }
                }
                for(int i=0;i<distance.Length;i++) distance[i]+=smooth[i];
            }

            void Integrate(ObjectDepthView view,float viewWeight)
            {
                Vector4 rowX=view.Projection.GetRow(0),rowY=view.Projection.GetRow(1),rowW=view.Projection.GetRow(3);
                float scale=((Vector3)rowW).magnitude;
                if(scale<1e-6f) return;
                float clipBand=band*scale;
                float clearance=Mathf.Max(.013f,step*2.2f)*scale;
                var clearDepth=new float[view.Depth.Length];
                var sceneDepth=view.SceneDepth??view.Depth;
                if(view.Azimuth>=0)
                    for(int iy=1;iy<view.Height-1;iy++)
                    for(int ix=1;ix<view.Width-1;ix++)
                    {
                        int p=iy*view.Width+ix;
                        if(sceneDepth[p]>0) clearDepth[p]=ObjectScanCleanup.ClearDepthAt(sceneDepth,p,view.Width);
                    }
                for(int z=0;z<depth;z++)
                for(int y=0;y<height;y++)
                {
                    Vector3 row=min+new Vector3(0,y*step,z*step);
                    float px=rowX.DotPoint(row),py=rowY.DotPoint(row),pw=rowW.DotPoint(row);
                    int index=z*slice+y*width;
                    for(int x=0;x<width;x++,index++,px+=rowX.x*step,py+=rowY.x*step,pw+=rowW.x*step)
                    {
                        if(pw<=0) continue;
                        float u=px/pw*.5f+.5f,v=py/pw*.5f+.5f;
                        if(u<0||u>=1||v<0||v>=1) continue;
                        int imageX=(int)(u*view.Width),imageY=(int)(v*view.Height);
                        int pixel=imageY*view.Width+imageX;
                        float measured=view.Depth[pixel];
                        if(clearDepth[pixel]>pw+clearance)
                            freeSectors[index]|=(ushort)(1<<view.Azimuth);
                        if(measured<=0||Mathf.Abs(measured-pw)>clipBand*1.5f) continue;
                        float delta=InterpolateDepth(view,u,v,measured)-pw;
                        if(Mathf.Abs(delta)>clipBand) continue;
                        float confidence=view.Confidence[pixel]*viewWeight;
                        if(Mathf.Abs(delta)<=clipBand*.45f&&view.Confidence[pixel]>0)
                            surfaceSectors[index]|=view.Azimuth>=0?(ushort)(1<<view.Azimuth):(ushort)1;
                        distance[index]+=delta/clipBand*confidence;
                        weights[index]+=confidence;
                        var c=view.Colors[pixel];
                        if(c.a>0)
                            colors[index]+=new Vector4(c.r/255f,c.g/255f,c.b/255f,1)*(confidence*confidence*c.a/255f);
                    }
                }
            }

            static float InterpolateDepth(ObjectDepthView view,float u,float v,float nearest)
            {
                float x=u*view.Width-.5f,y=v*view.Height-.5f;
                int left=Mathf.FloorToInt(x),bottom=Mathf.FloorToInt(y);
                if(left<0||bottom<0||left>=view.Width-1||bottom>=view.Height-1) return nearest;
                int i=bottom*view.Width+left;
                float a=view.Depth[i],b=view.Depth[i+1],c=view.Depth[i+view.Width],d=view.Depth[i+view.Width+1];
                float low=Mathf.Min(Mathf.Min(a,b),Mathf.Min(c,d));
                float high=Mathf.Max(Mathf.Max(a,b),Mathf.Max(c,d));
                if(low<=0||high-low>Mathf.Max(.012f,nearest*.014f)) return nearest;
                float tx=x-left,ty=y-bottom;
                return Mathf.LerpUnclamped(Mathf.LerpUnclamped(a,b,tx),Mathf.LerpUnclamped(c,d,tx),ty);
            }

            void Extract(int tetrahedron)
            {
                int ni=0,no=0;
                bool measured=false;
                for(int i=0;i<4;i++)
                {
                    int c=corners[Tetrahedra[tetrahedron,i]];
                    if(weights[c]==0) return;
                    measured|=surfaceSectors[c]>0;
                    if(distance[c]<0) inside[ni++]=c;
                    else outside[no++]=c;
                }
                if(ni==0||no==0||!measured) return;
                Vector3 front=Position(outside[0])-Position(inside[0]);
                if(ni==1)
                    Triangle(Vertex(inside[0],outside[0]),Vertex(inside[0],outside[1]),Vertex(inside[0],outside[2]),front);
                else if(no==1)
                    Triangle(Vertex(inside[0],outside[0]),Vertex(inside[1],outside[0]),Vertex(inside[2],outside[0]),front);
                else
                {
                    int a=Vertex(inside[0],outside[0]),b=Vertex(inside[0],outside[1]);
                    int c=Vertex(inside[1],outside[1]),d=Vertex(inside[1],outside[0]);
                    Triangle(a,b,c,front);Triangle(a,c,d,front);
                }
            }

            Vector3 Position(int i)
                =>min+new Vector3(i%width,(i%slice)/width,i/slice)*step;

            int Vertex(int a,int b)
            {
                // A zero exactly at a grid corner belongs to every edge meeting at that corner.
                ulong key=distance[b]==0?((ulong)(uint)b<<32)|(uint)b:
                    ((ulong)(uint)Mathf.Min(a,b)<<32)|(uint)Mathf.Max(a,b);
                if(edges.TryGetValue(key,out int existing)) return existing;
                float t=distance[a]/(distance[a]-distance[b]);
                var ca=colors[a];var cb=colors[b];
                var c=ca.w==0?cb:cb.w==0?ca:Vector4.LerpUnclamped(ca,cb,t);
                if(c.w==0) c=new Vector4(.48f,.50f,.52f,1);
                int index=vertices.Count;
                edges.Add(key,index);
                vertices.Add(Vector3.LerpUnclamped(Position(a),Position(b),t));
                vertexColors.Add(new Color(c.x,c.y,c.z,1));
                return index;
            }

            void Triangle(int a,int b,int c,Vector3 front)
            {
                if(a==b||a==c||b==c) return;
                Vector3 n=Vector3.Cross(vertices[b]-vertices[a],vertices[c]-vertices[a]);
                if(n.sqrMagnitude<1e-16f) return;
                if(Vector3.Dot(n,front)<0) { int swap=b;b=c;c=swap; }
                indices.Add(a);indices.Add(b);indices.Add(c);
            }
        }
    }
}
