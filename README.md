# OtogeTrainer

리듬게임 연습용 영상 플레이어

[다운로드](https://github.com/iTIC1721/OtogeTrainer/releases/latest) | Windows 10 (1809 이상), 11

<img src="assets/screenshots/library.png" width="820">

| DJMAX RESPECT V | EZ2ON REBOOT : R | In Falsus |
|:---:|:---:|:---:|
| <img src="assets/screenshots/djmax-respect-v.png"> | <img src="assets/screenshots/ez2on.png"> | <img src="assets/screenshots/in-falsus.png"> |

## 기능

- 재생 중 키 입력 차단
- 배속 0.1 ~ 4.0
- 프레임 이동
- 북마크
- 싱크 조절
- 이어보기
- 녹화 폴더 자동 추가

## 단축키

| 키 | 동작 |
|---|---|
| `ESC` | 일시정지 |
| `F1` / `F4` | 뒤로 / 앞으로 점프 |
| `F2` / `F3` | 이전 / 다음 프레임 |
| `F5` | 재생 / 일시정지 |
| `F6` / `F7` | 이전 / 다음 북마크 |
| `F11` | 전체화면 |

`ESC` 외 변경 가능

## 빌드

.NET 10 SDK

```powershell
powershell -ExecutionPolicy Bypass -File tools/fetch-libmpv.ps1
dotnet run --project src/OtogeTrainer.App
```

## 라이선스

[GPL-3.0-or-later](LICENSE), [서드파티 고지](THIRD-PARTY-NOTICES.md)
