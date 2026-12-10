using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace RoomScan
{
    // Only this canvas follows the eyes. Captured geometry is never parented to the viewer.
    public sealed class QuestHud : MonoBehaviour
    {
        public ScanSession Session;
        Text text,scanLabel,placementLabel,testLabel,homeHint,spatialText,currentHeightLabel;
        RectTransform spatialPanel,rulerLabelsRoot;
        readonly List<Text> rulerLabels=new List<Text>();
        Sprite roundedPanel;
        Texture2D panelAlpha,heightDotTexture;
        Image scanTile,placementTile,testTile;
        GameObject homeChoices,inventoryRoot;
        Text inventoryHint;
        readonly Image[] inventoryTiles=new Image[TabletopStudy.InventoryPageSize];
        readonly RawImage[] inventoryImages=new RawImage[TabletopStudy.InventoryPageSize];
        readonly Text[] inventoryLabels=new Text[TabletopStudy.InventoryPageSize];
        readonly Texture2D[] inventoryTextures=new Texture2D[TabletopStudy.InventoryPageSize];
        Material thumbnailMaterial;
        Color32[][] shownThumbnails;
        static readonly Color HomeSelected=new Color(.05f,.31f,.24f,1);
        static readonly Color HomeIdle=new Color(.10f,.10f,.10f,1);
        static readonly Color HomeDivider=new Color(.32f,.32f,.34f,.8f);
        static readonly Color PanelGray=new Color(.68f,.68f,.70f,.97f);
        const string ButtonGlyphs="ⒶⒷⓍⓎ⊙◉◒◐✓○";
        const float HeightLabelOffset=24;
        static readonly Color HeightMarkerColor=new Color(1,.43f,.30f,1);
        Material material;
        float nextRefresh;
        public RectTransform Panel { get; private set; }
        public float RequiredHeight=>text!=null?text.preferredHeight:0;
        public float AvailableHeight=>text!=null?text.rectTransform.rect.height:0;
        public bool Fits=>text!=null&&RequiredHeight<=AvailableHeight&&
            (homeChoices==null||!homeChoices.activeSelf||
             FitsLabel(scanLabel)&&FitsLabel(placementLabel)&&FitsLabel(testLabel)&&FitsLabel(homeHint))&&
            (inventoryRoot==null||!inventoryRoot.activeSelf||FitsLabel(inventoryHint));

        static bool FitsLabel(Text label)=>label.preferredHeight<=label.rectTransform.rect.height;
        public bool KoreanGlyphsPresent
        {
            get
            {
                if(text==null||text.font==null) return false;
                string content=Content()+(Session.Tabletop!=null?ButtonGlyphs:"");
                if(homeChoices!=null&&homeChoices.activeSelf)
                    content+=scanLabel.text+placementLabel.text+testLabel.text+homeHint.text;
                if(inventoryRoot!=null&&inventoryRoot.activeSelf)
                {
                    content+=inventoryHint.text;
                    foreach(var label in inventoryLabels) content+=label.text;
                }
                foreach(char c in content) if(((c>=0xAC00&&c<=0xD7A3)||ButtonGlyphs.IndexOf(c)>=0)&&!text.font.HasCharacter(c)) return false;
                return true;
            }
        }

        void Start() { Build(); }

        public void Build()
        {
            if(Panel!=null || Session==null || Session.Viewer==null) return;
            var go=new GameObject("왼쪽 아래 컨트롤러 안내",typeof(RectTransform),typeof(Canvas));
            Panel=go.GetComponent<RectTransform>();
            Panel.SetParent(Session.Viewer.transform,false);
            Panel.localPosition=new Vector3(-.34f,-.35f,1.25f);
            Panel.localRotation=Quaternion.identity;Panel.localScale=Vector3.one*.001f;
            Panel.sizeDelta=new Vector2(600,550);
            var canvas=go.GetComponent<Canvas>();canvas.renderMode=RenderMode.WorldSpace;
            canvas.worldCamera=Session.Viewer;canvas.sortingOrder=500;
            go.AddComponent<CanvasScaler>().dynamicPixelsPerUnit=3;
            material=new Material(Resources.Load<Shader>("HudOverlay"));
            var background=go.AddComponent<Image>();background.material=material;
            bool tabletop=Session.Tabletop!=null;
            background.color=tabletop?PanelGray:new Color(.017f,.017f,.02f,.94f);
            background.raycastTarget=false;
            if(tabletop) ApplyRounded(background);
            var label=new GameObject("조작과 상태",typeof(RectTransform),typeof(Text));
            var rect=label.GetComponent<RectTransform>();rect.SetParent(Panel,false);
            rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;
            rect.offsetMin=new Vector2(22,13);rect.offsetMax=new Vector2(-22,-13);
            text=label.GetComponent<Text>();text.font=Resources.Load<Font>("RoomScanKorean");
            if(text.font==null) text.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.material=material;text.fontSize=20;text.lineSpacing=1;text.color=tabletop?Color.black:new Color(.96f,.96f,.96f);
            text.alignment=TextAnchor.UpperLeft;text.horizontalOverflow=HorizontalWrapMode.Wrap;
            text.verticalOverflow=VerticalWrapMode.Overflow;text.raycastTarget=false;
            text.text=Content();
            if(tabletop) { BuildHomeChoices();BuildSpatialCue();BuildInventory(); }
        }

        void ApplyRounded(Image image)
        {
            if(roundedPanel==null)
            {
                const int size=48,radius=14;
                panelAlpha=new Texture2D(size,size,TextureFormat.RGBA32,false,true) {wrapMode=TextureWrapMode.Clamp};
                var pixels=new Color32[size*size];
                for(int y=0;y<size;y++)
                for(int x=0;x<size;x++)
                {
                    var sample=new Vector2(x+.5f,y+.5f);
                    var inner=new Vector2(Mathf.Clamp(sample.x,radius,size-radius),Mathf.Clamp(sample.y,radius,size-radius));
                    float alpha=Mathf.Clamp01(radius+.5f-Vector2.Distance(sample,inner));
                    pixels[y*size+x]=new Color32(255,255,255,(byte)Mathf.RoundToInt(alpha*255));
                }
                panelAlpha.SetPixels32(pixels);panelAlpha.Apply(false,false);
                roundedPanel=Sprite.Create(panelAlpha,new Rect(0,0,size,size),new Vector2(.5f,.5f),100,0,
                    SpriteMeshType.FullRect,new Vector4(radius,radius,radius,radius));
            }
            image.sprite=roundedPanel;image.type=Image.Type.Sliced;
        }

        void BuildSpatialCue()
        {
            var go=new GameObject("Scan and placement cue",typeof(RectTransform),typeof(Canvas),typeof(Image));
            spatialPanel=go.GetComponent<RectTransform>();
            spatialPanel.localScale=Vector3.one*.0009f;
            var canvas=go.GetComponent<Canvas>();
            canvas.renderMode=RenderMode.WorldSpace;canvas.worldCamera=Session.Viewer;canvas.sortingOrder=490;
            var background=go.GetComponent<Image>();
            background.color=PanelGray;background.material=material;background.raycastTarget=false;
            ApplyRounded(background);
            spatialText=CreateHomeLabel(spatialPanel,"Cue text");
            spatialText.fontSize=25;
            spatialText.rectTransform.offsetMin=new Vector2(10,5);
            spatialText.rectTransform.offsetMax=new Vector2(-10,-5);
            go.SetActive(false);
        }

        void LateUpdate()
        {
            if(spatialPanel==null) return;
            var tabletop=Session.Tabletop;
            UpdateRulerLabels(tabletop);
            string cue=tabletop.SpatialCue;
            bool visible=tabletop.Active&&!string.IsNullOrEmpty(cue);
            spatialPanel.gameObject.SetActive(visible);
            if(!visible) return;
            var viewer=Session.Viewer.transform;
            Vector3 position=tabletop.SpatialCuePosition+Vector3.up*.055f;
            Vector3 direction=position-viewer.position;
            if(direction.sqrMagnitude<.05f) { spatialPanel.gameObject.SetActive(false);return; }
            spatialPanel.SetPositionAndRotation(position,Quaternion.LookRotation(direction,Vector3.up));
            if(spatialText.text!=cue)
            {
                spatialText.text=cue;
                spatialPanel.sizeDelta=new Vector2(Mathf.Clamp(spatialText.preferredWidth+25,105,470),51);
            }
        }

        void UpdateRulerLabels(TabletopStudy tabletop)
        {
            if(!tabletop.Active||!tabletop.ShowsCurrentHeight)
            {
                if(rulerLabelsRoot!=null) rulerLabelsRoot.gameObject.SetActive(false);
                return;
            }
            if(rulerLabelsRoot==null)
            {
                var root=new GameObject("Height ruler numbers",typeof(RectTransform),typeof(Canvas));
                rulerLabelsRoot=root.GetComponent<RectTransform>();
                rulerLabelsRoot.localScale=Vector3.one*.001f;
                var canvas=root.GetComponent<Canvas>();
                canvas.renderMode=RenderMode.WorldSpace;canvas.worldCamera=Session.Viewer;canvas.sortingOrder=470;
                root.AddComponent<CanvasScaler>().dynamicPixelsPerUnit=3;
                CreateHeightDot();
                currentHeightLabel=CreateRulerLabel("Current model height",30,.95f);
                currentHeightLabel.color=HeightMarkerColor;
                currentHeightLabel.rectTransform.anchoredPosition=new Vector2(HeightLabelOffset,0);
            }
            int count=tabletop.RulerLabelCount;
            while(rulerLabels.Count<count)
            {
                var label=CreateRulerLabel("Height tick",16,.48f);
                label.text=((rulerLabels.Count+1)*10).ToString(System.Globalization.CultureInfo.InvariantCulture)+"cm";
                label.transform.SetAsFirstSibling();
                rulerLabels.Add(label);
            }
            float height=tabletop.CurrentHeight;
            Vector3 origin=tabletop.RulerLabelOrigin+Vector3.up*height;
            Vector3 towards=Vector3.ProjectOnPlane(origin-Session.Viewer.transform.position,Vector3.up);
            Quaternion rotation=towards.sqrMagnitude>.01f?Quaternion.LookRotation(towards,Vector3.up):
                ScanCoordinates.Heading(Session.Viewer.transform.rotation);
            rulerLabelsRoot.SetPositionAndRotation(origin,rotation);
            Color guide=tabletop.HeightGuideColor;
            string readout=TabletopGeometry.SignedHeight(height);
            if(currentHeightLabel.text!=readout) currentHeightLabel.text=readout;
            Color trailColor=new Color(guide.r,guide.g,guide.b,.46f);
            for(int i=0;i<rulerLabels.Count;i++)
            {
                var label=rulerLabels[i];
                float tickHeight=(i+1)*.10f;
                bool visible=i<count&&Mathf.Abs(height-tickHeight)>.022f;
                label.gameObject.SetActive(visible);
                if(!visible) continue;
                label.color=trailColor;
                label.rectTransform.anchoredPosition=new Vector2(HeightLabelOffset,(tickHeight-height)*1000);
            }
            rulerLabelsRoot.gameObject.SetActive(true);
        }

        void CreateHeightDot()
        {
            const int size=32;
            heightDotTexture=new Texture2D(size,size,TextureFormat.RGBA32,false,true) {wrapMode=TextureWrapMode.Clamp};
            var pixels=new Color32[size*size];
            for(int y=0;y<size;y++)
            for(int x=0;x<size;x++)
            {
                var offset=new Vector2(x+.5f-size*.5f,y+.5f-size*.5f);
                float alpha=Mathf.Clamp01(size*.5f-offset.magnitude);
                pixels[y*size+x]=new Color32(255,255,255,(byte)Mathf.RoundToInt(alpha*255));
            }
            heightDotTexture.SetPixels32(pixels);
            heightDotTexture.Apply(false,true);

            var dot=new GameObject("Current height marker",typeof(RectTransform),typeof(RawImage));
            var rect=dot.GetComponent<RectTransform>();
            rect.SetParent(rulerLabelsRoot,false);
            rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,.5f);
            rect.anchoredPosition=Vector2.zero;
            rect.sizeDelta=new Vector2(10,10);
            var image=dot.GetComponent<RawImage>();
            image.texture=heightDotTexture;image.material=material;image.color=HeightMarkerColor;image.raycastTarget=false;
        }

        Text CreateRulerLabel(string name,int size,float shadow)
        {
            var label=CreateHomeLabel(rulerLabelsRoot,name);
            ConfigureRulerLabel(label,size);
            var outline=label.gameObject.AddComponent<Outline>();
            outline.effectColor=new Color(0,0,0,shadow);
            return label;
        }

        static void ConfigureRulerLabel(Text label,int size)
        {
            label.rectTransform.anchorMin=label.rectTransform.anchorMax=new Vector2(.5f,.5f);
            label.rectTransform.pivot=new Vector2(0,.5f);
            label.rectTransform.sizeDelta=new Vector2(150,64);
            label.alignment=TextAnchor.MiddleLeft;
            label.fontSize=size;
            label.horizontalOverflow=HorizontalWrapMode.Overflow;
            label.verticalOverflow=VerticalWrapMode.Overflow;
        }

        void BuildHomeChoices()
        {
            homeChoices=new GameObject("Home scan and placement choices",typeof(RectTransform));
            var root=homeChoices.GetComponent<RectTransform>();
            root.SetParent(Panel,false);
            root.anchorMin=Vector2.zero;root.anchorMax=Vector2.one;
            root.offsetMin=root.offsetMax=Vector2.zero;
            scanTile=CreateHomeTile(root,"Scan",-194,out scanLabel);
            placementTile=CreateHomeTile(root,"Placement",0,out placementLabel);
            testTile=CreateHomeTile(root,"Test",194,out testLabel);
            homeHint=CreateHomeLabel(root,"Mode controls");
            var hint=homeHint.rectTransform;
            hint.anchorMin=new Vector2(0,0);hint.anchorMax=new Vector2(1,0);
            hint.offsetMin=new Vector2(18,8);hint.offsetMax=new Vector2(-18,66);
            homeHint.fontSize=22;
            homeHint.color=HomeIdle;
            homeChoices.SetActive(false);
        }

        Image CreateHomeTile(RectTransform parent,string title,float x,out Text label)
        {
            var go=new GameObject(title,typeof(RectTransform));
            var rect=go.GetComponent<RectTransform>();
            rect.SetParent(parent,false);
            rect.anchorMin=rect.anchorMax=new Vector2(.5f,.5f);
            rect.anchoredPosition=new Vector2(x,1);
            rect.sizeDelta=new Vector2(176,104);
            label=CreateHomeLabel(rect,title+" label");
            label.rectTransform.offsetMin=new Vector2(8,8);label.rectTransform.offsetMax=new Vector2(-8,-6);
            var line=new GameObject(title+" underline",typeof(RectTransform),typeof(Image));
            var lineRect=line.GetComponent<RectTransform>();
            lineRect.SetParent(rect,false);
            lineRect.anchorMin=new Vector2(0,0);lineRect.anchorMax=new Vector2(1,0);
            lineRect.offsetMin=Vector2.zero;lineRect.offsetMax=new Vector2(0,3);
            var underline=line.GetComponent<Image>();underline.material=material;underline.raycastTarget=false;
            return underline;
        }

        Text CreateHomeLabel(RectTransform parent,string title)
        {
            var go=new GameObject(title,typeof(RectTransform),typeof(Text));
            var rect=go.GetComponent<RectTransform>();
            rect.SetParent(parent,false);
            rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;
            rect.offsetMin=rect.offsetMax=Vector2.zero;
            var label=go.GetComponent<Text>();
            label.font=text.font;label.material=material;label.color=text.color;label.fontSize=24;
            label.alignment=TextAnchor.MiddleCenter;label.raycastTarget=false;
            return label;
        }

        void ShowHomeChoices(TabletopStudy study,bool visible)
        {
            if(homeChoices==null) return;
            homeChoices.SetActive(visible);
            if(!visible) return;
            TabletopStudy.HomeMode selected=study.SelectedHomeMode;
            SetHomeChoice(scanTile,scanLabel,selected==TabletopStudy.HomeMode.Scan,"스캔","새 물체 촬영");
            SetHomeChoice(placementTile,placementLabel,selected==TabletopStudy.HomeMode.Placement,"배치","저장본 열기");
            SetHomeChoice(testTile,testLabel,selected==TabletopStudy.HomeMode.Test,"테스트","배치 실험");
            homeHint.text="⊙ 왼쪽  선택     Ⓐ  열기"+
                (string.IsNullOrEmpty(study.HomeFeedback)?"":"\n"+Compact(study.HomeFeedback));
        }

        static void SetHomeChoice(Image underline,Text label,bool selected,string title,string detail)
        {
            underline.color=selected?HomeSelected:HomeDivider;
            label.color=selected?Color.black:HomeIdle;
            label.text=$"<b><size=35>{title}</size></b>\n{detail}";
        }

        void BuildInventory()
        {
            thumbnailMaterial=new Material(material);
            thumbnailMaterial.SetFloat("_UseTextureRgb",1);
            inventoryRoot=new GameObject("Saved scan grid",typeof(RectTransform));
            var root=inventoryRoot.GetComponent<RectTransform>();
            root.SetParent(Panel,false);
            root.anchorMin=Vector2.zero;root.anchorMax=Vector2.one;
            root.offsetMin=root.offsetMax=Vector2.zero;
            for(int i=0;i<inventoryTiles.Length;i++)
            {
                var tile=new GameObject("Saved object "+i,typeof(RectTransform),typeof(Image));
                var rect=tile.GetComponent<RectTransform>();
                rect.SetParent(root,false);
                rect.sizeDelta=new Vector2(222,154);
                rect.anchoredPosition=new Vector2((i%TabletopStudy.InventoryColumns-1)*241,76-i/TabletopStudy.InventoryColumns*166);
                inventoryTiles[i]=tile.GetComponent<Image>();
                inventoryTiles[i].material=material;inventoryTiles[i].raycastTarget=false;
                ApplyRounded(inventoryTiles[i]);

                var thumbnail=new GameObject("Preview",typeof(RectTransform),typeof(RawImage));
                var previewRect=thumbnail.GetComponent<RectTransform>();
                previewRect.SetParent(rect,false);
                previewRect.sizeDelta=new Vector2(108,108);previewRect.anchoredPosition=new Vector2(0,17);
                inventoryImages[i]=thumbnail.GetComponent<RawImage>();inventoryImages[i].raycastTarget=false;
                inventoryImages[i].material=thumbnailMaterial;inventoryImages[i].enabled=false;

                var label=CreateHomeLabel(rect,"Object name and type");
                label.rectTransform.anchorMax=new Vector2(1,0);
                label.rectTransform.offsetMin=new Vector2(8,3);
                label.rectTransform.offsetMax=new Vector2(-8,47);
                label.fontSize=19;
                inventoryLabels[i]=label;
            }
            inventoryHint=CreateHomeLabel(root,"Inventory controls");
            inventoryHint.rectTransform.anchorMax=new Vector2(1,0);
            inventoryHint.rectTransform.offsetMin=new Vector2(15,7);
            inventoryHint.rectTransform.offsetMax=new Vector2(-15,64);
            inventoryHint.fontSize=22;
            inventoryRoot.SetActive(false);
        }

        void ShowInventory(TabletopStudy study,bool visible)
        {
            if(inventoryRoot==null) return;
            inventoryRoot.SetActive(visible);
            if(!visible) return;
            int start=study.InventoryPage*TabletopStudy.InventoryPageSize;
            var thumbnails=study.InventoryThumbnails;
            bool updated=shownThumbnails!=thumbnails;
            for(int i=0;i<inventoryTiles.Length;i++)
            {
                int index=start+i;
                bool present=index<study.Inventory.Count;
                var tile=inventoryTiles[i];
                tile.gameObject.SetActive(present);
                if(!present) continue;
                var item=study.Inventory[index];
                bool selected=index==study.SelectedObject;
                bool marked=study.IsMarked(item.Id);
                tile.color=selected?new Color(.49f,.68f,.60f):marked?new Color(.60f,.67f,.63f):new Color(.56f,.56f,.59f);
                string date=item.SavedUtc.ToLocalTime().ToString("MM.dd HH:mm");
                string title=string.IsNullOrEmpty(item.Name)?date:item.Name;
                if(title.Length>13) title=title.Substring(0,char.IsHighSurrogate(title[12])?12:13)+"…";
                inventoryLabels[i].text=$"<b>{(marked?"✓ ":"")}{title}</b>\n"+
                    (string.IsNullOrEmpty(item.Name)?(item.HasMesh?"메시":"점군"):date);
                if(!updated) continue;
                var preview=inventoryImages[i];
                var pixels=thumbnails!=null&&i<thumbnails.Length?thumbnails[i]:null;
                preview.enabled=pixels!=null;
                if(pixels==null) continue;
                if(inventoryTextures[i]==null)
                    inventoryTextures[i]=new Texture2D(ScanThumbnail.Size,ScanThumbnail.Size,TextureFormat.RGBA32,false) {
                        wrapMode=TextureWrapMode.Clamp
                    };
                inventoryTextures[i].SetPixels32(pixels);inventoryTextures[i].Apply();
                preview.texture=inventoryTextures[i];
            }
            shownThumbnails=thumbnails;
            string controls=study.TestFlow?"⊙ 왼쪽 이동    Ⓐ 물체 선택    Ⓑ 테스트 기록":study.ManagingInventory?
                "Ⓐ 선택·해제    Ⓧ 이름 수정    Ⓨ 삭제    Ⓑ 닫기":
                "⊙ 왼쪽 이동    Ⓐ 배치    ◐ 왼쪽 관리    Ⓑ 홈";
            string page=study.TotalInventoryPages>1?(study.ManagingInventory?"⊙ 오른쪽 페이지":"Ⓧ / Ⓨ 페이지"):"";
            string details=string.IsNullOrEmpty(study.HomeFeedback)?page:Compact(study.HomeFeedback);
            inventoryHint.text=controls+(details.Length==0?"":"\n"+details);
        }

        public string Content()
        {
            if(Session.Tabletop!=null&&Session.Tabletop.Active) return Session.Tabletop.Content();
            if(Session.Menu!=null) return Session.Menu.Content();
            var s=Session;var q=s.Quest;var input=s.Controls;
            string mode=new[]{"점","색상 표면","깊이","예상 시차","사진 표면"}[Mathf.Clamp(s.PresentationMode,0,4)];
            float rate=q!=null?q.UpdatesPerSecond:0;
            string left=input.Current.LeftConnected?"연결":"대기",right=input.Current.RightConnected?"연결":"대기";
            string focus=Application.platform==RuntimePlatform.Android&&!OVRManager.hasInputFocus?" / 메타 메뉴를 닫아주세요":"";
            return $"ROOM SCAN  0.6  |  {(s.Scanning?"스캔 중":"일시정지")} / {mode}\n"+
                $"{s.Map.Points.Count:N0}점  |  목표 {rate:F0}회/초  |  입력 {q?.ActualCaptureRate??0:F1}회/초\n"+
                $"컨트롤러 왼쪽 {left} / 오른쪽 {right}{focus}\n"+
                "A  스캔 정지·재개     B 길게  현재 스캔 초기화\n"+
                $"X  실제 배경 {(s.PassthroughVisible?"끄기":"켜기")}     Y  점 저장\n"+
                "오른 스틱 누르기  표시 모드 변경\n"+
                $"오른 스틱 좌우  점 크기 ({s.Display.RadiusMultiplier:F2})\n"+
                "왼 스틱 누르기  RGB·깊이 기록 시작·종료\n"+
                "왼 스틱 위아래  스캔 속도 조절 (4·8·12)\n"+
                "왼 트리거  최근 점 불러오기\n"+
                "오른 트리거  시선 중앙 표면 선택\n"+
                "그립  미사용 / 메뉴·메타 버튼  시스템 메뉴\n"+
                $"최근 입력: {input.LastAction}\n"+
                $"{Compact(s.Notice)}\n{Compact(q!=null?q.Status:s.SourceStatus)}";
        }

        static string Compact(string value)=>string.IsNullOrEmpty(value)?"":value.Length<=60?value:value.Substring(0,57)+"...";

        void Update()
        {
            if(text==null || Time.unscaledTime<nextRefresh) return;
            nextRefresh=Time.unscaledTime+.1f;
            var menu=Session.Menu;bool prompt=menu!=null&&(menu.SavePrompt||menu.NewScanPrompt||Session.Loading);
            var tabletop=Session.Tabletop;
            bool study=tabletop!=null&&tabletop.Active;
            bool home=study&&tabletop.OnHome;
            bool inventory=study&&tabletop.OnInventory;
            Panel.gameObject.SetActive(study||menu==null||menu.PanelVisible);
            Panel.localPosition=inventory?new Vector3(0,.12f,1.20f):home?new Vector3(0,.13f,1.15f):
                study?new Vector3(0,.28f,1.15f):new Vector3(0,0,1.1f);
            Panel.sizeDelta=inventory?new Vector2(766,470):home?new Vector2(630,254):
                study?new Vector2(630,250):prompt?new Vector2(820,340):new Vector2(820,660);
            text.fontSize=study?27:prompt?30:27;text.text=Content();
            if(study&&!home&&!inventory)
                Panel.sizeDelta=new Vector2(630,Mathf.Max(106,text.preferredHeight+26));
            ShowHomeChoices(tabletop,home);
            ShowInventory(tabletop,inventory);
        }

        void OnDestroy()
        {
            if(Panel!=null) Destroy(Panel.gameObject);
            if(spatialPanel!=null) Destroy(spatialPanel.gameObject);
            if(rulerLabelsRoot!=null) Destroy(rulerLabelsRoot.gameObject);
            foreach(var thumbnail in inventoryTextures)
                if(thumbnail!=null) Destroy(thumbnail);
            if(thumbnailMaterial!=null) Destroy(thumbnailMaterial);
            if(roundedPanel!=null) Destroy(roundedPanel);
            if(panelAlpha!=null) Destroy(panelAlpha);
            if(heightDotTexture!=null) Destroy(heightDotTexture);
            if(material!=null) Destroy(material);
        }
    }
}
