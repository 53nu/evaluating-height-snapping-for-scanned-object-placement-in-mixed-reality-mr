using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace RoomScan
{
    public sealed class ScanCoverageGuide : MonoBehaviour
    {
        const int QuarterSegments=8;
        static readonly Color Unfilled=new Color(.64f,.81f,.90f,.05f);
        static readonly Color Filling=new Color(.38f,.71f,1,.25f);
        static readonly Color Filled=new Color(.25f,1,.64f,.36f);
        static readonly Vector3[] FaceNormals={Vector3.right,Vector3.forward,Vector3.left,Vector3.back,Vector3.up};
        static readonly Color LabelFilling=new Color(.85f,.95f,1);
        static readonly Color LabelFilled=new Color(.60f,1,.79f);
        readonly List<Vector3> vertices=new List<Vector3>(400);
        readonly List<int> indices=new List<int>(640);
        readonly List<Color> colors=new List<Color>(400);
        readonly float[] fill=new float[ScanFaceCoverage.FaceCount];
        readonly Text[] labels=new Text[ScanFaceCoverage.FaceCount];
        readonly int[] labelPercent=new int[ScanFaceCoverage.FaceCount];
        GameObject labelRoot;
        Mesh mesh;
        Material material,labelMaterial;
        bool wasCylinder,hasMesh;
        float wasPulse;

        public void ResetFill()
        {
            System.Array.Clear(fill,0,fill.Length);
            hasMesh=false;
        }

        public void Draw(ScanFaceCoverage coverage,Vector3 origin,float halfWidth,float height,bool cylinder,float pulse,Camera viewer)
        {
            if(mesh==null)
            {
                mesh=new Mesh { name="Scan face progress" };
                mesh.MarkDynamic();
                gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
                material=new Material(Resources.Load<Shader>("ScanGuideFill"));
                gameObject.AddComponent<MeshRenderer>().sharedMaterial=material;
            }
            transform.SetPositionAndRotation(origin,Quaternion.identity);
            transform.localScale=new Vector3(halfWidth,height,halfWidth);
            bool changed=!hasMesh||cylinder!=wasCylinder||Mathf.Abs(pulse-wasPulse)>.004f;
            for(int face=0;face<fill.Length;face++)
            {
                float next=Mathf.MoveTowards(fill[face],coverage[face],Time.unscaledDeltaTime*3.6f);
                changed|=next!=fill[face];
                fill[face]=next;
            }
            DrawLabels(origin,halfWidth,height,viewer);
            if(!changed) return;
            hasMesh=true;wasCylinder=cylinder;wasPulse=pulse;
            vertices.Clear();indices.Clear();colors.Clear();
            int segments=cylinder?QuarterSegments:1;
            for(int side=0;side<4;side++)
            {
                Color color=FaceColor(fill[side],pulse);
                for(int i=0;i<segments;i++)
                {
                    Vector3 a=Rim(side,i/(float)segments,cylinder),b=Rim(side,(i+1)/(float)segments,cylinder);
                    // Draw the remaining region above the fill from the same surface geometry.
                    if(fill[side]<1) Quad(a+Vector3.up*fill[side],b+Vector3.up*fill[side],b+Vector3.up,a+Vector3.up,Unfilled);
                    if(fill[side]>0) Quad(a,b,b+Vector3.up*fill[side],a+Vector3.up*fill[side],color);
                }
            }
            float topRadius=Mathf.Sqrt(fill[ScanFaceCoverage.Top]);
            Color cap=FaceColor(fill[ScanFaceCoverage.Top],pulse);
            for(int side=0;side<4;side++)
            for(int i=0;i<segments;i++)
            {
                Vector3 a=Rim(side,i/(float)segments,cylinder),b=Rim(side,(i+1)/(float)segments,cylinder);
                Vector3 innerA=Vector3.up+a*topRadius,innerB=Vector3.up+b*topRadius;
                if(topRadius<1) Quad(innerA,innerB,Vector3.up+b,Vector3.up+a,Unfilled);
                if(topRadius>0) Triangle(Vector3.up,innerA,innerB,cap);
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices,0);
        }

        void DrawLabels(Vector3 origin,float halfWidth,float height,Camera viewer)
        {
            if(labelRoot==null) CreateLabels(viewer);
            labelRoot.SetActive(true);
            Transform cameraPose=viewer.transform;
            for(int face=0;face<labels.Length;face++)
            {
                Vector3 normal=FaceNormals[face];
                Vector3 position=face==ScanFaceCoverage.Top?origin+Vector3.up*(height+.006f):
                    origin+Vector3.up*(height*.54f)+normal*(halfWidth+.006f);
                Text label=labels[face];
                GameObject surface=label.transform.parent.gameObject;
                bool visible=Vector3.Dot(cameraPose.position-position,normal)>.015f;
                surface.SetActive(visible);
                if(!visible) continue;
                surface.transform.SetPositionAndRotation(position,cameraPose.rotation);
                int percent=Mathf.FloorToInt(fill[face]*100);
                if(labelPercent[face]==percent) continue;
                labelPercent[face]=percent;
                label.text=$"{percent}%";
                label.color=percent==100?LabelFilled:LabelFilling;
            }
        }

        void CreateLabels(Camera viewer)
        {
            // Keep label scale independent of the crop volume's width and height.
            labelRoot=new GameObject("Scan face percentages");
            labelRoot.transform.SetParent(transform.parent,false);
            labelMaterial=new Material(Resources.Load<Shader>("HudOverlay"));
            Font font=Resources.Load<Font>("RoomScanKorean");
            if(font==null) font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            for(int face=0;face<labels.Length;face++)
            {
                var surface=new GameObject($"Face {face+1} progress",typeof(Canvas),typeof(CanvasScaler));
                var rect=(RectTransform)surface.transform;
                rect.SetParent(labelRoot.transform,false);
                rect.sizeDelta=new Vector2(100,46);
                rect.localScale=Vector3.one*.001f;
                var canvas=surface.GetComponent<Canvas>();
                canvas.renderMode=RenderMode.WorldSpace;
                canvas.worldCamera=viewer;
                canvas.sortingOrder=490;
                surface.GetComponent<CanvasScaler>().dynamicPixelsPerUnit=3;
                var display=new GameObject("Percentage",typeof(Text),typeof(Outline));
                var label=display.GetComponent<Text>();
                label.rectTransform.SetParent(rect,false);
                label.rectTransform.anchorMin=Vector2.zero;
                label.rectTransform.anchorMax=Vector2.one;
                label.rectTransform.offsetMin=Vector2.zero;
                label.rectTransform.offsetMax=Vector2.zero;
                label.font=font;
                label.fontSize=28;
                label.alignment=TextAnchor.MiddleCenter;
                label.horizontalOverflow=HorizontalWrapMode.Overflow;
                label.verticalOverflow=VerticalWrapMode.Overflow;
                label.material=labelMaterial;
                label.raycastTarget=false;
                var outline=display.GetComponent<Outline>();
                outline.effectColor=new Color(.02f,.08f,.12f,.90f);
                outline.effectDistance=new Vector2(1.3f,-1.3f);
                labels[face]=label;
                labelPercent[face]=-1;
            }
        }

        static Vector3 Rim(int side,float part,bool cylinder)
        {
            float angle=(side*90-45+part*90)*Mathf.Deg2Rad;
            Vector3 radial=new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle));
            return cylinder?radial:radial/Mathf.Max(Mathf.Abs(radial.x),Mathf.Abs(radial.z));
        }

        static Color FaceColor(float amount,float pulse)
            =>Color.Lerp(amount>=.999f?Filled:Filling,Color.white,pulse*.40f);

        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color color)
        {
            int start=vertices.Count;
            Add(a,color);Add(b,color);Add(c,color);Add(d,color);
            indices.Add(start);indices.Add(start+1);indices.Add(start+2);
            indices.Add(start);indices.Add(start+2);indices.Add(start+3);
        }

        void Triangle(Vector3 a,Vector3 b,Vector3 c,Color color)
        {
            int start=vertices.Count;
            Add(a,color);Add(b,color);Add(c,color);
            indices.Add(start);indices.Add(start+1);indices.Add(start+2);
        }

        void Add(Vector3 vertex,Color color)
        {
            vertices.Add(vertex);colors.Add(color);
        }

        void OnDisable()
        {
            if(labelRoot!=null) labelRoot.SetActive(false);
        }

        void OnDestroy()
        {
            if(mesh!=null) Destroy(mesh);
            if(material!=null) Destroy(material);
            if(labelRoot!=null) Destroy(labelRoot);
            if(labelMaterial!=null) Destroy(labelMaterial);
        }
    }
}
