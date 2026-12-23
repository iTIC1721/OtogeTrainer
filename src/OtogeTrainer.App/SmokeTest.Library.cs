using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using OtogeTrainer.Core.Playback;
using OtogeTrainer.Data;

namespace OtogeTrainer.App;

internal sealed partial class SmokeTest
{
    /// <summary>라이브러리 묶음 — 녹화 폴더 · 검색 · 태그 · 프리셋 · 디렉토리 · 제거.</summary>
    private async Task LibrarySuiteAsync()
    {
        // 기록이 있는 영상 한 편에서 시작한다 (북마크 · 오프셋 · 재생 기록)
        await shell.OpenPathAsync(clip);
        await WaitUntil(() => player.HasVideo);
        player.AdjustOffset(33);
        await SeekAndSettle(12.0);
        player.SaveSlot(1);
        await shell.BackToLibraryAsync();
        Check(shell.Library.Videos.Count == 1 && shell.Library.Videos[0].BookmarkText == "북마크 1", "준비: 기록이 있는 영상 1편");

        // ── 9. 실패 경로 ────────────────────────────────────────────────
        Emit("");
        Emit("9. 열 수 없는 파일");
        var junk = Path.Combine(paths.DataDirectory, "not-a-video.mp4");
        await File.WriteAllBytesAsync(junk, Encoding.ASCII.GetBytes(new string('x', 4096)));
        await shell.OpenPathAsync(junk);

        Check(shell.IsLibraryScreen, "라이브러리로 돌아옴 (검은 화면에 두지 않음)");
        Check(!string.IsNullOrEmpty(shell.Notice), "오류 안내 표시", shell.Notice?.Split('\n')[0] ?? "");
        await shell.Library.RefreshAsync();
        Check(shell.Library.Videos.All(v => v.Path != junk), "열리지 않는 파일은 목록에 남지 않음",
              $"{shell.Library.Videos.Count}건");

        // ── 9-2. 폴더 · 검색 · 태그 · 폴더 오프셋 ─────────────────────────
        Emit("");
        Emit("9-2. 녹화 폴더 · 검색 · 태그 · 오프셋 프리셋 (FR-104 / 106 / 107 · D-9)");
        shell.Notice = null;
        var assetDir = Path.GetDirectoryName(clip)!;
        var assetCount = Directory.EnumerateFiles(assetDir).Count(Core.Library.VideoFiles.IsVideo);
        var folderLib = new SqliteVideoLibrary(new LibraryDatabase(paths.DatabasePath));
        var foldersVm = new Library.FoldersViewModel(folderLib);
        await foldersVm.LoadAsync();
        await foldersVm.AddPathAsync(assetDir);
        await shell.Library.ScanFoldersAsync();

        Check(shell.Library.Videos.Count == assetCount && shell.Library.FolderCount == 1,
              "폴더 등록 → 스캔으로 영상이 모두 올라옴", $"{shell.Library.Videos.Count}/{assetCount}");
        Check(shell.Library.Sort == Core.Library.VideoSort.RecentlyAdded && shell.Library.Videos[^1].Path == clip,
              "기본 정렬: 나중에 추가한 영상이 먼저",
              Path.GetFileName(shell.Library.Videos[0].Path));
        await shell.Library.ScanFoldersAsync();
        Check(shell.Library.Videos.Count == assetCount && shell.Library.ScanStatus is null,
              "다시 스캔해도 중복 없음", shell.Library.ScanStatus ?? "");

        shell.Library.SearchText = "avsync";
        await WaitUntil(() => shell.Library.Videos.Count == 1);
        Check(shell.Library.Videos.Count == 1 && shell.Library.Videos[0].Title.Contains("avsync"),
              "검색 'avsync' → 1건", $"{shell.Library.Videos.Count}");

        await shell.Library.SetTagsAsync(shell.Library.Videos[0], ["싱크확인", " #연습중 "]);
        shell.Library.ClearFiltersCommand.Execute(null);
        await WaitUntil(() => shell.Library.Videos.Count == assetCount);
        Check(shell.Library.Tags.Select(t => t.Name).SequenceEqual(["싱크확인", "연습중"]),
              "태그 저장 · 칩 표시", string.Join(",", shell.Library.Tags.Select(t => t.Text)));

        shell.Library.SearchText = "연습";
        await WaitUntil(() => shell.Library.Videos.Count == 1);
        Check(shell.Library.Videos.Count == 1, "태그 이름으로도 검색됨", $"{shell.Library.Videos.Count}");
        shell.Library.ClearFiltersCommand.Execute(null);
        await WaitUntil(() => shell.Library.Videos.Count == assetCount);

        shell.Library.ToggleTagCommand.Execute(shell.Library.Tags[0]);
        await WaitUntil(() => shell.Library.Videos.Count == 1);
        Check(shell.Library.Videos.Count == 1 && shell.Library.SelectedTag == "싱크확인" && shell.Library.Tags[0].IsSelected,
              "태그 칩으로 거르기", $"{shell.Library.Videos.Count}");
        shell.Library.ToggleTagCommand.Execute(shell.Library.Tags[0]);
        await WaitUntil(() => shell.Library.Videos.Count == assetCount);
        Check(shell.Library.SelectedTag is null, "같은 칩을 다시 누르면 해제");

        shell.Library.Sort = Core.Library.VideoSort.Title;
        await WaitUntil(() => shell.Library.Videos[0].Title.StartsWith("avsync"));
        Check(shell.Library.Videos[0].Title.StartsWith("avsync") && shell.Library.Sorts[2].IsSelected,
              "제목 순 정렬", shell.Library.Videos[0].Title);

        await shell.Library.RefreshAsync();
        await CheckLayoutsAsync();
        var thirty = shell.Library.Videos.First(v => v.Title.StartsWith("frametest_30"));
        await Task.Delay(300);
        Capture(window, "m2-library.png");

        // 대화상자는 모달로 띄우면 검증이 멈추므로 Show 로 띄워 찍기만 한다
        var foldersWindow = new Library.FoldersWindow(new Library.FoldersViewModel(folderLib)) { Owner = window };
        foldersWindow.Show();
        await WaitUntil(() => foldersWindow.ViewModel.Folders.Count == 1);
        await Task.Delay(300);
        Capture(foldersWindow, "m2-folders.png");
        foldersWindow.Close();

        var tagged = shell.Library.Videos.First(v => v.TagList.Count > 0);
        var tagWindow = new Library.TagEditorWindow(tagged.Title, tagged.TagList, ["iidx", "싱크확인", "연습중"]) { Owner = window };
        tagWindow.Show();
        await Task.Delay(300);
        Capture(tagWindow, "m2-tags.png");
        tagWindow.Close();

        // ── 오프셋 프리셋 (D-9) ──
        var capturePreset = shell.OffsetPresets.Add("캡처보드 A", 50)!;
        await shell.Library.OpenVideoCommand.ExecuteAsync(thirty);
        await WaitUntil(() => player.HasVideo);
        Check(engine.AudioDelayMs == 0, "조정한 적 없는 영상은 0 (상속 없음)", $"{engine.AudioDelayMs}");
        player.ApplyOffsetPreset(capturePreset);
        Check(engine.AudioDelayMs == 50 && player.OffsetMs == 50, "프리셋 적용 → +50", $"{engine.AudioDelayMs}");
        player.AdjustOffset(-5);
        var added = player.AddCurrentOffsetAsPreset();
        Check(added is { OffsetMs: 45, Name: "프리셋 2" } && shell.OffsetPresets.Items.Count == 2,
              "지금 값을 프리셋으로 추가", $"{added?.Name} {added?.OffsetText}");
        capturePreset.OffsetMs = 60;
        Check(engine.AudioDelayMs == 45, "프리셋 값을 고쳐도 적용한 영상은 그대로 (복사)", $"{engine.AudioDelayMs}");
        await Task.Delay(300);
        Capture(window, "m2-player-offset.png");

        var presetSettings = new Settings.SettingsWindow(new Settings.SettingsViewModel(shell.KeyMap, shell.OffsetPresets)) { Owner = window };
        presetSettings.Show();
        await Task.Delay(400);
        Capture(presetSettings, "m2-settings-presets.png");
        presetSettings.Close();
        await shell.BackToLibraryAsync();

        await Task.Delay(ShellViewModel.AudioSaveDelay + TimeSpan.FromMilliseconds(400));
        var savedPresets = new Settings.SettingsStore(paths.SettingsPath).Load(out _).OffsetPresets.Items;
        Check(savedPresets.Count == 2 && savedPresets[0] is { Name: "캡처보드 A", OffsetMs: 60 } && savedPresets[1].OffsetMs == 45,
              "프리셋이 설정 파일에 저장", string.Join(", ", savedPresets.Select(p => $"{p.Name} {p.OffsetText}")));

        var thirtyRecord = (await folderLib.QueryAsync(new Core.Library.VideoQuery("frametest_30")))[0].Video;
        Check(thirtyRecord.AvOffsetMs == 45 && shell.Library.Videos.First(v => v.Title.StartsWith("frametest_30")).OffsetText == "+45 ms",
              "영상 오프셋은 DB · 카드에 반영", $"{thirtyRecord.AvOffsetMs}");

        await foldersVm.RemoveAsync(foldersVm.Folders[0]);
        await shell.Library.RefreshAsync();
        // 재생한 두 편(60 · 30)과 태그 붙은 avsync 는 남고, 손대지 않은 나머지(59.94 · TS)만 빠진다
        Check(shell.Library.Videos.Count == 3 && shell.Library.FolderCount == 0,
              "폴더 해제 → 손대지 않은 영상만 빠짐", $"{shell.Library.Videos.Count}/{assetCount}");

        // ── 9-3. 디렉토리 (D-10) ────────────────────────────────────────
        Emit("");
        Emit("9-3. 디렉토리 — 파일 위치와 무관한 앱 안의 분류 (D-10)");
        var lib = shell.Library;
        shell.Notice = null;
        Check(lib.Breadcrumbs.Count == 1 && !lib.CanGoUp && lib.Directories.Count == 0, "최상위: 경로는 '라이브러리' 하나");

        Check(lib.ValidateDirectoryName(null, "   ") is not null, "빈 이름은 입력 단계에서 막음");
        await lib.CreateDirectoryAsync("리듬게임");
        Check(lib.Directories.Count == 1 && lib.Directories[0].Name == "리듬게임", "디렉토리 만들기",
              string.Join(",", lib.Directories.Select(d => d.Name)));
        Check(lib.ValidateDirectoryName(null, "리듬게임") is not null, "같은 곳 같은 이름은 입력 단계에서 막음");

        lib.OpenDirectoryCommand.Execute(lib.Directories[0]);
        await WaitUntil(() => lib.Breadcrumbs.Count == 2);
        var gamesId = lib.CurrentDirectoryId;
        Check(lib.Breadcrumbs.Count == 2 && lib.IsDirectoryEmpty && lib.CanGoUp, "들어가면 경로 2단 · 빈 디렉토리 안내");
        await lib.CreateDirectoryAsync("IIDX");
        var iidxId = lib.Tree.All.First(d => d.Name == "IIDX").Id;
        Check(lib.Tree.Find(iidxId)?.ParentId == gamesId, "디렉토리 안에 디렉토리");

        await Press(Key.Back);
        await WaitUntil(() => lib.CurrentDirectoryId is null && lib.Directories.Count == 1);
        Check(lib.CurrentDirectoryId is null, "Backspace → 한 단계 위로");

        // 재생 중 동작 키로 지정해도 라이브러리에서는 원래 기능 그대로다
        lib.CurrentDirectoryId = gamesId;
        await WaitUntil(() => lib.Breadcrumbs.Count == 2);
        shell.KeyMap.Assign(OtogeTrainer.Input.PlaybackAction.JumpBack, Key.Back);
        await Press(Key.Back);
        Check(lib.CurrentDirectoryId is null, "Backspace 를 동작 키로 지정해도 한 단계 위로");
        shell.KeyMap.ResetToDefaults();
        lib.CurrentDirectoryId = null;
        await WaitUntil(() => lib.Directories.Count == 1);

        var clipCard = lib.Videos.First(v => v.Path == clip);
        await lib.MoveVideoAsync(clipCard.VideoId, iidxId);
        Check(lib.Videos.All(v => v.Path != clip) && lib.Directories[0].CountText == "영상 1 · 디렉토리 1",
              "영상을 IIDX 로 이동 → 최상위에서 빠지고 카드 수에 반영", lib.Directories[0].CountText);
        Check(File.Exists(clip), "실제 파일은 그대로");

        lib.SearchText = "frametest_60";
        await WaitUntil(() => lib.Videos.Count == 1);
        Check(lib.Videos.Count == 1 && lib.Videos[0].LocationText == "라이브러리 › 리듬게임 › IIDX" && lib.Directories.Count == 0,
              "최상위에서 검색하면 하위 디렉토리까지 · 위치 표시", lib.Videos.FirstOrDefault()?.LocationText ?? "");
        lib.ClearFiltersCommand.Execute(null);
        await WaitUntil(() => lib.Directories.Count == 1);

        lib.CurrentDirectoryId = iidxId;
        await WaitUntil(() => lib.Videos.Count == 1);
        Check(lib.Breadcrumbs.Select(b => b.Name).SequenceEqual(["라이브러리", "리듬게임", "IIDX"]) && lib.Videos[0].Path == clip,
              "IIDX 안에 옮긴 영상", string.Join(" › ", lib.Breadcrumbs.Select(b => b.Name)));
        await Task.Delay(300);
        Capture(window, "m2-directory-inside.png");

        await lib.OpenVideoCommand.ExecuteAsync(lib.Videos[0]);
        await WaitUntil(() => player.HasVideo);
        await shell.BackToLibraryAsync();
        Check(lib.CurrentDirectoryId == iidxId && lib.Videos.Count == 1, "영상을 보고 돌아오면 보던 디렉토리 그대로");

        lib.CurrentDirectoryId = gamesId;
        await WaitUntil(() => lib.Directories.Count == 1);
        await lib.RenameDirectoryAsync(lib.Directories[0], "beatmania IIDX");
        Check(lib.Directories[0].Name == "beatmania IIDX", "이름 바꾸기", lib.Directories[0].Name);

        var moved = await lib.MoveDirectoryAsync(gamesId!.Value, iidxId);
        Check(!moved && shell.Notice?.Contains("옮길 수 없") == true, "자기 안으로 옮기기는 막고 안내", shell.Notice ?? "");
        shell.Notice = null;

        // 녹화 폴더 → 새 영상을 넣을 디렉토리
        var inbox = Path.Combine(paths.DataDirectory, "rec-inbox");
        Directory.CreateDirectory(inbox);
        await File.WriteAllBytesAsync(Path.Combine(inbox, "new_capture.mp4"), Guid.NewGuid().ToByteArray().Concat(new byte[4096]).ToArray());
        var inboxFolder = await folderLib.AddFolderAsync(inbox);
        await folderLib.SetFolderTargetDirectoryAsync(inboxFolder.Id, iidxId);
        await lib.ScanFoldersAsync();
        var newCapture = (await folderLib.QueryAsync(new Core.Library.VideoQuery("new_capture")))[0].Video;
        Check(newCapture.DirectoryId == iidxId, "녹화 폴더에서 새로 찾은 영상 → 지정한 디렉토리로",
              lib.Tree.DisplayPath(newCapture.DirectoryId));

        var targetWindow = new Library.FoldersWindow(new Library.FoldersViewModel(folderLib)) { Owner = window };
        targetWindow.Show();
        await WaitUntil(() => targetWindow.ViewModel.Folders.Count == 1);
        await Task.Delay(300);
        Check(targetWindow.ViewModel.Folders[0].TargetText == "라이브러리 › 리듬게임 › beatmania IIDX",
              "녹화 폴더 창에 넣을 곳 표시", targetWindow.ViewModel.Folders[0].TargetText);
        Capture(targetWindow, "m2-folders-target.png");
        targetWindow.Close();

        var picker = new Library.DirectoryPickerWindow(
            "디렉토리로 이동", "어디로 옮길까요? 실제 파일 위치는 바뀌지 않습니다.", lib.Tree, iidxId) { Owner = window };
        picker.Show();
        await Task.Delay(400);
        Capture(picker, "m2-directory-picker.png");
        picker.Close();

        var prompt = new Library.NamePromptWindow(
            "새 디렉토리", "라이브러리 안에 만듭니다.", "리듬게임", n => lib.ValidateDirectoryName(null, n)) { Owner = window };
        prompt.Show();
        await Task.Delay(400);
        Capture(prompt, "m2-name-prompt.png");
        prompt.Close();

        lib.CurrentDirectoryId = null;
        await WaitUntil(() => lib.Breadcrumbs.Count == 1);
        await Task.Delay(300);
        Capture(window, "m2-directories.png");

        await lib.DeleteDirectoryAsync(lib.Directories.First(d => d.Name == "리듬게임"));
        Check(lib.Directories.Any(d => d.Name == "beatmania IIDX") && lib.Directories.All(d => d.Name != "리듬게임"),
              "디렉토리 삭제 → 안의 디렉토리가 위로 올라옴", string.Join(",", lib.Directories.Select(d => d.Name)));
        Check((await folderLib.GetAsync(clipCard.VideoId))?.DirectoryId == iidxId && File.Exists(clip),
              "영상 기록 · 파일은 그대로");

        // ── 9-4. 목록에서 제거 · 제외 목록 (FR-108) ─────────────────────
        Emit("");
        Emit("9-4. 목록에서 제거 · 제외 목록 (FR-108)");
        shell.Notice = null;
        var captureFile = Path.Combine(inbox, "new_capture.mp4");
        await lib.RemoveVideosAsync([newCapture.Id]);
        Check((await folderLib.QueryAsync(new Core.Library.VideoQuery("new_capture"))).Count == 0 && File.Exists(captureFile),
              "영상 하나 제거 → 목록에서 빠지고 파일은 그대로");
        Check(shell.Notice?.Contains("제거했습니다") == true, "제거 안내 표시", shell.Notice?.Split('.')[0] ?? "");

        await lib.ScanFoldersAsync();
        Check((await folderLib.QueryAsync(new Core.Library.VideoQuery("new_capture"))).Count == 0,
              "녹화 폴더를 다시 읽어도 올라오지 않음");

        var exclusionsVm = new Library.FoldersViewModel(folderLib);
        await exclusionsVm.LoadAsync();
        Check(exclusionsVm.ExcludedCount == 1, "녹화 폴더 창에 제외 수 표시", $"{exclusionsVm.ExcludedCount}");
        var exclusionsWindow = new Library.FoldersWindow(exclusionsVm) { Owner = window };
        exclusionsWindow.Show();
        await Task.Delay(400);
        Capture(exclusionsWindow, "m2-folders-excluded.png");
        exclusionsWindow.Close();

        await exclusionsVm.ClearExclusionsAsync();
        await lib.ScanFoldersAsync();
        var restored = await folderLib.QueryAsync(new Core.Library.VideoQuery("new_capture"));
        Check(exclusionsVm.ExcludedCount == 0 && restored.Count == 1 && restored[0].Video.DirectoryId == iidxId,
              "모두 다시 포함 → 다음 스캔에서 다시 올라옴 (넣을 곳 규칙대로)", $"{restored.Count}");

        lib.CurrentDirectoryId = null;
        await WaitUntil(() => lib.Breadcrumbs.Count == 1);
        var iidxCard = lib.Directories.First(d => d.Name == "beatmania IIDX");
        var inIidx = await lib.VideoIdsInAsync(iidxCard.Id);
        await lib.RemoveVideosAsync(inIidx);
        iidxCard = lib.Directories.First(d => d.Name == "beatmania IIDX");
        Check(inIidx.Count == 2 && iidxCard.VideoCount == 0 && await folderLib.GetExcludedCountAsync() == 2,
              "디렉토리 안 영상 모두 제거 → 디렉토리는 남음", $"{inIidx.Count}개 · {iidxCard.CountText}");

        await shell.OpenPathAsync(clip);
        await WaitUntil(() => player.HasVideo);
        Check(player.HasVideo && player.Slots.All(slot => !slot.IsSet) && engine.AudioDelayMs == 0,
              "제거한 파일을 직접 열면 다시 들어옴 (기록은 새로)", $"오프셋 {engine.AudioDelayMs}");
        await shell.BackToLibraryAsync();
        Check(lib.Videos.Any(v => v.Path == clip) && await folderLib.GetExcludedCountAsync() == 1,
              "최상위에 다시 보이고 제외 목록에서 빠짐");

        // ── 9-5. 목록 이어 읽기 ─────────────────────────────────────────
        Emit("");
        Emit("9-5. 영상이 많을 때 목록 이어 읽기");
        const int many = Library.LibraryViewModel.PageSize + 50;
        await using (var conn = await new LibraryDatabase(paths.DatabasePath).OpenAsync())
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText =
                $"WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < {many}) " +
                "INSERT INTO videos (fingerprint, path, title, file_size, added_at) " +
                "SELECT 'bulk:' || i, 'D:\\none\\' || i || '.mp4', 'bulk ' || i, 1, '2026-01-01T00:00:00Z' FROM n;";
            await cmd.ExecuteNonQueryAsync();
        }
        lib.SearchText = "bulk";
        await WaitUntil(() => lib.ListHeader.Contains($"{many}"));
        await Task.Delay(300);
        Check(lib.Videos.Count == Library.LibraryViewModel.PageSize && lib.HasMore, "처음에는 한 묶음만 · 제목에는 전체 수",
              $"{lib.Videos.Count} · {lib.ListHeader}");
        window.LibraryList.ScrollToEnd();
        await WaitUntil(() => lib.Videos.Count == many);
        Check(lib.Videos.Count == many && !lib.HasMore, "끝까지 내리면 나머지가 이어짐", $"{lib.Videos.Count}/{many}");

