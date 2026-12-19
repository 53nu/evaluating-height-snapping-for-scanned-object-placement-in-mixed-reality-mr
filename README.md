![Quest 3S MR 물체 스캔과 높이 맞춤 연구 포스터](docs/poster.png)

# Evaluating Height Snapping for Scanned Object Placement in Mixed Reality(MR)

Quest 3S에서 실물 물체를 스캔해 색상 메시를 만들고, 저장한 모델을 실물 크기로 혼합현실에 배치하는 연구 프로토타입입니다. 같은 모델을 비보조로 놓는 경우와 1 cm 높이 스냅을 적용하는 경우를 비교할 수 있습니다. 포스터의 실험 표는 스냅이 적용된 4세션의 배치 16시도를 집계한 값입니다.

## Quest 3S APK

Quest 3S에서 확인한 설치 버전은 **0.38.1 (Android build 48)**입니다. 2026년 12월 19일에 실제 설치 APK와 공개 릴리스 APK의 SHA-256 일치를 확인했습니다.

[APK v0.38.1 다운로드](https://github.com/53nu/evaluating-height-snapping-for-scanned-object-placement-in-mixed-reality-mr/releases/download/v0.38.1/RoomScanStarter-0.38.1.apk)로 설치 파일을 받습니다. Quest에서 개발자 모드를 켠 뒤 USB 디버깅을 허용하고, 다운로드한 파일이 있는 위치에서 아래 명령을 실행합니다.

```sh
adb install -r RoomScanStarter-0.38.1.apk
```

## 빌드

1. Unity Hub에서 **Unity 6000.3.3f1**과 **Android Build Support**, **Android SDK & NDK Tools**, **OpenJDK**를 설치합니다.
2. [UnityProject](UnityProject)를 열고 Package Manager의 의존성 설치가 끝날 때까지 기다립니다. Meta XR MR Utility Kit 85.0.0과 Oculus XR Plugin 4.5.2를 사용합니다.
3. **File → Build Profiles**에서 Android를 활성화한 뒤 **Room Scan → Build Quest APK**를 실행합니다. 이 소스 버전에서는 저장소의 `Builds/RoomScanStarter-0.38.1.apk`가 생성됩니다.
4. 개발자 모드를 켠 Quest 3S를 USB로 연결하고 헤드셋에서 USB 디버깅을 허용합니다. 저장소 루트에서 `adb install -r Builds/RoomScanStarter-0.38.1.apk`를 실행한 뒤 앱을 엽니다.

Unity 배치 모드에서 Android 타깃으로 `RoomScan.Editor.StarterSetup.BuildQuestAndValidate`를 실행하면 장면을 준비하고 자동 검사를 거쳐 APK를 빌드합니다.

## 사용

- **스캔**에서 물체의 위치와 영역을 정한 뒤 여러 방향에서 촬영합니다. 옆면 네 방향과 윗면의 진행률을 확인할 수 있습니다. 촬영이 완료되거나 부분 생성을 선택하면 앱에서 메시와 색상을 생성하고 저장합니다.
- **배치**에서 저장한 모델을 선택하고 바닥이나 상판을 지정합니다. 왼쪽 스틱으로 높이·좌우 위치를 바꾸고 오른쪽 스틱으로 회전합니다. Y로 자유 배치와 자동 높이 맞춤을 전환합니다.
- **테스트**에서 이전 기록을 확인하거나 X로 새 실험을 시작합니다. 같은 모델을 비보조 0 cm, 비보조 50 cm, 자동 0 cm, 자동 50 cm 순서로 배치합니다. 자동 조건에서는 모델을 바닥 원 가까이 옮기면 수직축에 붙고, 높이는 1 cm 단위로 움직입니다. 높이·수평 오차, 완료 시간, 조작 횟수는 기기에 CSV로 저장합니다.

## 소스

- [`TabletopStudy.cs`](UnityProject/Assets/RoomScan/Runtime/TabletopStudy.cs)에는 스캔·배치 화면과 실험 흐름이 있습니다.
- [`ObjectMeshFusion.cs`](UnityProject/Assets/RoomScan/Runtime/ObjectMeshFusion.cs)와 [`ObjectColorTexture.cs`](UnityProject/Assets/RoomScan/Runtime/ObjectColorTexture.cs)는 저장용 메시와 텍스처를 생성합니다.
- [`TabletopGeometry.cs`](UnityProject/Assets/RoomScan/Runtime/TabletopGeometry.cs)와 [`TabletopValidation.cs`](UnityProject/Assets/RoomScan/Editor/TabletopValidation.cs)에는 배치 기하와 자동 검사가 있습니다.

## 라이선스

프로젝트 코드는 [MIT License](LICENSE)를 따릅니다. 글꼴과 SDK의 라이선스, 참고 구현은 [제3자 고지](THIRD_PARTY_NOTICES.md)에 정리했습니다.
