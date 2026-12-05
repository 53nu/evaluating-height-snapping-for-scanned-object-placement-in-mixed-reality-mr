using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace RoomScan
{
    [Flags] public enum StickAction { None=0,Left=1,Right=2,Save=4 }

    // Resolve a single click on release so the user can hold one stick, then press the other.
    public sealed class QuestStickGestures
    {
        bool oldLeft,oldRight,chord;
        public StickAction Step(bool left,bool right,float now)
        {
            StickAction result=StickAction.None;
            if(left&&right&&!chord) { chord=true;result=StickAction.Save; }
            else if(!chord)
            {
                if(oldLeft&&!left) result|=StickAction.Left;
                if(oldRight&&!right) result|=StickAction.Right;
            }
            oldLeft=left;oldRight=right;
            if(!left&&!right) chord=false;
            return result;
        }
    }

    public sealed class QuestMenu : MonoBehaviour
    {
        public ScanSession Session;
        public bool Visible=true;
        public bool SavePrompt { get; private set; }
        public bool SavingAndResetting { get; private set; }
        public bool NewScanPrompt { get; private set; }
        public int SelectedIndex { get; private set; }=-1;
        public ScanPlacement PreferredPlacement { get; private set; }=ScanPlacement.InFront;
        public string[] SavedScans { get; private set; }=Array.Empty<string>();
        public bool PanelVisible=>Visible||SavePrompt||NewScanPrompt||Session.Loading;
        bool resumeOnCancel;
        float nextNavigation;

        void Start() { Refresh(); }
        public void OpenNewScanPrompt() { NewScanPrompt=true;Session.Controls.Acknowledge("A · 새 스캔 확인"); }
        public void Refresh()
        {
            SavedScans=Session.GetSavedScans();
            SelectedIndex=Mathf.Clamp(SelectedIndex,-1,SavedScans.Length-1);
        }
        public void OpenSavePrompt()
        {
            if(SavePrompt||NewScanPrompt||Session.Saving||Session.Loading) return;
            if(Session.Map.Points.Count==0) { Session.Notice="저장할 스캔이 없습니다";return; }
            resumeOnCancel=Session.Scanning;
            if(Session.Scanning) Session.ToggleScanning();
            SavePrompt=true;Session.Controls.Acknowledge("양쪽 스틱 · 저장 확인");
        }
        public void CancelSave()
        {
            if(SavingAndResetting) return;
            SavePrompt=false;
            if(resumeOnCancel&&!Session.Scanning) Session.ToggleScanning();
            Session.Notice="저장 취소 · 현재 스캔 유지";
        }
        public void ConfirmSave()
        {
            if(!SavePrompt||SavingAndResetting) return;
            StartCoroutine(SaveThenReset());
        }
        IEnumerator SaveThenReset()
        {
            SavingAndResetting=true;
            var map=Session.Map;int revision=map.Revision;string previous=Session.LastSavedStem;
            if(Session.Frames!=null) Session.Frames.StopRecording();
            Session.Save();while(Session.Saving) yield return null;
            SavingAndResetting=false;
            if(string.IsNullOrEmpty(Session.LastSavedStem)||Session.LastSavedStem==previous)
            { Session.Notice="저장 실패 · 현재 스캔을 유지합니다";yield break; }
            SavePrompt=false;
            // Sensor pauses/restarts change capture Generation without changing the saved map.
            if(ReferenceEquals(Session.Map,map)&&Session.Map.Revision==revision)
            { string result=Session.Notice;Session.Clear();Session.Scanning=false;Session.Notice=result+" · A로 새 스캔 시작"; }
            Visible=true;SelectedIndex=-1;Refresh();
        }
        public bool HandleInput(QuestControls.State down,QuestControls.State held)
        {
            if(Session.Loading) return true;
            if(NewScanPrompt)
            {
                if(down.A)
                { NewScanPrompt=false;Session.Clear();Session.Scanning=true;Visible=false;Session.Notice="새 스캔을 시작합니다"; }
                else if(down.B||down.Y) NewScanPrompt=false;
                return true;
            }
            if(SavePrompt)
            {
                if(!SavingAndResetting)
                {
                    if(down.A) ConfirmSave();
                    else if(down.B||down.Y) CancelSave();
                }
                return true;
            }
            if(down.Y)
            {
                Visible=!Visible;SelectedIndex=-1;if(Visible) Refresh();
                Session.Controls.Acknowledge("Y 안내·불러오기 메뉴");return true;
            }
            if(!Visible) return false;
            if(Mathf.Abs(held.LeftAxis.x)>.7f&&Time.unscaledTime>=nextNavigation)
            {
                PreferredPlacement=held.LeftAxis.x<0?ScanPlacement.OriginalLocation:ScanPlacement.InFront;
                nextNavigation=Time.unscaledTime+.3f;Session.Controls.Acknowledge("왼 스틱 · 불러오기 위치 선택");
                return true;
            }
            if(Mathf.Abs(held.LeftAxis.y)>.7f&&Time.unscaledTime>=nextNavigation)
            {
                // Down enters the list; up from the first entry returns focus to the guide.
                int delta=held.LeftAxis.y<0?1:-1;
                SelectedIndex=Mathf.Clamp(SelectedIndex+delta,-1,SavedScans.Length-1);
                nextNavigation=Time.unscaledTime+.3f;Session.Controls.Acknowledge("왼 스틱 · 저장본 선택");
            }
            if(SelectedIndex>=0&&down.A)
            {
                Session.LoadScan(SavedScans[SelectedIndex],PreferredPlacement);Visible=false;SelectedIndex=-1;
                Session.Controls.Acknowledge("A 저장본 불러오기");return true;
            }
            if(SelectedIndex>=0&&down.B)
            { SelectedIndex=-1;Session.Controls.Acknowledge("B 목록 선택 해제");return true; }
            return false;
        }
        public string Content()
        {
            if(Session.Loading) return "저장본을 불러오는 중...\n\n"+Session.Notice+"\n\nB  취소하고 현재 스캔 유지";
            if(NewScanPrompt) return "저장본 보기 상태입니다\n\n저장 파일을 보관하고 새 스캔을 시작할까요?\n\nA  새 스캔 시작       B  돌아가기";
            if(SavePrompt)
                return SavingAndResetting?"스캔 저장 중...\n\n"+Session.Notice+"\n\n저장 후 초기화하며 A로 다시 시작할 수 있습니다":
                    "스캔을 저장하시겠습니까?\n\n저장에 성공하면 현재 스캔이 초기화됩니다\n\nA  저장 후 초기화       B  취소";
            string mode=Session.Quest!=null&&!Session.Quest.UseRgbCamera?"깊이 진단":"색상";
            string state=Session.ViewingSaved?"저장본 보기":Session.Scanning?"스캔 중":"A로 스캔 시작";
            string body=$"ROOM SCAN {Application.version} / {mode} / {state} / {Session.Map.Points.Count:N0}점\n"+
                (Session.ViewingSaved?"A 새 스캔 확인 / X 실제 배경 전환\n":"A 스캔 정지·재개 / X 실제 배경 전환\n")+
                "Y 메뉴 열기·닫기 / B 길게 현재 스캔 초기화\n"+
                "양쪽 스틱을 딸깍 눌러 함께 유지: 저장\n"+
                (Session.ViewingSaved&&Session.LoadedPlacement==ScanPlacement.InFront?
                    "메뉴 닫고 왼 스틱 이동 / 오른 스틱 회전·높이\n":"오른 스틱 누르기: 표시 / 좌우: 점 크기\n")+
                "왼 그립: 빈 스캔에서 색상 모드 전환\n"+
                (Session.Tabletop!=null?"왼 트리거: 물체 배치 실험 / 오른 트리거: 표면 선택\n":"오른 트리거: 표면 선택\n")+
                "[불러오기] 왼 스틱 위아래 저장본 / A 실행\n"+
                $"왼 스틱 좌우: {(PreferredPlacement==ScanPlacement.OriginalLocation?"[실제 위치] / 눈앞":"실제 위치 / [눈앞]")}\n";
            if(SavedScans.Length==0) body+="  저장된 스캔이 없습니다\n";
            int start=Mathf.Max(0,SelectedIndex-2);
            for(int i=start;i<Mathf.Min(SavedScans.Length,start+3);i++)
                body+=(SelectedIndex==i?"> ":"   ")+(i+1)+". "+Path.GetFileNameWithoutExtension(SavedScans[i])+"\n";
            body+="입력: "+Session.Controls.LastAction+"\n";
            string notice=Session.Notice??"";
            body+=notice.Length>48?notice.Substring(0,45)+"...":notice;
            return body;
        }
    }
}
