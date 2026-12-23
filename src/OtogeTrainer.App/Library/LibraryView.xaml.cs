using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace OtogeTrainer.App.Library;

public partial class LibraryView : UserControl
{
    /// <summary>직접 그리는 제목 줄 높이. 목록 머리가 여기까지 올라오면 멈춘다.</summary>
    private const double BarHeight = 44;

    /// <summary>큰 영상이 있을 때 · 없을 때 목록 머리의 처음 위치.</summary>
    private const double HeaderTopWithHero = 398;
    private const double HeaderTopAlone = 60;

    public LibraryView()
    {
        InitializeComponent();
        Header.SizeChanged += (_, _) => LayoutHeader();
        // 스크롤 막대가 창 닫기 버튼 아래에서 시작하게 한다
        ListScroll.Loaded += (_, _) =>
        {
            if (ListScroll.Template.FindName("PART_VerticalScrollBar", ListScroll) is FrameworkElement scrollBar)
                scrollBar.Margin = new Thickness(0, BarHeight, 0, 0);
        };
        SizeChanged += (_, _) => IsNarrow = ActualWidth < NarrowWidth;
        Header.MouseWheel += (_, e) => ListScroll.ScrollToVerticalOffset(ListScroll.VerticalOffset - e.Delta);
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is LibraryViewModel old) old.PropertyChanged -= OnViewModelChanged;
            if (e.NewValue is LibraryViewModel vm) vm.PropertyChanged += OnViewModelChanged;
            LayoutHeader();
            ApplyLayoutToNewDirectory();
        };
    }

    // ── 정렬 · 보기 방식 (D-13) ──────────────────────────────────────────────

    /// <summary>이보다 좁으면 목록 보기에서 태그 칸을 뺀다. 제목이 먼저다.</summary>
    private const double NarrowWidth = 1100;

    public static readonly DependencyProperty IsNarrowProperty =
        DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(LibraryView));

    public bool IsNarrow { get => (bool)GetValue(IsNarrowProperty); private set => SetValue(IsNarrowProperty, value); }

    private void OnSortButtonClick(object sender, RoutedEventArgs e) => OpenSortMenu();

    internal ContextMenu? OpenSortMenu()
    {
        if (DataContext is not LibraryViewModel vm) return null;

        var menu = new ContextMenu { PlacementTarget = SortButton, Placement = PlacementMode.Bottom, VerticalOffset = 6 };
        foreach (var option in vm.Sorts)
        {
            menu.Items.Add(new MenuItem
            {
                Header = option.Label, IsChecked = option.IsSelected, Command = vm.SelectSortCommand, CommandParameter = option,
            });
        }
        menu.IsOpen = true;
        return menu;
    }

    private void OnLayoutChanged()
    {
        ApplyLayoutToNewDirectory();
        // 보기마다 높이가 달라 같은 위치가 다른 영상을 가리킨다. 내려와 있었으면 목록의 처음으로
        ListScroll.ScrollToVerticalOffset(Math.Min(ListScroll.VerticalOffset, HeaderTop - BarHeight));
    }

    /// <summary>"새 디렉토리" 를 디렉토리 카드와 같은 모양으로. 합친 목록 안이라 DataContext 바인딩을 쓸 수 없다.</summary>
    private void ApplyLayoutToNewDirectory()
    {
        var layout = (DataContext as LibraryViewModel)?.Layout ?? LibraryLayout.Large;
        var (height, margin, padding, gap) = layout switch
        {
            LibraryLayout.List => (48.0, new Thickness(-8, 0, -8, 0), 71.0, 43.0),
            LibraryLayout.Small => (44.0, new Thickness(0), 12.0, 10.0),
            _ => (52.0, new Thickness(0), 16.0, 12.0),
        };
        NewDirectoryButton.Height = height;
        NewDirectoryButton.Margin = margin;
        NewDirectoryButton.Padding = new Thickness(padding, 0, 12, 0);
        NewDirectoryIcon.Margin = new Thickness(0, 0, gap, 0);
    }

    // ── 목록 머리 ────────────────────────────────────────────────────────────
    //
    // 경로 · 태그 · 정렬 줄은 큰 영상 아래에 있다가, 목록을 내리면 제목 줄 밑에 붙어 남는다.
    // 스크롤 바깥에 두고 스크롤한 만큼 옮긴다 — 카드를 경로에 끌어다 놓으려면 늘 보여야 한다.

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryViewModel.Hero)) LayoutHeader();
        if (e.PropertyName == nameof(LibraryViewModel.Layout)) OnLayoutChanged();
    }

    private double HeaderTop => DataContext is LibraryViewModel { Hero: not null } ? HeaderTopWithHero : HeaderTopAlone;

    private void LayoutHeader()
    {
        ListBody.Margin = new Thickness(40, HeaderTop + Header.ActualHeight + 8, 40, 96);
        MoveHeader();
    }

    private void MoveHeader()
    {
        var top = HeaderTop - ListScroll.VerticalOffset;
        HeaderPosition.Y = Math.Max(BarHeight, top);
        HeaderBackground.Opacity = top <= BarHeight ? 1 : 0;
        BarBackground.Opacity = Math.Clamp(ListScroll.VerticalOffset / 80, 0, 1);
    }

    /// <summary>검색창에서 ESC: 검색어를 지우고 포커스를 창으로 돌린다 (단축키가 다시 먹도록).</summary>
    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (DataContext is LibraryViewModel vm) vm.ClearFiltersCommand.Execute(null);
        if (Window.GetWindow(this) is { } window)
        {
            // 창에 포커스를 주면 WPF 가 창이 기억하는 요소(검색창)로 되돌려 놓는다. 그 기억부터 지운다.
            FocusManager.SetFocusedElement(window, null);
            Keyboard.Focus(window);
        }
        e.Handled = true;
    }

    internal TextBox SearchInput => SearchBox;

    /// <summary>"이어서 보기". 다른 영상을 고르는 중이어도 언제나 연다.</summary>
    private void OnHeroClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is LibraryViewModel { Hero: { } hero } vm) vm.OpenVideoCommand.Execute(hero);
    }

    /// <summary>합친 목록(CompositeCollection) 안의 요소는 DataContext 를 물려받지 못해 바인딩 대신 여기서 부른다.</summary>
    private void OnNewDirectoryClick(object sender, RoutedEventArgs e)
        => (DataContext as LibraryViewModel)?.CreateDirectoryCommand.Execute(null);

    /// <summary>끝에서 한 화면 안쪽까지 내려오면 다음 묶음을 읽는다. 내용이 늘거나 창이 커질 때도 불린다.</summary>
    private async void OnListScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        MoveHeader();
        if (DataContext is not LibraryViewModel { HasMore: true } vm || ListScroll.ViewportHeight <= 0) return;
        if (e.VerticalOffset + 2 * e.ViewportHeight < e.ExtentHeight) return;
        await vm.LoadMoreAsync();
    }

    internal ScrollViewer List => ListScroll;

    // ── 카드 클릭 · 여러 개 고르기 (D-11) ────────────────────────────────────

    /// <summary>
    /// 그냥 클릭은 열기, Ctrl 은 고르기, Shift 는 여기까지 고르기. 하나라도 골라 둔 동안에는
    /// 그냥 클릭도 고르기다 — 여러 개를 고르다 Ctrl 을 놓쳐 영상이 열리면 안 된다.
    /// </summary>
    private void OnVideoCardClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not LibraryViewModel vm || (sender as FrameworkElement)?.DataContext is not VideoCardItem item) return;

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) vm.SelectRangeTo(item);
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || vm.HasSelection) vm.ToggleSelection(item);
        else vm.OpenVideoCommand.Execute(item);
    }

    private void OnSelectBoxClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;   // Click 은 위로 올라간다. 바깥 카드까지 가면 한 번 더 뒤집힌다
        if (DataContext is not LibraryViewModel vm || (sender as FrameworkElement)?.DataContext is not VideoCardItem item) return;

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) vm.SelectRangeTo(item);
        else vm.ToggleSelection(item);
    }

    // ── 끌어다 놓기로 옮기기 (D-10) ──────────────────────────────────────────
    //
    // 원본: 영상 카드 · 디렉토리 카드. 대상: 디렉토리 카드 · 경로 조각.
    // 앱 안의 데이터 형식으로만 주고받는다 — 탐색기에서 끌어온 파일(영상 열기)은 창이 따로 처리한다.

    internal const string DragFormat = "OtogeTrainer.LibraryEntry";

    private Point _dragStart;
    private object? _dragCandidate;

    private void OnDragSourceDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(this);
        _dragCandidate = (sender as FrameworkElement)?.DataContext;
    }

    private void OnDragSourceMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragCandidate is null || sender is not UIElement source) return;

        var moved = e.GetPosition(this) - _dragStart;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var entry = _dragCandidate;
        _dragCandidate = null;
        source.ReleaseMouseCapture();   // 버튼이 잡고 있던 마우스를 놓아야 뗄 때 클릭(열기)으로 처리되지 않는다
        DragDrop.DoDragDrop(source, new DataObject(DragFormat, entry), DragDropEffects.Move);
    }

    private void OnDropTargetDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DragFormat)) return;   // 파일 끌어오기는 창에 맡긴다

        var ok = CanDrop(e.Data.GetData(DragFormat), TargetOf(sender));
        e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None;
        if (sender is Control control)
        {
            if (ok) control.BorderBrush = (Brush)FindResource("Accent");
            else control.ClearValue(Control.BorderBrushProperty);
        }
        e.Handled = true;
    }

    private void OnDropTargetDragLeave(object sender, DragEventArgs e)
    {
        if (sender is Control control) control.ClearValue(Control.BorderBrushProperty);
    }

    private async void OnDropTargetDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DragFormat)) return;
        e.Handled = true;
        if (sender is Control control) control.ClearValue(Control.BorderBrushProperty);

        var entry = e.Data.GetData(DragFormat);
        var target = TargetOf(sender);
        if (DataContext is not LibraryViewModel vm || !CanDrop(entry, target)) return;

        switch (entry)
        {
            case VideoCardItem video: await vm.MoveCardAsync(video, target!.Value.Id); break;
            case DirectoryCardItem dir: await vm.MoveDirectoryAsync(dir.Id, target!.Value.Id); break;
        }
    }

    /// <summary>놓을 곳. 값이 없으면 대상이 아니다. <c>Id</c> 가 null 이면 최상위.</summary>
    private static DropTarget? TargetOf(object sender) => (sender as FrameworkElement)?.DataContext switch
    {
        DirectoryCardItem d => new DropTarget(d.Id),
        BreadcrumbItem b => new DropTarget(b.Id),
        _ => null,
    };

    private bool CanDrop(object? entry, DropTarget? target)
    {
        if (target is not { } t || DataContext is not LibraryViewModel vm) return false;
        return entry switch
        {
            VideoCardItem video => vm.CanMoveTo(video, t.Id),
            // 자기 자신 · 자기 안 · 이미 있는 곳으로는 못 간다
            DirectoryCardItem dir => (t.Id is null || !vm.Tree.SelfAndDescendants(dir.Id).Contains(t.Id.Value))
                                     && vm.Tree.Find(dir.Id)?.ParentId != t.Id,
            _ => false,
        };
    }
}

/// <summary>놓을 곳. <c>Id</c> 가 null 이면 최상위.</summary>
internal readonly record struct DropTarget(long? Id);
