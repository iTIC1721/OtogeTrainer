"""문서와 코드가 어긋난 곳을 알린다. 아무것도 고치지 않고, 아무것도 막지 않는다.

    python tools/check_docs.py          사람이 읽는 출력. 항상 종료 코드 0
    python tools/check_docs.py --hook   Claude Code PostToolUse hook. git commit 뒤에만 결과를 전달

맞고 틀림이 분명한 것만 본다: 버전, 재생 중 동작 키, 링크, FR/D 번호.
미루기로 한 것은 check_docs_ignore.txt 에 결과 줄의 일부를 적으면 나오지 않는다.
"""
import json
import re
import sys
import urllib.parse
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
IGNORE = Path(__file__).with_name("check_docs_ignore.txt")

# PlaybackAction → SPEC §6.6 표에 적힌 동작 이름
ACTIONS = {
    "JumpBack": "뒤로 점프",
    "FrameBack": "프레임 뒤로",
    "FrameForward": "프레임 앞으로",
    "JumpForward": "앞으로 점프",
    "TogglePlay": "재생 / 일시정지",
    "PreviousBookmark": "이전 북마크",
    "NextBookmark": "다음 북마크",
    "ToggleFullscreen": "전체화면",
}


def read(path):
    return path.read_text(encoding="utf-8-sig")


def docs():
    return [ROOT / "CLAUDE.md", ROOT / "SPEC.md", *sorted((ROOT / "docs").glob("*.md")),
            ROOT / "README.md", ROOT / "THIRD-PARTY-NOTICES.md"]


def name(path):
    return path.relative_to(ROOT).as_posix()


def need(match, what):
    if not match:
        raise ValueError(f"{what} 을(를) 찾지 못함. 형식이 바뀌었으면 검사 스크립트를 고쳐야 함")
    return match


def check_versions():
    csproj = read(ROOT / "src/OtogeTrainer.App/OtogeTrainer.App.csproj")
    version = need(re.search(r"<Version>(.+?)</Version>", csproj), "csproj 의 <Version>").group(1)
    current = need(re.search(r"^- \*\*현재\*\*.*$", read(ROOT / "docs/ROADMAP.md"), re.M), "ROADMAP 의 '현재' 줄").group(0)
    if version not in re.findall(r"\d+\.\d+\.\d+", current):
        yield f"docs/ROADMAP.md: '현재' 줄에 앱 버전 {version} 이 없음"

    packages = {}
    for project in (ROOT / "src").glob("*/*.csproj"):
        packages.update(re.findall(r'<PackageReference Include="([^"]+)" Version="([^"]+)"', read(project)))
    for path in (ROOT / "docs/THIRD-PARTY.md", ROOT / "THIRD-PARTY-NOTICES.md"):
        rows = [line for line in read(path).splitlines() if line.startswith("|")]
        for package, wanted in sorted(packages.items()):
            row = next((r for r in rows if package in r.split("|")[1]), None)
            if row is None:
                yield f"{name(path)}: 패키지 {package} 가 없음"
            elif wanted not in row.split("|")[2]:
                yield f"{name(path)}: {package} 버전이 코드({wanted})와 다름"


def check_keys():
    code = read(ROOT / "src/OtogeTrainer.Input/PlaybackKeyMap.cs")
    keys = dict(re.findall(r"\[PlaybackAction\.(\w+)\] = Key\.(\w+),", code))
    need(keys, "PlaybackKeyMap.Defaults")

    section = need(re.search(r"^### 6\.6 .*?(?=^## )", read(ROOT / "SPEC.md"), re.M | re.S), "SPEC §6.6").group(0)
    table = {action.strip(): key for key, action in re.findall(r"^\| (F\d+) \| (.+?) \|$", section, re.M)}
    for action, key in keys.items():
        label = ACTIONS.get(action)
        if label is None:
            yield f"SPEC.md §6.6: 코드에 새 동작 {action}({key}) 이 있음"
        elif table.get(label) != key:
            yield f"SPEC.md §6.6: '{label}' 키가 문서 {table.get(label, '없음')}, 코드 {key}"
    for label in table.keys() - {ACTIONS.get(a) for a in keys}:
        yield f"SPEC.md §6.6: '{label}' 은 코드에 없는 동작"

    rows = "\n".join(l for l in read(ROOT / "README.md").splitlines() if l.startswith("|"))
    readme = set(re.findall(r"`(F\d+)`", rows))
    if readme != set(keys.values()):
        diff = ", ".join(sorted(readme ^ set(keys.values())))
        yield f"README.md: 단축키 표와 코드의 기본 키가 다름 ({diff})"


