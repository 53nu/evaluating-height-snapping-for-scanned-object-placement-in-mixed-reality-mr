using System;
using System.IO;
using System.Globalization;
using System.IO.Compression;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace RoomScan
{
    public static class TabletopFiles
    {
        [Serializable] public sealed class ObjectScan
        {
            public string format="tabletop-object-v1",id;
            public bool rgb;
            public SurfacePoint[] points;
            public bool hasMesh;
            [NonSerialized] public ObjectMeshData mesh;
        }

        [Serializable] public sealed class Layout
        {
            public string format="tabletop-placement-v1",objectId,anchorUuid;
            public Vector3 localBottom;
            public Quaternion localRotation;
        }

        public sealed class CatalogItem
        {
            public string Id { get; }
            public DateTime SavedUtc { get; }
            public string Name { get; }
            public bool HasMesh { get; }

            public CatalogItem(string id,DateTime savedUtc,bool hasMesh,string name)
            {
                Id=id;SavedUtc=savedUtc;HasMesh=hasMesh;Name=name;
            }
        }

        public static CatalogItem[] ReadCatalog(string folder)
        {
            if(!Directory.Exists(folder)) return Array.Empty<CatalogItem>();
            var names=ReadNames(folder);
            return Directory.EnumerateFiles(folder,"*.json")
                .Select(path=>(path,id:Path.GetFileNameWithoutExtension(path)))
                .Where(file=>Guid.TryParseExact(file.id,"N",out _))
                .Select(file=>new CatalogItem(file.id,File.GetLastWriteTimeUtc(file.path),
                    File.Exists(Path.Combine(folder,file.id+".mesh.ply")),names.TryGetValue(file.id,out var name)?name:""))
                .OrderByDescending(item=>item.SavedUtc).ThenBy(item=>item.Id,StringComparer.Ordinal).ToArray();
        }

        static string NamesPath(string folder)=>Path.Combine(folder,".object-names");
        static readonly string[] Extensions={".ply",".mesh.ply",".mesh.rgb",".json"};

        static Dictionary<string,string> ReadNames(string folder)
        {
            var names=new Dictionary<string,string>(StringComparer.Ordinal);
            string path=NamesPath(folder);
            if(!File.Exists(path)) return names;
            foreach(string line in File.ReadLines(path))
            {
                int separator=line.IndexOf('\t');
                if(separator!=32) continue;
                string id=line.Substring(0,separator);
                if(Guid.TryParseExact(id,"N",out _)) names[id]=CleanName(line.Substring(separator+1));
            }
            return names;
        }

        public static string CleanName(string input)
        {
            string name=new string((input??"").Where(c=>!char.IsControl(c)&&c!='<'&&c!='>').ToArray()).Trim();
            int length=Math.Min(name.Length,24);
            if(length>0&&char.IsHighSurrogate(name[length-1])) length--;
            return name.Substring(0,length);
        }

        public static void RenameObjects(string folder,IReadOnlyList<string> ids,string input)
        {
            string name=CleanName(input);
            if(ids.Count==0||name.Length==0) throw new ArgumentException("이름을 입력하세요.");
            var names=ReadNames(folder);
            for(int i=0;i<ids.Count;i++)
            {
                string id=ids[i];
                string stem=ObjectStem(folder,id);
                if(!File.Exists(stem+".json")) throw new FileNotFoundException("저장본이 없습니다.");
                string suffix=ids.Count==1?"":$" {i+1:00}";
                string prefix=name;
                if(prefix.Length+suffix.Length>24)
                {
                    int length=24-suffix.Length;
                    if(char.IsHighSurrogate(prefix[length-1])) length--;
                    prefix=prefix.Substring(0,length);
                }
                names[id]=prefix+suffix;
            }
            WriteAtomic(NamesPath(folder),string.Join("\n",names.Select(pair=>pair.Key+"\t"+pair.Value)));
        }

        public static void TrashObject(string folder,string id)
        {
            string source=ObjectStem(folder,id);
            if(!File.Exists(source+".json")) throw new FileNotFoundException("저장본이 없습니다.");
            string trash=Path.Combine(folder,".Deleted",id);
            Directory.CreateDirectory(trash);
            string target=Path.Combine(trash,id);
            var moved=new List<string>();
            try
            {
                foreach(string ext in Extensions)
                {
                    if(ext!=".json"&&!File.Exists(source+ext)) continue;
                    File.Move(source+ext,target+ext);
                    moved.Add(ext);
                }
            }
            catch
            {
                for(int i=moved.Count-1;i>=0;i--) File.Move(target+moved[i],source+moved[i]);
                throw;
            }
        }

        static string ObjectStem(string folder,string id)
        {
            if(!Guid.TryParseExact(id,"N",out _)) throw new InvalidDataException("잘못된 물체 ID");
            return Path.Combine(folder,id);
        }

        public static void SaveObject(string folder,ObjectScan scan)
        {
            Directory.CreateDirectory(folder);
            string stem=Path.Combine(folder,scan.id);
            string partial=stem+".ply.part";
            string meshPath=stem+".mesh.ply";
            string meshPartial=meshPath+".part";
            string colorPath=stem+".mesh.rgb";
            string colorPartial=colorPath+".part";
            scan.hasMesh=scan.mesh!=null;
            bool pointsPublished=false,meshPublished=false,colorPublished=false,complete=false;
            try
            {
                ScanMap.WritePly(partial,scan.points);
                if(scan.hasMesh)
                {
                    WriteMesh(meshPartial,scan.mesh);
                    File.Move(meshPartial,meshPath);meshPublished=true;
                    if(scan.mesh.Texture!=null)
                    {
                        WriteTexture(colorPartial,scan.mesh.Texture);
                        File.Move(colorPartial,colorPath);
                        colorPublished=true;
                    }
                }
                File.Move(partial,stem+".ply");pointsPublished=true;
                WriteAtomic(stem+".json",JsonUtility.ToJson(scan));
                complete=true;
            }
            finally
            {
                if(File.Exists(partial)) File.Delete(partial);
                if(File.Exists(meshPartial)) File.Delete(meshPartial);
                if(File.Exists(colorPartial)) File.Delete(colorPartial);
                if(!complete&&pointsPublished) File.Delete(stem+".ply");
                if(!complete&&meshPublished) File.Delete(meshPath);
                if(!complete&&colorPublished) File.Delete(colorPath);
            }
        }

        public static ObjectScan LoadObject(string folder,string id,bool includeMesh=true)
        {
            string stem=ObjectStem(folder,id);
            var scan=JsonUtility.FromJson<ObjectScan>(File.ReadAllText(stem+".json"));
            if(scan==null||scan.format!="tabletop-object-v1"||scan.id!=id||scan.points==null||
                scan.points.Length==0||scan.points.Length>TabletopGeometry.ObjectCapacity)
                throw new InvalidDataException("물체 파일을 읽을 수 없습니다");
            foreach(var point in scan.points)
                if(!Finite(point.position)||!Finite(point.normal)||!float.IsFinite(point.radius)||point.radius<=0)
                    throw new InvalidDataException("잘못된 물체 좌표");
            if(includeMesh&&scan.hasMesh)
            {
                scan.mesh=ReadMesh(stem+".mesh.ply");
                string colorPath=stem+".mesh.rgb";
                if(File.Exists(colorPath)) scan.mesh.Texture=ReadTexture(colorPath,scan.mesh.Vertices.Length);
            }
            return scan;
        }

        const int TextureHeader=0x31424752;

        static void WriteTexture(string path,ObjectColorTexture texture)
        {
            using var stream=File.Open(path,FileMode.CreateNew);
            using var writer=new BinaryWriter(stream);
            writer.Write(TextureHeader);
            writer.Write(texture.Width);
            writer.Write(texture.Height);
            writer.Write(texture.Uv.Length);
            foreach(Vector2 uv in texture.Uv)
            {
                writer.Write(uv.x);
                writer.Write(uv.y);
            }
            using var compressed=new DeflateStream(stream,System.IO.Compression.CompressionLevel.Fastest,true);
            compressed.Write(MemoryMarshal.AsBytes(texture.Pixels.AsSpan()));
        }

        static ObjectColorTexture ReadTexture(string path,int vertexCount)
        {
            using var stream=File.OpenRead(path);
            using var reader=new BinaryReader(stream);
            if(reader.ReadInt32()!=TextureHeader) throw new InvalidDataException("잘못된 색상 텍스처");
            int width=reader.ReadInt32(),height=reader.ReadInt32();
            if(width<1||width>ObjectColorTexture.MaxDimension||height<1||height>ObjectColorTexture.MaxDimension||
                reader.ReadInt32()!=vertexCount) throw new InvalidDataException("잘못된 색상 텍스처 크기");
            var texture=new ObjectColorTexture {Width=width,Height=height,Uv=new Vector2[vertexCount],Pixels=new Color32[width*height]};
            for(int i=0;i<texture.Uv.Length;i++)
            {
                var uv=new Vector2(reader.ReadSingle(),reader.ReadSingle());
                if(uv!=-Vector2.one&&(!float.IsFinite(uv.x)||uv.x<0||uv.x>1||!float.IsFinite(uv.y)||uv.y<0||uv.y>1))
                    throw new InvalidDataException("잘못된 텍스처 좌표");
                texture.Uv[i]=uv;
            }
            using var compressed=new DeflateStream(stream,CompressionMode.Decompress,true);
            Span<byte> data=MemoryMarshal.AsBytes(texture.Pixels.AsSpan());
            while(data.Length>0)
            {
                int bytes=compressed.Read(data);
                if(bytes<=0) throw new EndOfStreamException("불완전한 색상 텍스처");
                data=data.Slice(bytes);
            }
            return texture;
        }

        static string MeshHeader(int vertices,int faces)
            =>FormattableString.Invariant($"ply\nformat binary_little_endian 1.0\nelement vertex {vertices}\n")+
              "property float x\nproperty float y\nproperty float z\nproperty uchar red\nproperty uchar green\nproperty uchar blue\n"+
              FormattableString.Invariant($"element face {faces}\nproperty list uchar int vertex_indices\nend_header\n");

        static void WriteMesh(string path,ObjectMeshData mesh)
        {
            using var writer=new BinaryWriter(File.Open(path,FileMode.CreateNew));
            writer.Write(Encoding.ASCII.GetBytes(MeshHeader(mesh.Vertices.Length,mesh.Indices.Length/3)));
            for(int i=0;i<mesh.Vertices.Length;i++)
            {
                var p=mesh.Vertices[i];var c=mesh.Colors[i];
                writer.Write(p.x);writer.Write(p.y);writer.Write(p.z);
                writer.Write(c.r);writer.Write(c.g);writer.Write(c.b);
            }
            for(int i=0;i<mesh.Indices.Length;i+=3)
            {
                writer.Write((byte)3);
                writer.Write(mesh.Indices[i]);writer.Write(mesh.Indices[i+1]);writer.Write(mesh.Indices[i+2]);
            }
        }

        static ObjectMeshData ReadMesh(string path)
        {
            using var stream=File.OpenRead(path);
            using var reader=new BinaryReader(stream);
            var header=new StringBuilder();
            while(header.Length<512&&stream.Position<stream.Length)
            {
                header.Append((char)reader.ReadByte());
                int length=header.Length;
                if(length>=11&&header[length-1]=='\n'&&header.ToString(length-11,11)=="end_header\n") break;
            }
            string text=header.ToString();
            string[] lines=text.Split('\n');
            if(lines.Length!=13||!TryCount(lines[2],"element vertex ",ObjectMeshData.MaxVertices,out int vertices)||
                !TryCount(lines[9],"element face ",ObjectMeshData.MaxIndices/3,out int faces)||
                text!=MeshHeader(vertices,faces)||stream.Length-stream.Position!=(long)vertices*15+(long)faces*13)
                throw new InvalidDataException("메시 PLY 형식이 올바르지 않습니다");
            var mesh=new ObjectMeshData {Vertices=new Vector3[vertices],Colors=new Color32[vertices],Indices=new int[faces*3]};
            for(int i=0;i<vertices;i++)
            {
                Vector3 p=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                if(!Finite(p)) throw new InvalidDataException("잘못된 메시 좌표");
                mesh.Vertices[i]=p;
                mesh.Colors[i]=new Color32(reader.ReadByte(),reader.ReadByte(),reader.ReadByte(),255);
            }
            for(int i=0;i<mesh.Indices.Length;i+=3)
            {
                if(reader.ReadByte()!=3) throw new InvalidDataException("삼각형 메시 형식이 아닙니다");
                for(int j=0;j<3;j++)
                {
                    int index=reader.ReadInt32();
                    if(index<0||index>=vertices) throw new InvalidDataException("잘못된 메시 인덱스");
                    mesh.Indices[i+j]=index;
                }
            }
            return mesh;
        }

        static bool TryCount(string line,string prefix,int max,out int count)
        {
            count=0;
            return line.StartsWith(prefix,StringComparison.Ordinal)&&int.TryParse(line.Substring(prefix.Length),out count)&&count>0&&count<=max;
        }

        public static bool Finite(Vector3 p)=>float.IsFinite(p.x)&&float.IsFinite(p.y)&&float.IsFinite(p.z);

        public sealed class TestRun
        {
            public string Id,Participant,Order,HeightOrder;
            public DateTime UpdatedAt;
            public TestRow[] Rows;
        }

        public sealed class TestRow
        {
            public int Number,Grabs,Regrabs,Moves,Turns,Resets,Releases,Snaps;
            public int? TargetCm;
            public bool Assisted,HasInputCounts;
            public double Seconds,VerticalMetres,HorizontalMetres;
            public double? FirstReleaseSeconds;
            public int Adjustments=>Grabs+Moves+Turns+Resets;
        }

        public static TestRun[] ReadTestRuns(string folder)
        {
            if(!Directory.Exists(folder)) return Array.Empty<TestRun>();
            var runs=new List<TestRun>();
            foreach(string path in Directory.EnumerateFiles(folder,"*.csv"))
            {
                try
                {
                    var run=ReadTestRun(path);
                    if(run!=null) runs.Add(run);
                }
                catch(IOException e) { Debug.LogWarning(e.Message); }
                catch(UnauthorizedAccessException e) { Debug.LogWarning(e.Message); }
            }
            return runs.OrderByDescending(run=>run.UpdatedAt).ToArray();
        }

        static TestRun ReadTestRun(string path)
        {
            using var reader=new StreamReader(path);
            var header=reader.ReadLine()?.Split(',');
            if(header==null) return null;
            var columns=new Dictionary<string,int>();
            for(int i=0;i<header.Length;i++) columns[header[i]]=i;
            var rows=new SortedDictionary<int,TestRow>();
            var run=new TestRun {Id=Path.GetFileNameWithoutExtension(path),UpdatedAt=File.GetLastWriteTime(path)};
            string line;
            while((line=reader.ReadLine())!=null)
            {
                string[] values=line.Split(',');
                string Get(string name)=>columns.TryGetValue(name,out int index)&&index<values.Length?values[index]:"";
                int Count(string name)=>int.TryParse(Get(name),out int value)?value:0;
                double? Number(string name)=>double.TryParse(Get(name),NumberStyles.Float,
                    CultureInfo.InvariantCulture,out double value)&&double.IsFinite(value)?value:null;

                string condition=Get("condition");
                int trial=Count("trial");
                var elapsed=Number("elapsed_s");
                var vertical=Number("vertical_signed_m");
                var horizontal=Number("horizontal_error_m");
                if(trial<=0||(condition!="A"&&condition!="B")||!elapsed.HasValue||
                    !vertical.HasValue||!horizontal.HasValue) continue;
                run.Participant=Get("participant");
                run.Order=Get("order");
                run.HeightOrder=Get("height_order");
                rows[trial]=new TestRow {
                    Number=trial,Assisted=condition=="B",Seconds=elapsed.Value,
                    VerticalMetres=vertical.Value,HorizontalMetres=horizontal.Value,
                    TargetCm=int.TryParse(Get("target_height_cm"),out int cm)?cm:(int?)null,
                    HasInputCounts=int.TryParse(Get("grabs"),out int grabs),Grabs=grabs,Regrabs=Count("regrabs"),
                    Moves=Count("move_actions"),Turns=Count("turn_actions"),Resets=Count("rotation_resets"),
                    Releases=Count("releases"),Snaps=Count("snaps"),FirstReleaseSeconds=Number("first_release_s")
                };
            }
            if(rows.Count==0) return null;
            run.Rows=rows.Values.ToArray();
            return run;
        }

        public static void WriteAtomic(string path,string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string partial=path+".part";
            try
            {
                File.WriteAllText(partial,content);
                if(File.Exists(path)) File.Replace(partial,path,null);
                else File.Move(partial,path);
            }
            finally { if(File.Exists(partial)) File.Delete(partial); }
        }
    }
}