        // ── 9-6. 여러 개 골라 옮기기 (D-11) ─────────────────────────────
        Emit("");
        Emit("9-6. 여러 영상을 골라 한꺼번에 옮기기 (D-11)");
        Capture(window, "m3-library-scrolled.png");
        window.LibraryList.ScrollToTop();
        await Task.Delay(300);
        System.Windows.Controls.Button Named(int card, string name)
            => Descendants<System.Windows.Controls.Button>(window.LibraryList)
                .First(b => b.Name == name && ReferenceEquals(b.DataContext, lib.Videos[card]));
        void Click(int card, string name)
            => Named(card, name).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

        Click(0, "SelectBox");
        Check(lib.SelectedCount == 1 && lib.Videos[0].IsSelected && shell.IsLibraryScreen, "카드의 체크 → 고르기 (열리지 않음)", lib.SelectionText);
        Click(2, "CardButton");
        Check(lib.SelectedCount == 2 && shell.IsLibraryScreen, "고르는 중에는 카드 클릭도 고르기", lib.SelectionText);
        await Task.Delay(300);
        Check(Named(1, "SelectBox").IsVisible, "고르는 중에는 모든 카드에 체크가 보임");
        Capture(window, "m2-selection.png");

        await Press(Key.Escape);
        Check(!lib.HasSelection, "ESC → 선택 해제");

