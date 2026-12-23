# OtogeTrainer

플레이 영상을 보면서 복기하고 연습할 수 있는 PC 리듬게임용 동영상 플레이어입니다.

<img src="assets/screenshots/library.png" alt="메인 화면" width="820">

<img src="assets/screenshots/djmax-respect-v.png" alt="재생 화면" width="408"> <img src="assets/screenshots/in-falsus.png" alt="재생 화면" width="408">

## 다운로드

[최신 버전 다운로드](https://github.com/iTIC1721/OtogeTrainer/releases/latest)

Windows 10 (1809 이상), Windows 11 64비트를 지원합니다.

## 주요 기능

### 재생 중 단축키 제한

재생 중에는 지정한 단축키만 작동합니다. 영상을 보면서 키보드를 눌러도 재생이 멈추지 않습니다.

<img src="assets/screenshots/feature-keys.png" alt="재생 중 사용할 수 있는 단축키" width="640">

### 5초 이동, 프레임 이동

5초 또는 한 프레임씩 이동할 수 있습니다. 0.5배속에서는 5초 대신 2.5초씩 이동합니다.

<img src="assets/screenshots/feature-seek.png" alt="5초 이동 버튼과 프레임 이동 버튼" width="640">

### 재생 속도, 싱크 조절

재생 속도는 0.1배속부터 4배속까지, 싱크는 1ms 단위로 조절할 수 있습니다.

<img src="assets/screenshots/feature-speed-sync.png" alt="재생 속도 버튼과 싱크 버튼" width="640">

### 북마크

영상마다 북마크를 5개까지 저장할 수 있습니다. `F6`과 `F7`로 이전 북마크나 다음 북마크로 이동합니다.

<img src="assets/screenshots/feature-bookmark.png" alt="북마크 버튼" width="640">

### 이어보기

영상을 다시 열면 마지막으로 본 위치에서 일시정지된 상태로 열립니다.

### 녹화 폴더 자동 추가

녹화 폴더를 등록하면 새 영상이 자동으로 추가됩니다.

## 단축키

| 단축키 | 기능 |
|---|---|
| `ESC` | 일시정지 |
| `F1` / `F4` | 5초 뒤로 / 앞으로 (1배속 기준) |
| `F2` / `F3` | 이전 프레임 / 다음 프레임 |
| `F5` | 재생 / 일시정지 |
| `F6` / `F7` | 이전 북마크 / 다음 북마크 |
| `F11` | 전체화면 |

`ESC`를 제외한 단축키는 설정에서 변경할 수 있습니다.

## 빌드 방법

.NET 10 SDK를 설치한 후 아래 명령어를 실행합니다.

```powershell
powershell -ExecutionPolicy Bypass -File tools/fetch-libmpv.ps1
dotnet run --project src/OtogeTrainer.App
```

## 라이선스

이 프로젝트는 [GPL-3.0-or-later](LICENSE) 라이선스를 따릅니다.

사용한 오픈소스 라이브러리는 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)에서 확인할 수 있습니다.

스크린샷에 나온 게임의 저작권은 각 게임사에 있습니다.