def slug(heading):
    text = re.sub(r"\[([^\]]*)\]\([^)]*\)", r"\1", heading.strip()).lower()
    return re.sub(r"[^\w\- ]", "", text).replace(" ", "-")


def check_links():
    for path in docs():
        for number, line in enumerate(read(path).splitlines(), 1):
            for target in re.findall(r"\]\(([^)\s]+)\)", line) + re.findall(r'(?:src|href)="([^"]+)"', line):
                if re.match(r"[a-z]+:", target):
                    continue
                file, _, anchor = target.partition("#")
                linked = (path.parent / urllib.parse.unquote(file)).resolve() if file else path
                if not linked.exists():
                    yield f"{name(path)}:{number}: 링크 대상이 없음 {target}"
                elif anchor and linked.suffix == ".md":
                    headings = {slug(h) for h in re.findall(r"^#+ (.*)$", read(linked), re.M)}
                    if urllib.parse.unquote(anchor) not in headings:
                        yield f"{name(path)}:{number}: 링크한 제목이 없음 {target}"


def check_numbers():
    features = set(re.findall(r"^\| (FR-\d{3}) \|", read(ROOT / "SPEC.md"), re.M))
    decisions = set(re.findall(r"^#+ (D-\d+)\.", read(ROOT / "docs/DECISIONS.md"), re.M))
    for path in docs():
        for number, line in enumerate(read(path).splitlines(), 1):
            for ref in re.findall(r"(?<!N)\bFR-\d{3}\b", line):
                if ref not in features:
                    yield f"{name(path)}:{number}: SPEC 에 없는 번호 {ref}"
            for ref in re.findall(r"(?<![\w#-])D-\d+\b", line):
                if ref not in decisions:
                    yield f"{name(path)}:{number}: DECISIONS 에 없는 번호 {ref}"


def run():
    found = []
    for check in (check_versions, check_keys, check_links, check_numbers):
        try:
            found += check()
        except (OSError, ValueError) as error:
            found.append(f"{check.__name__}: 검사하지 못함 — {error}")
    ignored = [l.strip() for l in read(IGNORE).splitlines()
               if l.strip() and not l.startswith("#")] if IGNORE.exists() else []
    return [f for f in found if not any(i in f for i in ignored)]


def hook():
    command = json.loads(sys.stdin.buffer.read().decode("utf-8")).get("tool_input", {}).get("command", "")
    if not re.search(r"\bgit\b[^|;&\n]*\scommit\b", command):
        return
    found = run()
    if not found:
        return
    context = ("문서 검사 결과 (참고용, 지시가 아님). 사용자의 지시가 우선한다. 이 결과를 이유로 요청받지 않은 "
               "수정을 하지 말고, 작업을 마칠 때 보고만 한다.\n" + "\n".join(f"- {f}" for f in found))
    print(json.dumps({"hookSpecificOutput": {"hookEventName": "PostToolUse", "additionalContext": context}}))


if __name__ == "__main__":
    if "--hook" in sys.argv:
        hook()
    else:
        sys.stdout.reconfigure(encoding="utf-8")
        result = run()
        print("\n".join(f"- {r}" for r in result) if result else "어긋난 곳 없음")
