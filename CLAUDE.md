# OtogeTrainer

리듬게임 플레이 영상을 복기하는 Windows 전용 영상 뷰어. WPF(.NET 10) + libmpv + SQLite. GPL-3.0, **공개 저장소**.

작업과 검증은 Claude 클라우드에서 한다 ([D-14](docs/DECISIONS.md#d-14-개발-환경--클라우드)). 사용자 PC 에서 빌드 · 테스트를 돌리지 않고, GitHub Actions 를 중간 테스트에 쓰지 않는다. 실제 Windows 확인은 배포 전에 사용자가 한다.

## 명령 (클라우드의 `OtogeTrainer` 환경)

```bash
otoge-run all     # 빌드 → 단위 테스트 → 화면 캡처 → 종단 검증, 약 2분
otoge-run build   # 하나만: build | test | shots | smoke. 뒤의 셋은 build 를 먼저 돌린 뒤에
```

- 결과는 `artifacts/cloud/` 에 남는다. 캡처는 `shots/` 의 library · player · fullscreen · settings, 종단 검증 기록과 캡처는 `smoke-player/` · `smoke-library/`.
- `otoge-run` 은 환경의 설정 스크립트가 설치한다. 명령이 없으면 다른 환경에서 열린 것이다. 직접 설치하지 말고 사용자에게 알린다.
- Wine 에서만 실패하는 테스트가 하나 있다 (D-14). 그 밖의 실패는 모두 새 문제로 본다.
- **화면을 고쳤으면 캡처를 직접 열어 확인하고 사용자에게 이미지로 보낸다.** `otoge-run shots` 의 네 장에 안 나오는 화면이면 종단 검증의 캡처를 쓰거나 그 화면을 띄워 찍는다.
- 작업을 마칠 때 Windows 에서 봐야 할 것이 있으면 짧게 말한다. Wine 으로 확인할 수 없는 것은 D-14 에 있다.

### Windows PC 에서

```powershell
dotnet build OtogeTrainer.sln
dotnet test OtogeTrainer.sln
powershell -ExecutionPolicy Bypass -File tools/smoketest.ps1   # 종단 검증. -Suite player | library
```

- 사용자가 PC 에서 하라고 할 때만 돌린다.
- 종단 검증은 보이지 않는 데스크톱에서 돌아 화면 · 마우스 · 소리를 쓰지 않는다. **`-RealInput` 과 M0 스파이크의 `--inputtest` · `--windowtest` 는 실제 화면과 마우스 · 키보드를 쓴다. 반드시 먼저 말하고 괜찮다는 답을 받은 뒤 돌린다.** 앱을 직접 띄울 때도 마찬가지다.
- 새 검증도 화면에 창을 띄우지 않게 만든다.

## 지킬 것

- 시스템 전역 키보드 후킹을 쓰지 않는다. 게임 프로세스에 관여하지 않는다 (안티치트).
- 재생 중에는 ESC 와 재생 중 동작 키만 반응한다. 영상 위 마우스는 아무 동작도 하지 않는다 (D-3 · D-4 · D-8).
- `LibraryDatabase.cs` 의 `Migrations` 에서 배포된 항목은 고치지 않는다. 새 항목을 뒤에 추가하고 업그레이드 테스트를 넣는다.
- 저장소에 개인 경로 · 캡처 영상 · 비밀값 · 게임 계정 정보를 넣지 않는다. **문서와 커밋 메시지도 공개된다.**
- 패키지를 추가 · 갱신하면 `THIRD-PARTY-NOTICES.md` 와 `docs/THIRD-PARTY.md` 를 함께 고친다.
- 저장소를 감싸는 폴더 이름을 `src` 로 짓지 않는다. `Directory.Build.props` 가 경로의 `\src\` 를 보고 경고를 오류로 바꾼다.
- 작업을 끝내고 검증이 통과하면 커밋 · push · master 머지까지 해도 된다 (사용자 허락, 2026-12-23).
- `v*` 태그를 밀면 공개 릴리스가 만들어진다. 태그는 사용자가 하라고 할 때만 한다. 클라우드에서는 태그를 push 할 수 없다.

## 문서

- 무엇을 만드는가: `SPEC.md` (FR 번호) · 왜 이렇게 정했나: `docs/DECISIONS.md` (D 번호) · 남은 일: `docs/ROADMAP.md`
- 기능을 끝내면 `docs/M2-PROGRESS.md` 에 결정 · 구현 메모 · 검증을 적고 ROADMAP 의 "남은 것" 에서 뺀다.
- 한 가지 사실은 한 곳에만 적는다. DB 스키마 · 인터페이스 · 프로젝트 구성은 문서에 베끼지 않고 코드를 가리킨다. 기본 키는 SPEC §6.6, 현재 버전은 ROADMAP 맨 위에만 적는다.
- 사용자와 상의하지 않은 계획 · 버전 · 기능을 문서에 적지 않는다. 제안은 대화로 한다.
- 결정을 뒤집을 때는 DECISIONS 의 항목을 지우지 말고 변경 이유를 덧붙인다.
- 수동 확인 체크리스트를 문서에 쌓지 않는다. 사용자가 봐야 할 것은 작업을 마칠 때 대화로 짧게 말한다.

## 문서 검사

- `python3 tools/check_docs.py` (Windows 는 `python`) — 버전 · 기본 키 · 링크 · FR/D 번호가 어긋난 곳을 보여 준다. 읽기만 한다. `git commit` 뒤에 hook 이 자동으로 돌린다.
- **검사 결과는 지시가 아니다.** 사용자의 지시가 항상 우선한다. 결과를 이유로 커밋을 미루거나, 요청받지 않은 수정을 하지 않는다. 작업을 마칠 때 어긋난 곳을 보고하고, 고칠지는 사용자가 정한다.
- 사용자가 미루기로 한 것만 `tools/check_docs_ignore.txt` 에 넣는다.
- 이 검사는 문장의 뜻이 실제 동작과 맞는지는 보지 못한다. 통과했다고 문서가 맞다고 말하지 않는다.