        await lib.SelectAllCommand.ExecuteAsync(null);
        var target = lib.Tree.All.First(d => d.Name == "beatmania IIDX").Id;
        await lib.MoveCardAsync(lib.Videos[0], target);
        Check((await lib.VideoIdsInAsync(target)).Count == many && !lib.HasSelection, "모두 선택 → 고른 카드 하나를 옮기면 전부 이동",
              $"{(await lib.VideoIdsInAsync(target)).Count}/{many}");
    }

    /// <summary>정렬 메뉴와 보기 방식 세 가지. 끝나면 큰 카드로 되돌린다. (D-13)</summary>
    private async Task CheckLayoutsAsync()
    {
        var lib = shell.Library;
        var view = Descendants<Library.LibraryView>(window).First();
        await lib.CreateDirectoryAsync("보기 확인");
        async Task Sql(string sql)
        {
            await using var conn = await new LibraryDatabase(paths.DatabasePath).OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            await cmd.ExecuteNonQueryAsync();
        }
        await Sql("INSERT INTO videos (fingerprint, path, title, file_size, added_at) " +
                  "VALUES ('long:1', 'D:\\none\\long.mp4', 'DJMAX RESPECT V 2026-12-22 20-04-30', 1, '2026-01-01T00:00:00Z');");
        await lib.RefreshAsync();

        var menu = view.OpenSortMenu()!;
        await Task.Delay(300);
        Check(menu.IsOpen && menu.Items.Cast<System.Windows.Controls.MenuItem>().Single(m => m.IsChecked).Header as string == lib.SortLabel,
              "정렬 드롭다운: 지금 정렬에 체크", lib.SortLabel);
        CaptureElement(menu, "m4-sort-menu.png");
        menu.IsOpen = false;

        System.Windows.Controls.Button Card(int i) => Descendants<System.Windows.Controls.Button>(window.LibraryList)
            .First(b => b.Name == "CardButton" && ReferenceEquals(b.DataContext, lib.Videos[i]));
        double large = Card(0).ActualWidth;

        foreach (var option in new[] { lib.Layouts[1], lib.Layouts[2] })
        {
            var button = Descendants<System.Windows.Controls.Button>(view)
                .First(b => b.Name == "LayoutButton" && ReferenceEquals(b.DataContext, option));
            button.Command.Execute(button.CommandParameter);
            await Task.Delay(300);
            var isList = option.Layout == Library.LibraryLayout.List;
            Check(lib.Layout == option.Layout && option.IsSelected
                  && (isList ? Card(0).ActualHeight == 48 && Card(0).ActualWidth > 800 : Card(0).ActualWidth < large),
                  $"보기 방식: {option.Label}", $"{Card(0).ActualWidth:0}×{Card(0).ActualHeight:0}");
            if (!isList)
            {
                var title = Descendants<System.Windows.Controls.TextBlock>(window.LibraryList)
                    .First(t => t.Name == "CardTitle" && t.Text.StartsWith("DJMAX"));
                Check(title.ActualHeight == 36, "작은 카드의 긴 제목은 두 줄", $"{title.ActualHeight:0}");
            }
            Capture(window, $"m4-layout-{option.Layout}.png");
            window.LibraryList.ScrollToEnd();
            await Task.Delay(200);
            Capture(window, $"m4-layout-{option.Layout}-end.png");

            var (w, h) = (window.Width, window.Height);
            (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
            await Task.Delay(300);
            Capture(window, $"m4-layout-{option.Layout}-min.png");
            (window.Width, window.Height) = (w, h);
            await Task.Delay(200);
        }

        await Task.Delay(ShellViewModel.AudioSaveDelay + TimeSpan.FromMilliseconds(400));
        var saved = new Settings.SettingsStore(paths.SettingsPath).Load(out _);
        Check(saved.LibraryLayout == Library.LibraryLayout.List && saved.LibrarySort == lib.Sort,
              "정렬 · 보기 방식이 설정 파일에 저장", $"{saved.LibrarySort} · {saved.LibraryLayout}");

        lib.Layout = Library.LibraryLayout.Large;
        await Sql("DELETE FROM videos WHERE fingerprint = 'long:1';");
        await lib.DeleteDirectoryAsync(lib.Directories.Single());
        window.LibraryList.ScrollToTop();
        await Task.Delay(300);
        Check(Card(0).ActualWidth == large, "큰 카드로 되돌아옴");
    }
}
