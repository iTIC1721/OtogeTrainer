# 서드파티 구성요소

[D-6](DECISIONS.md#d-6-라이선스--공개-방침)에 따라 **의존성을 추가할 때마다 이 문서를 갱신한다.** 나중에 소급 정리하는 것이 훨씬 비싸다.

- **갱신**: 2026-12-23
- **배포 상태**: GPL-3.0 으로 공개 배포 중. 배포본에 들어가는 고지는 `THIRD-PARTY-NOTICES.md` 이며, 버전을 바꾸면 **두 문서를 함께** 고친다.

## 앱과 함께 배포되는 것

| 구성요소 | 버전 | 라이선스 | 용도 | 비고 |
|---|---|---|---|---|
| **libmpv** (`libmpv-2.dll`) | v0.41.0-1023-g69e63f425 | ⚠ **GPL 구성** (2026-10-20 확인) | 재생 엔진 | 아래 참고 |
| .NET 10 런타임 | 10.0 | MIT | 런타임 | self-contained 배포 시 동봉 |
| Microsoft.Data.Sqlite | 10.0.16 | MIT | 라이브러리 DB | |
| SQLitePCLRaw (bundle_e_sqlite3) | 2.1.14 (전이 의존) | Apache-2.0 | SQLite 바인딩 | |
| SQLite (`e_sqlite3.dll`) | 번들 | Public Domain | DB 엔진 | |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | MVVM 소스 생성기 | |

## 개발 · 검증에만 쓰는 것 (배포하지 않음)

| 구성요소 | 라이선스 | 용도 |
|---|---|---|
| xUnit · xunit.runner.visualstudio | Apache-2.0 | 단위 테스트 |
| Microsoft.NET.Test.Sdk | MIT | 테스트 실행 |
| ffmpeg 9.0.1 (gyan.dev full build) | GPLv3 | 검증 클립 생성 (`tools/make-test-clips.sh`) — 앱에 포함되지 않음 |

## libmpv 라이선스

현재 사용 중인 빌드: shinchiro/mpv-winbuild-cmake 릴리스 `20260903`, `mpv-dev-x86_64-20260903-git-69e63f425a.7z`

- **확인 결과: GPL 구성이다** (2026-10-20). DLL 안에 GPL 전용 라이브러리가 정적 링크되어 있다.
  - **x264**(`x264 - core` 문자열), **x265**(`x265_10bit…` 심볼) — 둘 다 GPLv2+. FFmpeg 은 `--enable-gpl` 일 때만 이 둘을 링크한다.
  - **rubberband** 흔적(`librubberband` 문자열)도 있다 — GPLv2+. x264 · x265 만으로도 결론은 같다.
  - 확인 방법: DLL 문자열 검색. 이 앱은 디코딩만 하므로 위 셋 모두 실제로 쓰지 않는다 — 들어 있을 뿐이다.
- **앱을 GPL-3.0 으로 공개**해 해결했다 ([D-6](DECISIONS.md#d-6-라이선스--공개-방침)). 배포자는 대응 소스도 제공해야 하므로 릴리스마다 `tools/bundle-libmpv-source.ps1` 로 묶어 올린다.
- 엔진은 `IMediaEngine` 뒤에 있으므로 교체 시 앱 코드는 바뀌지 않는다.
