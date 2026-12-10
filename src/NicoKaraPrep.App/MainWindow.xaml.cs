using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using NicoKaraPrep.App.Services;
using NicoKaraPrep.App.ViewModels;
using NicoKaraPrep.App.Views;
using NicoKaraPrep.Core.Model;
using NicoKaraPrep.Core.Validation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace NicoKaraPrep.App;

public sealed partial class MainWindow : Window
{
    public MainViewModel ViewModel { get; } = new();

    private readonly DispatcherQueueTimer _validateTimer;

    public MainWindow()
    {
        InitializeComponent();
        Title = ViewModel.WindowTitle;

        string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);

        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.WindowTitle))
            {
                Title = ViewModel.WindowTitle;
            }
            // 開く・保存・タブの切り替えのあと（タイトルかステータスバーが変わる）に、上書き保存の形式を出し直す。
            // 操作の途中で読まないよう、操作が終わってから
            if (e.PropertyName is nameof(MainViewModel.WindowTitle) or nameof(MainViewModel.StatusText))
            {
                DispatcherQueue.TryEnqueue(RefreshSaveMenuTexts);
            }
        };
        RefreshSaveMenuTexts();

        StyledLyricsMenuItem.IsChecked = ViewModel.Settings.LineListStyledLyrics;
        ViewModel.Lines.CollectionChanged += (_, _) => UpdateSelectAllLinesCheck(); // 行の数が変わると「すべて選択中」かどうかが変わる
        UpdateSelectAllLinesCheck();
        ViewModel.RefreshInsertPhrases();
        // 絵文字挿入ビューの行のダブルクリックで行の編集（TextBox が単語の選択で処理済みにするので、処理済みのものも受け取る）
        InsertEditor.AddHandler(UIElement.DoubleTappedEvent, new DoubleTappedEventHandler((_, _) => OpenInsertLineEditDialog(-1)), handledEventsToo: true);
        InitializeAdaptiveLayout();
        InitializePlayerBar();
        InitializeTimeShiftBar();
        InitializeLineSide();
        InitializeShowTimeEditing();

        RestoreWindowBounds();
        Closed += (_, _) => SaveWindowBounds();
        InitializeViewSwitching();
        InitializeMcp();
        InitializeExternalFileWatch(); // 開いた歌詞ファイル・n3proj のほかのアプリでの更新（コマンドライン引数のファイルを開くより前に）

        _validateTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _validateTimer.Interval = TimeSpan.FromMilliseconds(400);
        _validateTimer.IsRepeating = false;
        _validateTimer.Tick += (_, _) =>
        {
            // 全画面ビュー（フォント設定ビュー・レイアウト設定ビュー）では行もチェック結果も見えないので、チェックしない
            // （ステータスバーの案内をチェック結果で消さない）。戻るときに ExitFontSettingsView・ExitLayoutView がチェックを予約し直す
            if (FullScreenViewActive) return;
            TryRun(ViewModel.RunValidation);
            RefreshInsertGutter(); // 挿入ビュー表示中なら横幅などの再計算結果を行情報欄へ反映
            RefreshLineFontPlaceholder(); // 行設定のフォントの欄の薄字（当たるフォント設定）も新しい結果に
        };

        // パレットのドラッグ＆ドロップ並び替え → スロット番号を振り直す
        ViewModel.EmojiSlots.CollectionChanged += (_, e) =>
        {
            if (_suppressSlotReorder) return;
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (_suppressSlotReorder) return;
                    _suppressSlotReorder = true;
                    try
                    {
                        TryRun(ViewModel.ApplySlotOrderFromView);
                    }
                    finally
                    {
                        _suppressSlotReorder = false;
                    }
                });
            }
        };

        // コマンドライン引数のファイルを開く（n3proj は画面の準備ができてから読み込み確認画面へ）
        string[] args = Environment.GetCommandLineArgs();
        if (args.Length > 1 && File.Exists(args[1]) &&
            Path.GetExtension(args[1]).Equals(".n3proj", StringComparison.OrdinalIgnoreCase))
        {
            string n3proj = args[1];
            if (Content is FrameworkElement root)
            {
                RoutedEventHandler? onLoaded = null;
                onLoaded = async (_, _) =>
                {
                    root.Loaded -= onLoaded;
                    await ImportN3ProjAsync(n3proj);
                };
                root.Loaded += onLoaded;
            }
        }
        else if (args.Length > 1 && File.Exists(args[1]))
        {
            TryRun(() => ViewModel.OpenFile(args[1]));
            AfterDocumentLoaded();
        }
        RefreshRecentFilesMenu();
        LoadQuickEmojiSettings();
        RebuildInsertKeyBindings();
        if (ViewModel.Settings.LoadFailureMessage is string settingsError)
        {
            // 引数で開いたファイルの読み込みやチェックがステータスの 1 行を上書きしても見えるように、消えない警告で出す
            // （この間は絵文字リストの編集・設定・テンプレートの適用などが保存されない）
            SettingsLoadFailedBar.Message = settingsError;
            SettingsLoadFailedBar.IsOpen = true;
            SettingsLoadFailedBar.Visibility = Visibility.Visible;
        }

        // デバッグ用: 起動直後に絵文字リスト編集を自動で開く
        if (args.Contains("--debug-emoji-dialog"))
        {
            var timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(1500);
            timer.IsRepeating = false;
            timer.Tick += (_, _) =>
            {
                DebugLog("絵文字リスト編集を自動オープンします");
                OnEmojiListClick(this, new RoutedEventArgs());
                DebugLog("OnEmojiListClick 呼び出し直後（ShowAsync 待機中）");
            };
            timer.Start();
        }

        // デバッグ用: 起動直後に絵文字挿入ビューへ切り替える
        if (args.Contains("--debug-insert-view"))
        {
            var timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(1500);
            timer.IsRepeating = false;
            timer.Tick += (_, _) =>
            {
                DebugLog("絵文字挿入ビューを自動オープンします");
                SwitchView(MainViewMode.EmojiInsert);
            };
            timer.Start();
        }

        // デバッグ用: 起動直後にキー割り当てダイアログを開く
        if (args.Contains("--debug-keybindings"))
        {
            var timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(1500);
            timer.IsRepeating = false;
            timer.Tick += (_, _) => OnKeyBindingsClick(this, new RoutedEventArgs());
            timer.Start();
        }

        // デバッグ用: 再チェック発火の検証シナリオ
        // （挿入ビュー→＿挿入→復帰→行エディタ適用→タブ分離→解除 を 1.5 秒間隔で自動実行）
        if (args.Contains("--debug-recheck"))
        {
            int step = 0;
            var timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(1500);
            timer.IsRepeating = true;
            timer.Tick += (_, _) =>
            {
                step++;
                DebugLog($"debug-recheck step {step}");
                switch (step)
                {
                    case 1:
                        SwitchView(MainViewMode.EmojiInsert);
                        break;
                    case 2:
                        InsertEmojiStringInView(ViewModel.Settings.PlaceholderChar);
                        break;
                    case 3:
                        SwitchView(MainViewMode.Lines);
                        break;
                    case 4:
                        SelectLineAt(0);
                        LineEditor.Text = (ViewModel.SelectedLine?.RawText ?? "") + "ああああああああああ";
                        ApplyLineEditor();
                        break;
                    case 5:
                        TryRun(() =>
                        {
                            var tab = ViewModel.SplitSelectedToNewTab(new List<int> { 0, 1 });
                            if (tab is not null)
                            {
                                ViewModel.SwitchTab(ViewModel.Tabs.IndexOf(tab));
                                SyncTabSelection();
                                RefreshAfterTabChange();
                            }
                        });
                        break;
                    case 6:
                        TryRun(ViewModel.ResetAllTabs);
                        SyncTabSelection();
                        RefreshAfterTabChange();
                        timer.Stop();
                        break;
                }
            };
            timer.Start();
        }

        // デバッグ用: フォントのプレビューを確かめる画面を開く（--debug-font-preview [n3proj のパス]）
        StartFontPreviewDebugIfRequested(args);
    }

    private static void DebugLog(string message)
    {
        try
        {
            string dir = Core.Project.AppSettings.DataFolder;
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.log"),
                $"[{DateTime.Now:HH:mm:ss.fff}] {message}\n");
        }
        catch
        {
        }
    }

    // ------------------------------------------------ ウィンドウ位置・サイズの復元

    private void RestoreWindowBounds()
    {
        var s = ViewModel.Settings;
        if (s.WindowWidth < 400 || s.WindowHeight < 300) return; // 保存なし or 異常値

        var rect = new Windows.Graphics.RectInt32(s.WindowX, s.WindowY, s.WindowWidth, s.WindowHeight);

        // モニタ構成が変わっていても画面内に収まるように補正
        var area = Microsoft.UI.Windowing.DisplayArea.GetFromRect(rect, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);
        if (area is not null)
        {
            var wa = area.WorkArea;
            rect.Width = Math.Min(rect.Width, wa.Width);
            rect.Height = Math.Min(rect.Height, wa.Height);
            rect.X = Math.Clamp(rect.X, wa.X, Math.Max(wa.X, wa.X + wa.Width - rect.Width));
            rect.Y = Math.Clamp(rect.Y, wa.Y, Math.Max(wa.Y, wa.Y + wa.Height - rect.Height));
        }

        AppWindow.MoveAndResize(rect);

        if (s.WindowMaximized && AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
        {
            presenter.Maximize();
        }
    }

    private void SaveWindowBounds()
    {
        try
        {
            var s = ViewModel.Settings;
            bool maximized = AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter p &&
                             p.State == Microsoft.UI.Windowing.OverlappedPresenterState.Maximized;
            s.WindowMaximized = maximized;
            if (!maximized)
            {
                s.WindowX = AppWindow.Position.X;
                s.WindowY = AppWindow.Position.Y;
                s.WindowWidth = AppWindow.Size.Width;
                s.WindowHeight = AppWindow.Size.Height;
            }
            s.Save();
        }
        catch (Exception)
        {
            // 終了時の保存失敗は無視（次回はデフォルト位置で起動）
        }
    }

    /// <summary>編集後のデバウンス付き再チェック。</summary>
    private void ScheduleValidation()
    {
        _validateTimer.Stop();
        _validateTimer.Start();
    }

    /// <summary>ドキュメント読込直後の共通処理（タブ同期・チェック実行・関連メディアのロード）。</summary>
    private void AfterDocumentLoaded()
    {
        ViewModel.RestartTimeShiftSession(); // 字幕全体の時刻をずらす欄を開いたままなら、別の曲のずらした量を 0 から数え直す
        SyncTabSelection();
        ScheduleValidation();
        RefreshRecentFilesMenu();
        if (ViewModel.MediaPath is string mp && File.Exists(mp))
        {
            OpenMedia(mp);
        }
        NotifyLayoutViewDocumentChanged(); // レイアウト設定ビューを開いたまま開いたとき（ほかのインスタンスから渡されたファイルなど）
    }

    private IntPtr Hwnd => WinRT.Interop.WindowNative.GetWindowHandle(this);

    // ------------------------------------------------------------ ファイル

    private async void OnNewClick(object sender, RoutedEventArgs e)
    {
        // 確認の画面とあとの知らせで、新しい文書に出なくなるもの（この曲だけのもの）とそのまま使えるもの（アプリ共通）を見せる
        var scope = ViewModel.DescribeDocumentScope();
        if (!await ConfirmNewAsync(scope)) return;

        if (InsertViewActive) SwitchView(MainViewMode.Lines);
        TryRun(ViewModel.NewDocument);
        CloseMedia();
        LineEditor.Text = "";
        RenderPreview();
        ScheduleValidation();
        NotifyLayoutViewDocumentChanged();
        ViewModel.StatusText = MainViewModel.NewDocumentNotice(scope);
        ViewModel.KeepNoticeBeforeCheck(); // 新規作成のあとのチェックの結果で消えないように
    }

    /// <summary>メディアを閉じる（新規作成・ファイルを閉じる時）。</summary>
    private void CloseMedia()
    {
        _mediaTimer?.Stop();
        HookFrames(false);
        Player.Source = null;
        ViewModel.MediaDurationCs = null;
        SubtitlePreview.HasVideo = false;
        PlayerTimeText.Text = "0:00.00";
        PlayerDurationText.Text = "0:00";
        MediaPanel.IsExpanded = false;
    }

    /// <summary>「最近使用したファイル」サブメニューを設定から作り直す。</summary>
    private void RefreshRecentFilesMenu()
    {
        RecentFilesMenu.Items.Clear();
        var files = ViewModel.Settings.RecentFiles.Where(File.Exists).ToList();
        if (files.Count == 0)
        {
            RecentFilesMenu.Items.Add(new MenuFlyoutItem { Text = "（なし）", IsEnabled = false });
            return;
        }
        foreach (string path in files)
        {
            var item = new MenuFlyoutItem { Text = Path.GetFileName(path) };
            ToolTipService.SetToolTip(item, path);
            string captured = path;
            item.Click += (_, _) => OpenRecentFile(captured);
            RecentFilesMenu.Items.Add(item);
        }
    }

    private async void OpenRecentFile(string path)
    {
        if (!File.Exists(path))
        {
            ViewModel.Settings.RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            ViewModel.Settings.Save();
            RefreshRecentFilesMenu();
            ViewModel.StatusText = $"ファイルが見つかりません: {path}";
            return;
        }
        // ニコカラメーカー3 のプロジェクトは、開くときと同じく読み込み確認画面で読み込む
        if (Path.GetExtension(path).Equals(".n3proj", StringComparison.OrdinalIgnoreCase))
        {
            await ImportN3ProjAsync(path);
            return;
        }
        await OpenLyricsFileAsync(path);
        RefreshRecentFilesMenu();
    }

    private async void OnOpenClick(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
        picker.FileTypeFilter.Add(".rlf");
        picker.FileTypeFilter.Add(".lrc");
        picker.FileTypeFilter.Add(".kra");
        picker.FileTypeFilter.Add(".txt");
        picker.FileTypeFilter.Add(".n3proj");

        StorageFile? file = await picker.PickSingleFileAsync();
        if (file is null) return;

        // ニコカラメーカー3 のプロジェクトは歌詞としてではなく、読み込み確認画面で読み込む
        if (Path.GetExtension(file.Path).Equals(".n3proj", StringComparison.OrdinalIgnoreCase))
        {
            await ImportN3ProjAsync(file.Path);
            return;
        }
        await OpenLyricsFileAsync(file.Path);
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        // 上書き保存は常に「タブ含む全行」をメインのファイルへ（マスター保存）
        if (ViewModel.MainFilePath is string path)
        {
            TryRun(() => ViewModel.SaveFullTo(path));
            RefreshRecentFilesMenu();
        }
        else
        {
            OnSaveAsClick(sender, e);
        }
    }

    private void OnSaveAsClick(object sender, RoutedEventArgs e)
    {
        string? mainPath = ViewModel.MainFilePath;
        string suggested = mainPath is string mp ? Path.GetFileNameWithoutExtension(mp) : "lyrics";
        bool rlfFirst = mainPath is not null &&
                        Path.GetExtension(mainPath).Equals(".rlf", StringComparison.OrdinalIgnoreCase);

        var types = rlfFirst
            ? new[] { LyricsFileTypes[1], LyricsFileTypes[0], LyricsFileTypes[2] }
            : LyricsFileTypes;

        string? path = SaveFileDialog.Show(Hwnd, ViewModel.GetDefaultSaveFolder(), suggested, types, rlfFirst ? "rlf" : "lrc");
        if (path is null) return;
        TryRun(() => ViewModel.SaveFullTo(path));
        RefreshRecentFilesMenu();
    }

    /// <summary>
    /// ファイルメニューの上書き保存の項目に、書くファイルの形式（拡張子）を出す。上書き保存はメインの歌詞ファイル、
    /// 表示中のタブの上書き保存は前に別ファイルへ保存した先。まだ保存先が無ければ形式は出さない（名前を付けて保存の画面になる）。
    /// </summary>
    private void RefreshSaveMenuTexts()
    {
        string? main = ViewModel.ActiveTabIsMain ? ViewModel.CurrentFilePath : ViewModel.Tabs.FirstOrDefault(t => t.IsMain)?.FilePath;
        string save = main is null ? "上書き保存（タブ含む全行）" : $"上書き保存（タブ含む全行・{FormatName(main)} 形式）";
        string? tabPath = ViewModel.GetActiveTabCopyPath();
        string saveTab = tabPath is null ? "表示中のタブを上書き保存" : $"表示中のタブを上書き保存（{FormatName(tabPath)} 形式）";
        if (SaveMenuItem.Text != save) SaveMenuItem.Text = save;
        if (SaveTabMenuItem.Text != saveTab) SaveTabMenuItem.Text = saveTab;

        static string FormatName(string path) => Path.GetExtension(path).TrimStart('.').ToLowerInvariant() is { Length: > 0 } ext ? ext : "lrc";
    }

    /// <summary>表示中のタブへファイルを読み込んで差し替える。</summary>
    private async void OnReloadTabClick(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
        picker.FileTypeFilter.Add(".rlf");
        picker.FileTypeFilter.Add(".lrc");
        picker.FileTypeFilter.Add(".kra");
        picker.FileTypeFilter.Add(".txt");

        StorageFile? file = await picker.PickSingleFileAsync();
        if (file is null) return;
        TryRun(() => ViewModel.ReloadActiveTabFromFile(file.Path));
        RefreshAfterTabChange();
    }

    /// <summary>
    /// 表示中のタブの内容だけを別ファイルへ保存する。
    /// デフォルト形式はニコカラメーカー向けの lrc（rlf を開いていても）。
    /// 前回の保存先があれば、そのフォルダ・ファイル名・形式を初期値にする。
    /// </summary>
    private void OnSaveTabAsClick(object sender, RoutedEventArgs e)
    {
        string suggested = ViewModel.GetSuggestedFileBaseName();
        string? folder = ViewModel.GetDefaultSaveFolder();
        string defaultExt = "lrc";
        if (ViewModel.GetActiveTabCopyPath() is string prev)
        {
            suggested = Path.GetFileNameWithoutExtension(prev);
            if (Path.GetDirectoryName(prev) is string prevDir && Directory.Exists(prevDir)) folder = prevDir;
            defaultExt = Path.GetExtension(prev).TrimStart('.').ToLowerInvariant() is "rlf" ? "rlf" : "lrc";
        }
        var types = defaultExt == "rlf"
            ? new[] { LyricsFileTypes[1], LyricsFileTypes[0], LyricsFileTypes[2] }
            : LyricsFileTypes;

        string? path = SaveFileDialog.Show(Hwnd, folder, suggested, types, defaultExt);
        if (path is null) return;
        TryRun(() => ViewModel.SaveActiveTabCopyTo(path));
    }

    /// <summary>表示中のタブを前回の保存先へ上書き保存する（未保存なら保存ダイアログへ）。</summary>
    private void OnSaveTabOverwriteClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.GetActiveTabCopyPath() is string path)
        {
            TryRun(() => ViewModel.SaveActiveTabCopyTo(path));
        }
        else
        {
            OnSaveTabAsClick(sender, e);
        }
    }

    // ------------------------------------------------------ クリップボード

    private async void OnPasteClick(object sender, RoutedEventArgs e)
    {
        var content = Clipboard.GetContent();
        if (!content.Contains(StandardDataFormats.Text)) return;
        string text = await content.GetTextAsync();
        TryRun(() => ViewModel.LoadFromText(text));
        ScheduleValidation();
        NotifyLayoutViewDocumentChanged(); // レイアウト設定ビューを開いたまま貼り付けたとき（ページの一覧・曲の既定を作り直す）
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        var package = new DataPackage();
        package.SetText(ViewModel.GetTextEditModeTextForOutput(out int clamped));
        Clipboard.SetContent(package);
        ViewModel.StatusText = $"テキスト編集モード形式でコピーしました{MainViewModel.ClampedNote(clamped)}";
    }

    // -------------------------------------------------------- ドラッグ&ドロップ

    private static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".avi", ".wmv", ".mov", ".webm",
        ".mp3", ".wav", ".ogg", ".m4a", ".flac", ".wma", ".aac", ".opus",
    };

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
        }
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var items = await e.DataView.GetStorageItemsAsync();
        if (items.FirstOrDefault(i => i is StorageFile) is not StorageFile file) return;

        // n3proj は読み込み確認画面へ、動画・音声ファイルはメディアとして、それ以外は歌詞として開く
        if (Path.GetExtension(file.Path).Equals(".n3proj", StringComparison.OrdinalIgnoreCase))
        {
            await ImportN3ProjAsync(file.Path);
        }
        else if (MediaExtensions.Contains(Path.GetExtension(file.Path)))
        {
            OpenMedia(file.Path);
        }
        else
        {
            await OpenLyricsFileAsync(file.Path);
        }
    }

    private void OnMediaDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            if (e.DragUIOverride is not null)
            {
                e.DragUIOverride.Caption = "メディアとして開く";
            }
        }
    }

    private async void OnMediaDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var items = await e.DataView.GetStorageItemsAsync();
        if (items.FirstOrDefault(i => i is StorageFile) is not StorageFile file) return;

        // メディアパネルへのドロップは拡張子に関わらずメディアとして開く
        // （歌詞ファイルと n3proj だけはそれぞれの読み込みとして扱う）
        string ext = Path.GetExtension(file.Path);
        if (ext.Equals(".n3proj", StringComparison.OrdinalIgnoreCase))
        {
            await ImportN3ProjAsync(file.Path);
        }
        else if (ext.Equals(".rlf", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".lrc", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".kra", StringComparison.OrdinalIgnoreCase))
        {
            await OpenLyricsFileAsync(file.Path);
        }
        else
        {
            OpenMedia(file.Path);
        }
    }

    // ------------------------------------------------------------ 行編集

    /// <summary>
    /// 行リストの Shift＋クリックで範囲を選ぶときの起点（最後に押した行。1 行だけを選んだときはその行）。
    /// ListView の起点は、歌詞の文字をクリックして選んだときなど、コードで行を選んだときに動かないので、自分で覚える。
    /// </summary>
    private LineViewModel? _lineRangeAnchor;

    /// <summary>Shift＋クリックで範囲を選んでいるあいだ（選択の変化ごとの処理を、選び終わってから 1 回だけ行う）。</summary>
    private bool _selectingLineRange;

    private void OnLineSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_selectingLineRange) return;
        AfterLineSelectionChanged();
    }

    /// <summary>行リストの選択が変わったあとの処理（行エディタ・行設定・右のパネル・チェックの印・プレビューを今の選択に合わせる）。</summary>
    private void AfterLineSelectionChanged()
    {
        if (LineList.SelectedItems.Count == 1 && LineList.SelectedItem is LineViewModel single) _lineRangeAnchor = single;
        ViewModel.SelectedLine = LineList.SelectedItem as LineViewModel;
        // 文字を選んでいた行だけを選んでいるのでなくなったら、文字の選択を外す
        if (ViewModel.CharSelectionLine is { } charLine && !(LineList.SelectedItems.Count == 1 && ReferenceEquals(LineList.SelectedItem, charLine)))
        {
            ViewModel.ClearCharSelection();
        }
        LineSide.SetLine(ViewModel.SelectedLine);
        LineEditor.Text = ViewModel.SelectedLine?.RawText ?? "";
        RenderPreview();
        RefreshN3LinePanel();

        // チェックボックス表示を ListView の選択と同期
        var selected = LineList.SelectedItems.Cast<LineViewModel>().ToHashSet();
        foreach (var line in ViewModel.Lines)
        {
            line.IsSelected = selected.Contains(line);
        }
        UpdateSelectAllLinesCheck();

        // 挿入ビュー表示中は行情報欄の選択ハイライトも追従させる
        QueueGutterRefresh();
    }

    /// <summary>
    /// 行のチェックボックスで選択に追加 / 解除する（他の行の選択は維持）。Shift を押しながらなら、最後に押した行からこの行までを選択に足す
    /// （挿入ビューの行情報欄と同じ）。
    /// </summary>
    private void OnRowCheckClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not LineViewModel vm) return;
        if (IsKeyDown(Windows.System.VirtualKey.Shift) && SelectLineRange(vm, additive: true)) return;
        _lineRangeAnchor = vm;
        if (LineList.SelectedItems.Contains(vm))
        {
            LineList.SelectedItems.Remove(vm);
        }
        else
        {
            LineList.SelectedItems.Add(vm);
        }
    }

    /// <summary>
    /// 行リストの行を押した（歌詞の文字・チェックボックスなど、押した操作を自分で受け取る部品の上は除く）。
    /// Shift を押しながらなら、最後に押した行からこの行までを選ぶ（Ctrl も押していれば、今の選択に足す）。
    /// Shift なしなら、押した行を次の Shift＋クリックの起点にして、行の選び方は ListView に任せる。
    /// </summary>
    private void OnLineRowPointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not LineViewModel vm) return;
        if (!e.GetCurrentPoint(sender as UIElement).Properties.IsLeftButtonPressed) return;
        var modifiers = e.KeyModifiers;
        if (modifiers.HasFlag(Windows.System.VirtualKeyModifiers.Shift))
        {
            if (SelectLineRange(vm, additive: modifiers.HasFlag(Windows.System.VirtualKeyModifiers.Control))) e.Handled = true;
            return;
        }
        _lineRangeAnchor = vm;
    }

    /// <summary>
    /// 起点（最後に押した行）から <paramref name="target"/> までの行を選ぶ。<paramref name="additive"/> なら今の選択に足し、そうでなければ範囲だけにする。
    /// 起点が無い（行を消したなど）ときは今の行を起点にする。選べたら true。
    /// </summary>
    private bool SelectLineRange(LineViewModel target, bool additive)
    {
        int to = ViewModel.Lines.IndexOf(target);
        if (to < 0) return false;
        int from = _lineRangeAnchor is { } anchor ? ViewModel.Lines.IndexOf(anchor) : -1;
        if (from < 0 && LineList.SelectedItem is LineViewModel current) from = ViewModel.Lines.IndexOf(current);
        if (from < 0) from = to;
        int lo = Math.Min(from, to), hi = Math.Max(from, to);
        _selectingLineRange = true;
        try
        {
            if (!additive) LineList.SelectedItems.Clear();
            LineList.SelectRange(new Microsoft.UI.Xaml.Data.ItemIndexRange(lo, (uint)(hi - lo + 1)));
        }
        finally
        {
            _selectingLineRange = false;
        }
        AfterLineSelectionChanged();
        if (_lineRangeAnchor is null || ViewModel.Lines.IndexOf(_lineRangeAnchor) < 0) _lineRangeAnchor = ViewModel.Lines[from];
        int count = LineList.SelectedItems.Count;
        ViewModel.StatusText = $"{lo + 1}〜{hi + 1} 行目を選びました（{count} 行選択中）";
        return true;
    }

    /// <summary>
    /// 行リストの上の全行選択: すべての行を選ぶ。すべて選んでいるときは選択を解除する
    /// （ふだんは今の行を 1 行選んでいるので、一部を選んでいるときも 1 回押せばすべて選べるように）。
    /// </summary>
    private void OnSelectAllLinesClick(object sender, RoutedEventArgs e)
    {
        if (LineList.SelectedItems.Count < ViewModel.Lines.Count)
        {
            LineList.SelectAll();
        }
        else
        {
            LineList.SelectedItems.Clear();
        }
        UpdateSelectAllLinesCheck(); // 選択が変わらなかったとき（行が無いなど）も、押して変わったチェックの印を戻す
    }

    /// <summary>全行選択のチェックの印（すべて選択中 = ✓・一部 = ―・なし = 空）と、選んでいる行の数を出し直す。</summary>
    private void UpdateSelectAllLinesCheck()
    {
        int total = ViewModel.Lines.Count;
        int selected = LineList.SelectedItems.Count;
        SelectAllLinesCheck.IsChecked = selected == 0 ? false : selected >= total ? true : null;
        SelectAllLinesCheck.IsEnabled = total > 0;
        SelectAllLinesText.Text = selected == 0 ? "すべて選択" : $"{selected} / {total} 行を選択中";
    }

    private void OnApplyLineClick(object sender, RoutedEventArgs e)
    {
        if (LineEditorOperationBlocked()) return;
        ApplyLineEditor();
    }

    private void OnLineEditorKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            ApplyLineEditor();
            e.Handled = true;
        }
    }

    private void ApplyLineEditor()
    {
        if (ViewModel.SelectedLine is null) return;
        TryRun(() =>
        {
            ViewModel.ApplyRawTextToSelectedLine(LineEditor.Text);
            ViewModel.StatusText = "行を更新しました";
        });
        RenderPreview();
        RefreshN3LinePanel();
        ScheduleValidation();
    }

    // ------------------------------------------------------------ チェック

    /// <summary>表示 > 行リストの歌詞を字幕の見た目で表示。</summary>
    private void OnStyledLyricsMenuClick(object sender, RoutedEventArgs e)
    {
        ViewModel.Settings.LineListStyledLyrics = StyledLyricsMenuItem.IsChecked;
        ViewModel.Settings.Save();
        TryRun(ViewModel.UpdateLineFonts);
    }

    private void OnValidateClick(object sender, RoutedEventArgs e)
    {
        if (ValidationBlocked()) return;
        TryRun(ViewModel.RunValidation);
        RefreshLineFontPlaceholder();
        IssuePanel.IsExpanded = ViewModel.Issues.Count > 0;
    }

    // ------------------------------------------------------ テンプレート

    private async void OnSaveTemplateClick(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
        picker.FileTypeChoices.Add("NicoKaraPrep テンプレート", new List<string> { ".tttpl" });
        picker.SuggestedFileName = "template";
        StorageFile? file = await picker.PickSaveFileAsync();
        if (file is null) return;
        TryRun(() => ViewModel.SaveTemplate(file.Path));
    }

    private async void OnLoadTemplateClick(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
        picker.FileTypeFilter.Add(".tttpl");
        picker.FileTypeFilter.Add(".json");
        StorageFile? file = await picker.PickSingleFileAsync();
        if (file is null) return;
        TryRun(() => ViewModel.LoadTemplate(file.Path));
        LoadQuickEmojiSettings();
        RefreshN3LinePanel(); // 表示時刻の設定・絵文字の指定で、行設定の自動の表示時刻と説明が変わる
        ScheduleValidation();
        NotifyLayoutViewDocumentChanged(); // ページの区切り方が変わると、レイアウト設定ビューのページの一覧が変わる
    }

    private async void OnImportN3ProjClick(object sender, RoutedEventArgs e)
    {
        await ImportN3ProjAsync(null);
    }

    private async void OnKeyBindingsClick(object sender, RoutedEventArgs e)
    {
        var dialog = new KeyBindingsDialog(_insertKeys) { XamlRoot = Content.XamlRoot };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            ViewModel.Settings.InsertViewKeys = InsertViewKeyMap.ToStored(dialog.Result);
            ViewModel.Settings.Save();
            RebuildInsertKeyBindings();
            ViewModel.StatusText = "キー割り当てを保存しました（挿入ビュー上部の凡例と、編集・再生メニューの表示に反映）";
        }
    }

    private async void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsDialog(ViewModel.Settings) { XamlRoot = Content.XamlRoot };
        var result = await dialog.ShowAsync();
        // 「AI エージェントと連携...」で閉じたときも設定は保存済み
        if (result == ContentDialogResult.Primary || dialog.OpenAgentLinkRequested)
        {
            LoadQuickEmojiSettings();
            ApplyMcpEnabled();
            UpdateMenuShortcutTexts(); // 再生メニューの「n 秒戻る・進む」
            TryRun(ViewModel.RunValidation);
            RefreshLineFontPlaceholder();
            NotifyLayoutViewDocumentChanged(); // ページの区切り方・画面の大きさが変わると、レイアウト設定ビューのページの一覧・px の欄が変わる
        }
        if (dialog.OpenAgentLinkRequested) await ShowAgentLinkDialogAsync();
    }

    // ------------------------------------------ パレットの絵文字挿入クイック設定

    // コンパイル済み XAML はプロパティ設定前にイベントを接続するため、
    // 初期値の流し込みが終わるまで変更ハンドラを無効にする
    private bool _quickEmojiReady;

    /// <summary>パレットのクイック設定欄へ現在の設定値を反映する。</summary>
    private void LoadQuickEmojiSettings()
    {
        _quickEmojiReady = false;
        QuickEmojiLeadBox.Value = ViewModel.Settings.EmojiLeadSeconds;
        QuickLeadZeroToggle.IsChecked = ViewModel.Settings.EmojiLeadSeconds == 0;
        QuickEmojiModeBox.SelectedIndex = ViewModel.Settings.EmojiTagPerEmoji ? 0 : 1;
        QuickPlaceholderBox.Text = ViewModel.Settings.PlaceholderChar;
        _quickEmojiReady = true;
    }

    private void OnQuickEmojiLeadChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_quickEmojiReady || double.IsNaN(args.NewValue)) return;
        double v = Math.Clamp(args.NewValue, 0, 30);
        ViewModel.Settings.EmojiLeadSeconds = v;
        if (v > 0) ViewModel.Settings.EmojiLeadResumeSeconds = v; // 0秒トグル解除時の復元値
        ViewModel.Settings.Save();

        _quickEmojiReady = false;
        QuickLeadZeroToggle.IsChecked = v == 0;
        _quickEmojiReady = true;

        ViewModel.StatusText =
            $"絵文字の表示秒数を {v:0.#} 秒にしました（既存の絵文字へは 絵文字 > 絵文字タイムタグ再計算 で適用）";
    }

    /// <summary>「0秒」トグル: ワイプしない絵文字用に表示秒数を 0 ⇔ 元の秒数で切り替える。</summary>
    private void OnQuickLeadZeroToggled(object sender, RoutedEventArgs e)
    {
        if (!_quickEmojiReady) return;
        bool on = QuickLeadZeroToggle.IsChecked == true;
        double resume = ViewModel.Settings.EmojiLeadResumeSeconds;
        double v = on ? 0 : (resume > 0 ? resume : 2.0);

        ViewModel.Settings.EmojiLeadSeconds = v;
        if (v > 0) ViewModel.Settings.EmojiLeadResumeSeconds = v;
        ViewModel.Settings.Save();

        _quickEmojiReady = false;
        QuickEmojiLeadBox.Value = v;
        _quickEmojiReady = true;

        ViewModel.StatusText = on
            ? "絵文字の表示秒数を 0 にしました（ワイプしない絵文字用。もう一度押すと元の秒数へ戻ります）"
            : $"絵文字の表示秒数を {v:0.#} 秒へ戻しました";
    }

    private void OnQuickEmojiModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_quickEmojiReady) return;
        ViewModel.Settings.EmojiTagPerEmoji = QuickEmojiModeBox.SelectedIndex == 0;
        ViewModel.Settings.Save();
    }

    private void OnQuickPlaceholderChanged(object sender, TextChangedEventArgs e)
    {
        if (!_quickEmojiReady) return;
        ViewModel.Settings.PlaceholderChar = QuickPlaceholderBox.Text.Trim();
        ViewModel.Settings.Save();
        RefreshN3LinePanel(); // プレースホルダは絵文字の分だけ遅らせる規則の対象でもあり、行設定の自動の表示時刻と説明が変わる
        ScheduleValidation(); // プレースホルダは絵文字扱い（チェック除外）の対象に含まれるため
    }

    private void OnIssueClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not ValidationIssue issue) return;
        if (issue.LineIndex < 0 || issue.LineIndex >= ViewModel.Lines.Count) return;
        var line = ViewModel.Lines[issue.LineIndex];
        LineList.SelectedItem = line;
        LineList.ScrollIntoView(line);
    }

    // ------------------------------------------------------------ Undo / Redo

    private DateTime _lastUndoRedo = DateTime.MinValue;

    /// <summary>
    /// アクセラレータと PreviewKeyDown の二重発火と、戻す・やり直すの処理のあいだに溜まったキーを捨てる（前の処理が終わってから 150ms 以内に届いたもの。
    /// 大きな曲では 1 回の処理に時間がかかるので、連打・押しっぱなしの分をあとで全部実行して、長いあいだ固まったように見えないように）。
    /// </summary>
    private bool DebounceUndoRedo() => (DateTime.UtcNow - _lastUndoRedo).TotalMilliseconds >= 150;

    private void PerformUndo()
    {
        // 全画面ビュー（フォント設定ビュー・レイアウト設定ビュー）では、ビューの中の操作（フォント設定・レイアウト設定の編集）を戻す
        if (FullScreenViewUndoRedo(redo: false)) return;
        // 全画面ビューでは歌詞の変更を戻さない（見えない行が変わるため。ビューの中の操作はビュー側で扱う）
        if (LyricsUndoRedoBlocked()) return;
        if (!DebounceUndoRedo()) return;
        try
        {
            if (TryUndoPreviewLayoutDrag()) return; // 歌詞の履歴のこの位置で、メディア再生の字幕のプレビューで動かしたレイアウト設定
            if (!ViewModel.Undo()) return;
            AfterUndoRedo();
        }
        finally
        {
            _lastUndoRedo = DateTime.UtcNow; // 終わった時刻（このあいだに溜まったキーを捨てる）
        }
    }

    private void PerformRedo()
    {
        if (FullScreenViewUndoRedo(redo: true)) return; // PerformUndo と同じ
        if (LyricsUndoRedoBlocked()) return;
        if (!DebounceUndoRedo()) return;
        try
        {
            if (TryRedoPreviewLayoutDrag()) return;
            if (!ViewModel.Redo()) return;
            AfterUndoRedo();
        }
        finally
        {
            _lastUndoRedo = DateTime.UtcNow;
        }
    }

    private void AfterUndoRedo()
    {
        if (InsertViewActive)
        {
            RefreshInsertView(InsertEditor.SelectionStart);
        }
        // 元に戻す・やり直しは行の入れ物を使い回す（行リストの表示位置・選択を保つ）ので、選んでいる行の中身が変わっている。
        // 行エディタ・行設定・右のパネル・プレビューを、選択が変わったときと同じく読み直す
        AfterLineSelectionChanged();
        ScheduleValidation();
    }

    private void OnUndoClick(object sender, RoutedEventArgs e) => PerformUndo();

    private void OnRedoClick(object sender, RoutedEventArgs e) => PerformRedo();

    // ------------------------------------------------------------ タブ

    private bool _suppressTabSelection;

    /// <summary>TabView の選択を ViewModel のアクティブタブに合わせる。</summary>
    private void SyncTabSelection()
    {
        _suppressTabSelection = true;
        try
        {
            DocTabs.SelectedIndex = ViewModel.ActiveTabIndex;
        }
        finally
        {
            _suppressTabSelection = false;
        }
    }

    /// <summary>タブ切替後の画面更新。</summary>
    private void RefreshAfterTabChange()
    {
        LineEditor.Text = ViewModel.SelectedLine?.RawText ?? "";
        RenderPreview();

        // 挿入ビュー表示中にタブ操作（分離・移動・解除・切り替え）をした場合はビューを作り直す
        if (InsertViewActive)
        {
            SetInsertEditorText(ViewModel.BuildInsertViewText());
            InsertEditor.SelectionStart = 0;
            RefreshInsertGutter();
            UpdateInsertCursorInfo();
        }
        ScheduleValidation();
        NotifyLayoutViewDocumentChanged(); // MCP でタブを切り替えたとき（レイアウト設定ビューのページの一覧を作り直す）
    }

    private void OnTabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressTabSelection) return;
        int index = DocTabs.SelectedIndex;
        if (index < 0) return;
        TryRun(() => ViewModel.SwitchTab(index));
        RefreshAfterTabChange();
    }

    private async void OnTabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
    {
        if (args.Item is not ViewModels.TabState tab || tab.IsMain) return;

        // 自分のファイルを持つタブ（ニコカラメーカー3 のプロジェクトのコーラスなど）は、閉じてもメインへ戻さないので、
        // 保存していない変更があれば保存するか尋ねる
        if (tab.OwnFile && ViewModel.IsTabModified(tab))
        {
            var ask = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = $"タブ「{tab.Name}」を閉じます",
                Content = new TextBlock
                {
                    Text = $"保存していない変更があります。閉じる前に {Path.GetFileName(tab.CopyFilePath)} へ保存しますか？",
                    TextWrapping = TextWrapping.Wrap,
                },
                PrimaryButtonText = "保存して閉じる",
                SecondaryButtonText = "保存しないで閉じる",
                CloseButtonText = "キャンセル",
                DefaultButton = ContentDialogButton.Primary,
            };
            var answer = await ask.ShowAsync();
            if (answer == ContentDialogResult.None) return;
            if (answer == ContentDialogResult.Primary)
            {
                try
                {
                    ViewModel.SaveOwnFileTab(tab);
                }
                catch (Exception ex)
                {
                    ViewModel.StatusText = $"エラー: {ex.Message}（保存できなかったため、タブは閉じていません）";
                    return;
                }
            }
        }

        TryRun(() => ViewModel.CloseTab(tab));
        SyncTabSelection();
        RefreshAfterTabChange();
    }

    private void OnSplitToTabClick(object sender, RoutedEventArgs e)
    {
        if (LineOperationBlocked()) return;
        var indexes = SelectedIndexes;
        if (indexes.Count == 0)
        {
            ViewModel.StatusText = "分離する行を選択してください";
            return;
        }
        TryRun(() =>
        {
            var tab = ViewModel.SplitSelectedToNewTab(indexes);
            if (tab is null) return;
            ViewModel.SwitchTab(ViewModel.Tabs.IndexOf(tab));
            SyncTabSelection();
            RefreshAfterTabChange();
        });
    }

    /// <summary>「選択行を移動」メニューに移動先タブの一覧を並べる。</summary>
    private void PopulateMoveToTabItems(IList<MenuFlyoutItemBase> items)
    {
        items.Clear();
        foreach (var tab in ViewModel.Tabs)
        {
            if (tab == ViewModel.ActiveTab) continue;
            var target = tab;
            var item = new MenuFlyoutItem { Text = tab.Name };
            item.Click += (_, _) => MoveSelectedToTab(target);
            items.Add(item);
        }
        if (items.Count == 0)
        {
            items.Add(new MenuFlyoutItem { Text = "（移動先のタブがありません。まず「選択行を分離」でタブを作成）", IsEnabled = false });
        }
    }

    private void OnMoveToTabFlyoutOpening(object sender, object e) => PopulateMoveToTabItems(MoveToTabFlyout.Items);

    private void OnLineContextMenuOpening(object sender, object e) => PopulateMoveToTabItems(MoveToTabSub.Items);

    /// <summary>右クリックした行が未選択なら、その行だけを選択してからメニューを出す。</summary>
    private void OnLineRightTapped(object sender, Microsoft.UI.Xaml.Input.RightTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is LineViewModel line &&
            !LineList.SelectedItems.Contains(line))
        {
            LineList.SelectedItem = line;
        }
    }

    private void MoveSelectedToTab(ViewModels.TabState target)
    {
        if (LineOperationBlocked()) return;
        var indexes = SelectedIndexes;
        if (indexes.Count == 0)
        {
            ViewModel.StatusText = "移動する行を選択してください";
            return;
        }
        TryRun(() =>
        {
            if (ViewModel.MoveSelectedToTab(indexes, target))
            {
                RefreshAfterTabChange();
            }
        });
    }

    private async void OnResetTabsClick(object sender, RoutedEventArgs e)
    {
        int count = ViewModel.SplitTabCount;
        if (count == 0)
        {
            ViewModel.StatusText = "分離タブはありません";
            return;
        }

        bool ownFiles = ViewModel.Tabs.Any(t => t.OwnFile);
        var dialog = new ContentDialog
        {
            Title = "タブ分離の解除",
            Content = $"分離タブ {count} 個をすべて閉じて、行をメインへ時刻順に戻します。よろしいですか？" +
                      (ownFiles ? "\n（別の歌詞ファイルのタブはそのまま残ります）" : ""),
            PrimaryButtonText = "戻す",
            CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        TryRun(ViewModel.ResetAllTabs);
        SyncTabSelection();
        RefreshAfterTabChange();
    }

    private async void OnTabDoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
    {
        var tab = ViewModel.ActiveTab;
        if (tab.IsMain) return;

        var box = new TextBox { Text = tab.Name, SelectionStart = tab.Name.Length };
        var dialog = new ContentDialog
        {
            Title = "タブ名の変更",
            Content = box,
            PrimaryButtonText = "OK",
            CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(box.Text))
        {
            TryRun(() => ViewModel.RenameTab(tab, box.Text));
        }
    }

    // ------------------------------------------------------------ 行操作

    private List<int> SelectedIndexes =>
        LineList.SelectedItems.Cast<LineViewModel>().Select(l => l.Index).OrderBy(i => i).ToList();

    private void SelectLineAt(int index)
    {
        if (index < 0 || index >= ViewModel.Lines.Count) return;
        var line = ViewModel.Lines[index];
        bool same = LineList.SelectedItems.Count == 1 && ReferenceEquals(LineList.SelectedItem, line);
        LineList.SelectedItem = line;
        LineList.ScrollIntoView(line);
        // 行の操作のあとも行の入れ物を使い回す（表示位置を保つ）ので、選んでいた行を選び直したときは選択の変化が起きない。
        // 中身（結合した行など）が変わっているので、行エディタ・行設定・右のパネルを読み直す
        if (same) AfterLineSelectionChanged();
    }

    private void OnSplitLineClick(object sender, RoutedEventArgs e)
    {
        if (IsAcceleratorEcho(sender)) return;
        if (InsertViewActive)
        {
            // 挿入ビューのエディタで押したキー（/・Ctrl+Enter）は PreviewKeyDown で処理するので、ここへ来るのはメニューから押したときなど
            if (!InsertLineEditorFocused()) SplitLineInView();
            return;
        }
        if (LineEditorOperationBlocked()) return;
        if (ViewModel.SelectedLine is null) return;
        TryRun(() =>
        {
            int? newIndex = ViewModel.SplitSelectedLine(LineEditor.Text, LineEditor.SelectionStart);
            if (newIndex is int i) SelectLineAt(i);
        });
        ScheduleValidation();
    }

    private void OnJoinLineClick(object sender, RoutedEventArgs e) => JoinLineFromMenu(sender, insertSpace: false);

    private void OnJoinLineWithSpaceClick(object sender, RoutedEventArgs e) => JoinLineFromMenu(sender, insertSpace: true);

    private void JoinLineFromMenu(object sender, bool insertSpace)
    {
        if (IsAcceleratorEcho(sender)) return;
        if (InsertViewActive)
        {
            // 挿入ビューのエディタで押したキー（＼・Ctrl+J）は PreviewKeyDown で処理するので、ここへ来るのはメニューから押したときなど
            if (!InsertLineEditorFocused()) JoinLineInView(insertSpace);
            return;
        }
        if (LineEditorOperationBlocked()) return;
        if (ViewModel.SelectedLine is null) return;
        int index = ViewModel.SelectedLine.Index;
        TryRun(() =>
        {
            if (ViewModel.JoinSelectedWithNext(insertSpace)) SelectLineAt(index);
        });
        ScheduleValidation();
    }

    private void OnInsertEmptyLineClick(object sender, RoutedEventArgs e)
    {
        if (IsAcceleratorEcho(sender)) return;
        if (InsertViewActive)
        {
            // 挿入ビューではカーソルのある行の下へ（エディタで押した Ctrl+K は PreviewKeyDown で処理する）
            if (!InsertLineEditorFocused()) InsertEmptyLineInView();
            return;
        }
        if (LineOperationBlocked()) return;
        TryRun(ViewModel.InsertEmptyLineBelowSelection);
        ScheduleValidation();
    }

    private void OnDeleteLinesClick(object sender, RoutedEventArgs e)
    {
        if (IsAcceleratorEcho(sender)) return;
        if (InsertViewActive)
        {
            // 挿入ビューでは左の行情報で選んだ行（エディタで押した Ctrl+Delete は PreviewKeyDown で処理する）
            if (!InsertLineEditorFocused()) DeleteSelectedLinesInView();
            return;
        }
        if (LineOperationBlocked()) return;
        var indexes = SelectedIndexes;
        if (indexes.Count == 0) return;
        TryRun(() => ViewModel.DeleteLines(indexes));
        ScheduleValidation();
    }

    // ------------------------------------------------------------ エクスポート

    private static readonly (string Label, string Pattern)[] LyricsFileTypes =
    [
        ("歌詞ファイル (*.lrc)", "*.lrc"),
        ("RhythmicaLyrics 編集ファイル (*.rlf)", "*.rlf"),
        ("テキスト (*.txt)", "*.txt"),
    ];

    private async void OnExportFileClick(object sender, RoutedEventArgs e)
    {
        if (LineOperationBlocked()) return;
        var indexes = SelectedIndexes;
        if (indexes.Count == 0)
        {
            ViewModel.StatusText = "エクスポートする行を選択してください";
            return;
        }
        if (!await ConfirmNegativeTimesAsync(ViewModel.CountNegativeTimes(indexes), "エクスポートする行"))
        {
            ViewModel.StatusText = "エクスポートしませんでした（0 秒より前の時刻があるため、やめました）";
            return;
        }

        string suggested = ViewModel.GetSuggestedFileBaseName() + (ViewModel.ActiveTabIsMain ? "_part" : "");

        string? path = SaveFileDialog.Show(Hwnd, ViewModel.GetDefaultSaveFolder(), suggested, LyricsFileTypes, "lrc");
        if (path is null) return;
        TryRun(() => ViewModel.ExportLinesToFile(path, indexes));
        QueueGutterRefresh(); // 済マーク表示を更新
    }

    private async void OnExportClipboardClick(object sender, RoutedEventArgs e)
    {
        if (LineOperationBlocked()) return;
        var indexes = SelectedIndexes;
        if (indexes.Count == 0)
        {
            ViewModel.StatusText = "エクスポートする行を選択してください";
            return;
        }
        if (!await ConfirmNegativeTimesAsync(ViewModel.CountNegativeTimes(indexes), "エクスポートする行"))
        {
            ViewModel.StatusText = "エクスポートしませんでした（0 秒より前の時刻があるため、やめました）";
            return;
        }
        TryRun(() =>
        {
            var package = new DataPackage();
            package.SetText(ViewModel.ExportLinesAsText(indexes, out int clamped));
            Clipboard.SetContent(package);
            ViewModel.MarkExported(indexes, true);
            ViewModel.StatusText = $"{indexes.Count} 行をクリップボードへエクスポートしました{MainViewModel.ClampedNote(clamped)}";
        });
        QueueGutterRefresh(); // 済マーク表示を更新
    }

    private void OnSelectUnexportedClick(object sender, RoutedEventArgs e)
    {
        if (LineOperationBlocked()) return;
        LineList.SelectedItems.Clear();
        foreach (var line in ViewModel.Lines)
        {
            if (!line.Exported && !line.Model.IsEmpty)
            {
                LineList.SelectedItems.Add(line);
            }
        }
        ViewModel.StatusText = $"未エクスポートの {LineList.SelectedItems.Count} 行を選択しました";
    }

    private void OnClearMarksClick(object sender, RoutedEventArgs e)
    {
        if (LineOperationBlocked()) return;
        var indexes = SelectedIndexes;
        if (indexes.Count == 0) return;
        ViewModel.MarkExported(indexes, false);
        ViewModel.StatusText = "済マークを解除しました";
        QueueGutterRefresh(); // 済マーク表示を更新
    }

    // ------------------------------------------------------------ メディア再生

    private DispatcherQueueTimer? _mediaTimer;
    private int _lastCurrentLine = -1;

    private async void OnOpenMediaClick(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
        foreach (string ext in new[] { ".mp4", ".mkv", ".avi", ".wmv", ".mov", ".mp3", ".wav", ".ogg", ".m4a", ".flac", ".wma" })
        {
            picker.FileTypeFilter.Add(ext);
        }
        StorageFile? file = await picker.PickSingleFileAsync();
        if (file is null) return;
        OpenMedia(file.Path);
    }

    private void OpenMedia(string path)
    {
        TryRun(() =>
        {
            SubtitlePreview.HasVideo = false; // 開き終わったら動画の有無で決め直す
            ViewModel.MediaDurationCs = null; // 開けたら OnMediaOpened で入れる
            Player.Source = Windows.Media.Core.MediaSource.CreateFromUri(new Uri(path));
            ObservePlayer();
            ViewModel.MediaPath = path;
            ViewModel.SaveProject();
            if (!FullScreenViewActive) MediaPanel.Visibility = Visibility.Visible; // 全画面ビュー（フォント設定・レイアウト設定）では隠したまま
            MediaPanel.IsExpanded = true;
            string playKey = _insertKeys.TryGetValue(InsertViewAction.PlayPause, out string? k) ? $"{InsertViewKeyMap.KeyLabel(k)}・" : "";
            ViewModel.StatusText = $"メディアを開きました: {Path.GetFileName(path)}（{playKey}Ctrl+Space で再生/一時停止）";

            if (_mediaTimer is null)
            {
                _mediaTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
                _mediaTimer.Interval = TimeSpan.FromMilliseconds(200);
                _mediaTimer.IsRepeating = true;
                _mediaTimer.Tick += (_, _) => UpdatePlaybackHighlight();
            }
            _mediaTimer.Start();
        });
    }

    private void UpdatePlaybackHighlight()
    {
        var session = Player.MediaPlayer?.PlaybackSession;
        if (session is null) return;
        if (session.PlaybackState != Windows.Media.Playback.MediaPlaybackState.Playing) UpdatePlayerTime(); // 止めているあいだに動かした位置
        if (session.PlaybackState != Windows.Media.Playback.MediaPlaybackState.Playing &&
            _lastCurrentLine >= 0)
        {
            return; // 停止中はハイライトを維持
        }

        int cs = ViewModel.MediaSecondsToTagCs(session.Position.TotalSeconds);
        int? index = ViewModel.UpdateCurrentLine(cs);
        if (index is int i && i != _lastCurrentLine)
        {
            _lastCurrentLine = i;
            if (FollowToggle.IsChecked && i < ViewModel.Lines.Count)
            {
                LineList.ScrollIntoView(ViewModel.Lines[i]);
            }
        }

        // 絵文字挿入ビューの再生追従カーソル
        if (InsertViewActive && _insertFollow &&
            ViewModel.FindInsertViewOffsetForTime(cs) is int offset &&
            offset != _lastInsertCaret)
        {
            _lastInsertCaret = offset;
            InsertEditor.SelectionStart = Math.Min(offset, InsertEditor.Text.Length);
        }
    }

    private Windows.Media.Playback.MediaPlayer? PlayerWithSource =>
        Player.MediaPlayer?.Source is null ? null : Player.MediaPlayer;

    private void PlayMedia()
    {
        if (PlayerWithSource is not { } player)
        {
            ViewModel.StatusText = "メディアが開かれていません（再生 > メディアを開く）";
            return;
        }
        player.Play();
    }

    private void PauseMedia() => PlayerWithSource?.Pause();

    private void TogglePlayPause()
    {
        if (PlayerWithSource is not { } player)
        {
            ViewModel.StatusText = "メディアが開かれていません（再生 > メディアを開く）";
            return;
        }
        if (player.PlaybackSession.PlaybackState == Windows.Media.Playback.MediaPlaybackState.Playing)
        {
            player.Pause();
        }
        else
        {
            player.Play();
        }
    }

    private void OnPlayPauseClick(object sender, RoutedEventArgs e)
    {
        if (IsAcceleratorEcho(sender)) return;
        TogglePlayPause();
    }

    /// <summary>再生 > カーソル位置から再生（行リストなどでは 選んだ行から再生）。</summary>
    private void OnPlayFromCursorClick(object sender, RoutedEventArgs e)
    {
        if (InsertViewActive) PlayFromInsertCursor();
        else PlayFromSelectedLine();
    }

    /// <summary>選んだ行の最初のタイムタグ（タグの無い行なら、そのあとで最初のタイムタグ）からメディアを再生する。</summary>
    private void PlayFromSelectedLine()
    {
        TryRun(() =>
        {
            if (ViewModel.SelectedLine is not { } selected)
            {
                ViewModel.StatusText = "再生を始める行を選んでください";
                return;
            }
            int? found = null;
            for (int i = selected.Index; i < ViewModel.Lines.Count && found is null; i++)
            {
                found = ViewModel.Lines[i].Model.GetFirstTimeCs();
            }
            if (found is not int cs)
            {
                ViewModel.StatusText = "選んだ行以降にタイムタグがありません";
                return;
            }
            var session = PlayerWithSource?.PlaybackSession;
            if (session is null)
            {
                ViewModel.StatusText = "メディアが開かれていません（再生 > メディアを開く）";
                return;
            }
            session.Position = TimeSpan.FromSeconds(ViewModel.TagCsToMediaSeconds(cs));
            PlayerWithSource?.Play();
            ViewModel.StatusText = $"選んだ行の {TimeTag.FormatSigned(cs)} から再生します";
        });
    }

    // プレイヤーの高さ変更（つまみ）は MainWindow.Layout.cs

    private void SeekBy(double seconds)
    {
        var session = PlayerWithSource?.PlaybackSession;
        if (session is null) return;
        var target = session.Position + TimeSpan.FromSeconds(seconds);
        if (target < TimeSpan.Zero) target = TimeSpan.Zero;
        session.Position = target;
        UpdatePlayerTime();
    }

    private void OnSeekBackClick(object sender, RoutedEventArgs e)
    {
        if (IsAcceleratorEcho(sender)) return;
        SeekBy(-ViewModel.Settings.SeekSeconds);
    }

    private void OnSeekForwardClick(object sender, RoutedEventArgs e)
    {
        if (IsAcceleratorEcho(sender)) return;
        SeekBy(+ViewModel.Settings.SeekSeconds);
    }

    private void OnLineDoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
    {
        if (ViewModel.SelectedLine?.Model.GetFirstTimeCs() is not int cs) return;
        var session = Player.MediaPlayer?.PlaybackSession;
        if (session is null || Player.MediaPlayer?.Source is null) return;
        session.Position = TimeSpan.FromSeconds(ViewModel.TagCsToMediaSeconds(cs));
        UpdatePlayerTime();
        ViewModel.StatusText = $"再生位置を {TimeTag.FormatSigned(cs)} へ移動しました";
    }

    // ------------------------------------------------ 絵文字挿入ビュー

    private bool _insertFollow;
    private int _lastInsertCaret = -1;

    private bool _allowInsertViewTextChange;
    private string _insertViewText = "";

    /// <summary>挿入ビューは表示専用（プログラムからの更新以外の文字入力をキャンセル）。</summary>
    private void OnInsertEditorBeforeTextChanging(TextBox sender, TextBoxBeforeTextChangingEventArgs args)
    {
        if (!_allowInsertViewTextChange) args.Cancel = true;
    }

    /// <summary>IME 変換確定など BeforeTextChanging をすり抜けた入力を復元する保険。</summary>
    private void OnInsertEditorTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_allowInsertViewTextChange) return;
        if (InsertEditor.Text == _insertViewText) return;

        // 最初に食い違う位置へカーソルを戻しつつ本来のテキストを復元
        string current = InsertEditor.Text;
        int diff = 0;
        int max = Math.Min(current.Length, _insertViewText.Length);
        while (diff < max && current[diff] == _insertViewText[diff]) diff++;

        SetInsertEditorText(_insertViewText);
        InsertEditor.SelectionStart = Math.Min(diff, InsertEditor.Text.Length);
    }

    private void SetInsertEditorText(string text)
    {
        _allowInsertViewTextChange = true;
        try
        {
            InsertEditor.Text = text;
            _insertViewText = InsertEditor.Text; // TextBox 内部の改行正規化後の値を保持
        }
        finally
        {
            _allowInsertViewTextChange = false;
        }
    }

    /// <summary>絵文字挿入ビューに入る（SwitchView から、表示を入れ替えたあとに呼ぶ）。</summary>
    private void EnterInsertView()
    {
        SetInsertEditorText(ViewModel.BuildInsertViewText());

        int caret = ViewModel.SelectedLine is { } sel ? ViewModel.GetInsertViewLineStart(sel.Index) : 0;
        InsertEditor.Focus(FocusState.Programmatic);
        InsertEditor.SelectionStart = Math.Min(caret, InsertEditor.Text.Length);
        RefreshInsertGutter();
        UpdateInsertCursorInfo();
        ViewModel.StatusText = "絵文字挿入ビュー: 1–0 / Q–P で挿入。キー操作は上部の凡例参照（ファイル > キー割り当て で変更可）、Esc で終了";
    }

    /// <summary>絵文字挿入ビューを抜ける（SwitchView から、表示を入れ替えたあとに呼ぶ）。</summary>
    private void ExitInsertView()
    {
        // カーソルのあった行を行リストの選択に引き継ぐ
        int caretLine = ViewModel.MapInsertViewOffset(InsertEditor.SelectionStart) is var (li, _) ? li : -1;

        _phrasePending = false;
        _insertFollow = false;
        UpdateFollowIndicator();
        if (caretLine >= 0) SelectLineAt(caretLine);
        LineEditor.Text = ViewModel.SelectedLine?.RawText ?? "";
        RenderPreview();
        ScheduleValidation();
    }

    // ------------------------------------------------ 挿入ビューのキー割り当て

    private Dictionary<InsertViewAction, string> _insertKeys = new();
    private Dictionary<Windows.System.VirtualKey, InsertViewAction> _insertKeyLookup = new();

    /// <summary>設定からキー割り当てを再構築し、凡例表示も更新する。</summary>
    private void RebuildInsertKeyBindings()
    {
        _insertKeys = InsertViewKeyMap.Normalize(ViewModel.Settings.InsertViewKeys);
        _insertKeyLookup = new Dictionary<Windows.System.VirtualKey, InsertViewAction>();
        foreach (var (action, keyId) in _insertKeys)
        {
            foreach (var vk in InsertViewKeyMap.ToVirtualKeys(keyId))
            {
                _insertKeyLookup[vk] = action;
            }
        }
        UpdateInsertLegend();
        UpdateFollowIndicator();
        UpdateMenuShortcutTexts();
        PhraseHeaderText.Text = $"定型文（{InsertViewKeyMap.KeyLabel(_insertKeys[InsertViewAction.PhraseInsert])} のあとに番号）";
    }

    /// <summary>
    /// 編集・再生メニューのショートカットの表示と、数秒戻る・進むの秒数を、今のビュー・キーの割り当て・設定に合わせる。
    /// 再生の操作の割り当てキー（既定は Space・D・Z・X・F）は行リストと絵文字挿入ビューで効くので、Ctrl のキーと並べて出す。
    /// 行分割・結合の割り当てキー（既定は / と ＼。Shift+結合キーでスペースを挟む）は絵文字挿入ビューだけ。
    /// KeyboardAcceleratorTextOverride は ClearValue で消しても KeyboardAccelerators から作った表示には戻らず空になるので、Ctrl のキーも書く。
    /// </summary>
    private void UpdateMenuShortcutTexts()
    {
        if (_insertKeys.Count == 0) return; // キーの割り当てを読む前
        string K(InsertViewAction a) => InsertViewKeyMap.KeyLabel(_insertKeys[a]);
        bool insert = InsertViewActive;
        bool lines = ViewModel.ViewMode == MainViewMode.Lines;
        string WithKey(InsertViewAction a, string ctrl) => insert || lines ? $"{K(a)}・{ctrl}" : ctrl;

        SplitLineMenuItem.KeyboardAcceleratorTextOverride = insert ? $"{K(InsertViewAction.SplitLine)}・Ctrl+Enter" : "Ctrl+Enter";
        JoinLineMenuItem.KeyboardAcceleratorTextOverride = insert ? $"{K(InsertViewAction.JoinLine)}・Ctrl+J" : "Ctrl+J";
        JoinLineWithSpaceMenuItem.KeyboardAcceleratorTextOverride = insert ? $"Shift+{K(InsertViewAction.JoinLine)}・Ctrl+Shift+J" : "Ctrl+Shift+J";

        PlayPauseMenuItem.KeyboardAcceleratorTextOverride = WithKey(InsertViewAction.PlayPause, "Ctrl+Space");
        SeekBackMenuItem.KeyboardAcceleratorTextOverride = WithKey(InsertViewAction.SeekBack, "Ctrl+←");
        SeekForwardMenuItem.KeyboardAcceleratorTextOverride = WithKey(InsertViewAction.SeekForward, "Ctrl+→");
        PlayFromCursorMenuItem.Text = insert ? "カーソル位置から再生" : "選んだ行から再生";
        PlayFromCursorMenuItem.KeyboardAcceleratorTextOverride = insert || lines ? K(InsertViewAction.PlayFromCursor) : "";
        // 挿入ビューの再生追従キーは、ハイライトの追従ではなく再生追従カーソルの入／切
        FollowToggle.KeyboardAcceleratorTextOverride = lines ? K(InsertViewAction.FollowToggle) : "";

        string seconds = ViewModel.Settings.SeekSeconds.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        SeekBackMenuItem.Text = $"{seconds} 秒戻る";
        SeekForwardMenuItem.Text = $"{seconds} 秒進む";
    }

    /// <summary>PreviewKeyDown で処理した Ctrl のキーのメニュー項目と時刻（同じキーがメニューのアクセラレータにも届いたとき、2 回動かさない）。</summary>
    private object? _keyHandledMenuItem;
    private DateTime _keyHandledAt = DateTime.MinValue;

    /// <summary>PreviewKeyDown で、メニューのアクセラレータと同じキーを処理したことを覚える。</summary>
    private void MarkKeyHandled(MenuFlyoutItem item)
    {
        _keyHandledMenuItem = item;
        _keyHandledAt = DateTime.UtcNow;
    }

    /// <summary>メニュー項目の呼び出しが、PreviewKeyDown で処理したばかりのキーのアクセラレータか（それなら何もしない）。</summary>
    private bool IsAcceleratorEcho(object sender) =>
        ReferenceEquals(sender, _keyHandledMenuItem) && (DateTime.UtcNow - _keyHandledAt).TotalMilliseconds < 100;

    /// <summary>現在のキー割り当てから挿入ビューの凡例テキストを組み立てる。</summary>
    private void UpdateInsertLegend()
    {
        string K(InsertViewAction a) => InsertViewKeyMap.KeyLabel(_insertKeys[a]);
        InsertLegend.Text =
            $"1–0 / Q–P: 絵文字挿入　{K(InsertViewAction.PlaceholderInsert)}: ＿挿入　{K(InsertViewAction.PhraseInsert)} → 1–0: 定型文挿入　{K(InsertViewAction.LeadTagInsert)}: 先行タグ挿入　" +
            $"{K(InsertViewAction.SpaceInsert)}: 空白挿入（Shift+{K(InsertViewAction.SpaceInsert)}: 全角）　BS / Del: 絵文字・定型文・空白削除　" +
            $"{K(InsertViewAction.PlayPause)}: 再生/一時停止　{K(InsertViewAction.PlayFromCursor)}: カーソル位置から再生　" +
            $"{K(InsertViewAction.Play)}: 再生　{K(InsertViewAction.Pause)}: 一時停止　" +
            $"{K(InsertViewAction.SeekBack)} / {K(InsertViewAction.SeekForward)}: 数秒戻る / 進む　{K(InsertViewAction.FollowToggle)}: 再生追従　" +
            $"{K(InsertViewAction.SplitLine)}: 行分割　{K(InsertViewAction.JoinLine)}: 行結合（Shift+{K(InsertViewAction.JoinLine)}: スペースを挟む）　" +
            "Ctrl+Space: 再生/一時停止　Ctrl+← / →: 数秒戻る / 進む　Ctrl+Enter: 行分割　Ctrl+J: 行結合　Ctrl+K: 空行を下に挿入　Ctrl+Delete: 選択行を削除　" +
            "Ctrl+Z / Y: 元に戻す / やり直し（Ctrl のキーは行リストと同じ）　Esc: 終了（キーは ファイル > キー割り当て で変更可）　" +
            "左の行情報クリック: 行選択（Shift+クリック: 範囲、右クリック: 分離・エクスポート等）";
    }

    /// <summary>割り当てられた機能を実行する。</summary>
    private void ExecuteInsertViewAction(InsertViewAction action, bool shift)
    {
        switch (action)
        {
            case InsertViewAction.PlaceholderInsert:
                if (!string.IsNullOrEmpty(ViewModel.Settings.PlaceholderChar))
                {
                    InsertEmojiStringInView(ViewModel.Settings.PlaceholderChar);
                }
                break;
            case InsertViewAction.PhraseInsert:
                BeginPhraseSelect();
                break;
            case InsertViewAction.LeadTagInsert:
                TryRun(() =>
                {
                    int? caret = ViewModel.InsertLeadTagAtViewOffset(InsertEditor.SelectionStart);
                    if (caret is int c) RefreshInsertView(c);
                });
                ScheduleValidation();
                break;
            case InsertViewAction.SpaceInsert:
                TryRun(() =>
                {
                    int? caret = ViewModel.InsertSpaceAtViewOffset(InsertEditor.SelectionStart, fullWidth: shift);
                    if (caret is int c) RefreshInsertView(c);
                });
                ScheduleValidation();
                break;
            case InsertViewAction.PlayPause:
                TogglePlayPause();
                break;
            case InsertViewAction.PlayFromCursor:
                PlayFromInsertCursor();
                break;
            case InsertViewAction.Play:
                PlayMedia();
                break;
            case InsertViewAction.Pause:
                PauseMedia();
                break;
            case InsertViewAction.SeekBack:
                SeekBy(-ViewModel.Settings.SeekSeconds);
                break;
            case InsertViewAction.SeekForward:
                SeekBy(+ViewModel.Settings.SeekSeconds);
                break;
            case InsertViewAction.FollowToggle:
                _insertFollow = !_insertFollow;
                UpdateFollowIndicator();
                ViewModel.StatusText = _insertFollow
                    ? "再生追従カーソル ON: 再生中は次に歌われる文字の位置へカーソルが移動します"
                    : "再生追従カーソル OFF";
                break;
            case InsertViewAction.SplitLine:
                SplitLineInView();
                break;
            case InsertViewAction.JoinLine:
                JoinLineInView(insertSpace: shift);
                break;
        }
    }

    /// <summary>
    /// 行リスト（根の PreviewKeyDown から）: 挿入ビューと同じ割り当てキーで再生の操作をする（既定は Space・D・A・S・Z・X・F）。
    /// 文字の入力欄などにフォーカスがあるとき（LineListKeyAllowed）と、修飾キーを押しているときは何もしない。
    /// 挿入・行分割・結合のキー（既定は B・N・G・K・/・＼）は挿入ビューだけ（行リストの行の操作は Ctrl のキーで）。
    /// 行リストにフォーカスがあるときの Ctrl+Space もここで受ける。
    /// </summary>
    private void HandleLineListKey(KeyRoutedEventArgs e)
    {
        // Ctrl+Space（再生 / 一時停止）: 行リスト（ListView）にフォーカスがあると、ListView が行の選択の切り替えに使って
        // メニューのアクセラレータに届かないので、ここで受ける
        if (e.Key == Windows.System.VirtualKey.Space && IsKeyDown(Windows.System.VirtualKey.Control)
            && !IsKeyDown(Windows.System.VirtualKey.Shift) && !IsKeyDown(Windows.System.VirtualKey.Menu))
        {
            if (!LineListKeyAllowed(e.Key)) return;
            e.Handled = true;
            MarkKeyHandled(PlayPauseMenuItem);
            TogglePlayPause();
            return;
        }

        if (!_insertKeyLookup.TryGetValue(e.Key, out var action)) return;
        if (action is not (InsertViewAction.PlayPause or InsertViewAction.PlayFromCursor or InsertViewAction.Play or InsertViewAction.Pause
            or InsertViewAction.SeekBack or InsertViewAction.SeekForward or InsertViewAction.FollowToggle))
        {
            return;
        }
        if (IsKeyDown(Windows.System.VirtualKey.Control) || IsKeyDown(Windows.System.VirtualKey.Menu) || IsKeyDown(Windows.System.VirtualKey.Shift)
            || IsKeyDown(Windows.System.VirtualKey.LeftWindows) || IsKeyDown(Windows.System.VirtualKey.RightWindows))
        {
            return;
        }
        if (!LineListKeyAllowed(e.Key)) return;

        e.Handled = true;
        switch (action)
        {
            case InsertViewAction.PlayFromCursor:
                PlayFromSelectedLine();
                break;
            case InsertViewAction.FollowToggle:
                // 行リストでは、再生メニューの「再生位置に追従してハイライト」（再生中の行へのスクロール）の入／切
                FollowToggle.IsChecked = !FollowToggle.IsChecked;
                ViewModel.StatusText = FollowToggle.IsChecked
                    ? "再生位置への追従 ON: 再生中は歌っている行まで行リストをスクロールします"
                    : "再生位置への追従 OFF（行リストをスクロールしません）";
                break;
            default:
                ExecuteInsertViewAction(action, shift: false); // 再生・一時停止・数秒戻る / 進む は挿入ビューと同じ
                break;
        }
    }

    /// <summary>
    /// 行リストの 1 文字のキーを、フォーカスのある部品に渡さずに使ってよいか。文字の入力欄・コンボボックス（頭文字で項目を選ぶ）・
    /// メニューバーでは使わない。Space は、ボタン・チェックボックス（押す）と、行リスト以外の一覧（タブ・パレット・ビューの切り替えなど。選ぶ）でも使わない。
    /// </summary>
    private bool LineListKeyAllowed(Windows.System.VirtualKey key)
    {
        if (FocusManager.GetFocusedElement(Content.XamlRoot) is not DependencyObject focused) return true;
        bool space = key == Windows.System.VirtualKey.Space;
        for (DependencyObject? d = focused; d is not null; d = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(d))
        {
            if (ReferenceEquals(d, LineList) || ReferenceEquals(d, RootGrid)) return true;
            switch (d)
            {
                case TextBox or PasswordBox or RichEditBox or AutoSuggestBox or NumberBox or ComboBox or MenuBar:
                    return false;
                case Microsoft.UI.Xaml.Controls.Primitives.ButtonBase or SplitButton or ToggleSwitch or ListViewBase or SelectorBar when space:
                    return false;
            }
        }
        return false; // 根の下に無い（ポップアップの中など）
    }

    private void OnInsertEditorPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        bool ctrl = (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
                     & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
        bool shift = (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
                      & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;

        // 定型文のキー（N）のあと: 番号（1–0）でその定型文を入れる。ほかのキーはやめる（そのキーの機能は動かさない）
        if (_phrasePending && e.Key is not (Windows.System.VirtualKey.Shift or Windows.System.VirtualKey.Control or Windows.System.VirtualKey.Menu))
        {
            _phrasePending = false;
            e.Handled = true;
            int number = SlotFromKey(e.Key);
            if (number is >= 1 and <= 10 && ViewModel.GetInsertPhrase(number) is string phrase) InsertPhraseInView(phrase);
            else ViewModel.StatusText = "定型文を入れるのをやめました";
            return;
        }

        if (ctrl)
        {
            // Ctrl のキーは行リストと同じ意味（編集・再生メニューのアクセラレータ）。エディタ（TextBox）の単語移動・単語削除より先にここで受け、
            // 同じキーがメニューのアクセラレータにも届いたときは、メニューの側で IsAcceleratorEcho で捨てる
            MenuFlyoutItem item;
            switch (e.Key)
            {
                case Windows.System.VirtualKey.Z:
                    PerformUndo();
                    e.Handled = true;
                    return;
                case Windows.System.VirtualKey.Y:
                    PerformRedo();
                    e.Handled = true;
                    return;
                case Windows.System.VirtualKey.Enter:
                    SplitLineInView();
                    item = SplitLineMenuItem;
                    break;
                case Windows.System.VirtualKey.J:
                    JoinLineInView(insertSpace: shift);
                    item = shift ? JoinLineWithSpaceMenuItem : JoinLineMenuItem;
                    break;
                case Windows.System.VirtualKey.K:
                    InsertEmptyLineInView();
                    item = InsertEmptyLineMenuItem;
                    break;
                case Windows.System.VirtualKey.Delete:
                    DeleteSelectedLinesInView();
                    item = DeleteLinesMenuItem;
                    break;
                case Windows.System.VirtualKey.Space:
                    TogglePlayPause();
                    item = PlayPauseMenuItem;
                    break;
                case Windows.System.VirtualKey.Left when !shift: // Ctrl+Shift+←/→（単語単位の選択）はエディタへ
                    SeekBy(-ViewModel.Settings.SeekSeconds);
                    item = SeekBackMenuItem;
                    break;
                case Windows.System.VirtualKey.Right when !shift:
                    SeekBy(+ViewModel.Settings.SeekSeconds);
                    item = SeekForwardMenuItem;
                    break;
                default:
                    return; // その他の Ctrl 組み合わせは既定処理へ
            }
            MarkKeyHandled(item);
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Windows.System.VirtualKey.Escape:
                SwitchView(MainViewMode.Lines);
                e.Handled = true;
                return;
            case Windows.System.VirtualKey.Back:
            case Windows.System.VirtualKey.Delete:
                TryRun(() =>
                {
                    int? caret = ViewModel.DeleteEmojiAtViewOffset(
                        InsertEditor.SelectionStart,
                        forward: e.Key == Windows.System.VirtualKey.Delete);
                    if (caret is int c) RefreshInsertView(c);
                });
                ScheduleValidation();
                e.Handled = true;
                return;
        }

        // 割り当て可能キー（ファイル > キー割り当て で変更）
        if (_insertKeyLookup.TryGetValue(e.Key, out var action))
        {
            ExecuteInsertViewAction(action, shift);
            e.Handled = true;
            return;
        }

        int slot = SlotFromKey(e.Key);
        if (slot > 0)
        {
            InsertEmojiInView(slot);
            e.Handled = true;
        }
    }

    private void SplitLineInView()
    {
        TryRun(() =>
        {
            int? caret = ViewModel.SplitLineAtViewOffset(InsertEditor.SelectionStart);
            if (caret is int c) RefreshInsertView(c);
        });
        ScheduleValidation();
    }

    /// <summary>
    /// 挿入ビューの簡易行エディタに入力中か（そこで押した Ctrl+J などが編集メニューのショートカットとして届いても、
    /// 挿入ビューの行を分割・結合しないように）。
    /// </summary>
    private bool InsertLineEditorFocused() =>
        ReferenceEquals(FocusManager.GetFocusedElement(Content.XamlRoot), InsertLineEditor);

    private void JoinLineInView(bool insertSpace)
    {
        TryRun(() =>
        {
            int? caret = ViewModel.JoinLineAtViewOffset(InsertEditor.SelectionStart, insertSpace);
            if (caret is int c) RefreshInsertView(c);
        });
        ScheduleValidation();
    }

    /// <summary>挿入ビュー: カーソルのある行の下に空行（ページ区切り）を入れる（Ctrl+K・編集メニュー。カーソルは動かさない）。</summary>
    private void InsertEmptyLineInView()
    {
        int caret = InsertEditor.SelectionStart;
        int li = ViewModel.MapInsertViewOffset(caret) is var (l, _) ? l : ViewModel.Document.Lines.Count - 1;
        TryRun(() =>
        {
            ViewModel.InsertEmptyLineAt(li + 1);
            RefreshInsertView(caret);
        });
        ScheduleValidation();
    }

    /// <summary>
    /// 挿入ビュー: 左の行情報で選んだ行を消す（Ctrl+Delete・編集メニュー）。カーソルは同じ行の同じ位置に残す
    /// （カーソルの行を消したときは、そこへ詰まった行の頭）。
    /// </summary>
    private void DeleteSelectedLinesInView()
    {
        var indexes = SelectedIndexes;
        if (indexes.Count == 0)
        {
            ViewModel.StatusText = "消す行を、左の行情報をクリックして選んでください（Ctrl+Delete で選んだ行を消します）";
            return;
        }
        int caret = InsertEditor.SelectionStart;
        int caretLine = ViewModel.MapInsertViewOffset(caret) is var (l, _) ? l : 0;
        int column = caret - ViewModel.GetInsertViewLineStart(caretLine);
        TryRun(() =>
        {
            ViewModel.DeleteLines(indexes);
            int line = Math.Clamp(caretLine - indexes.Count(i => i < caretLine), 0, Math.Max(0, ViewModel.Document.Lines.Count - 1));
            int start = ViewModel.GetInsertViewLineStart(line);
            RefreshInsertView(indexes.Contains(caretLine) ? start : start + column);
        });
        ScheduleValidation();
    }

    /// <summary>挿入ビューのカーソル位置のタイムタグからメディアを再生する。</summary>
    private void PlayFromInsertCursor()
    {
        TryRun(() =>
        {
            if (ViewModel.FindTimeAtViewOffset(InsertEditor.SelectionStart) is not int cs)
            {
                ViewModel.StatusText = "カーソル位置以降にタイムタグがありません";
                return;
            }
            var session = PlayerWithSource?.PlaybackSession;
            if (session is null)
            {
                ViewModel.StatusText = "メディアが開かれていません（再生 > メディアを開く）";
                return;
            }
            session.Position = TimeSpan.FromSeconds(ViewModel.TagCsToMediaSeconds(cs));
            PlayerWithSource?.Play();
            ViewModel.StatusText = $"カーソル位置 {TimeTag.FormatSigned(cs)} から再生します";
        });
    }

    private void InsertEmojiInView(int slot)
    {
        if (ViewModel.GetSlotEmojiString(slot) is not string emoji)
        {
            ViewModel.StatusText = $"スロット {ViewModels.EmojiSlotViewModel.KeyLabels[slot - 1]} は未設定です（絵文字 > 絵文字リスト編集）";
            return;
        }
        InsertEmojiStringInView(emoji);
    }

    private void UpdateFollowIndicator()
    {
        string key = _insertKeys.TryGetValue(InsertViewAction.FollowToggle, out string? k)
            ? InsertViewKeyMap.KeyLabel(k)
            : "F";
        FollowIndicator.Text = _insertFollow ? $"追従 ON ({key} で解除)" : $"追従 OFF ({key})";
        FollowIndicator.Foreground = _insertFollow
            ? (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources["AccentTextFillColorPrimaryBrush"]
            : (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources["TextFillColorSecondaryBrush"];
    }

    // ------------------------------------------------ 挿入ビューの簡易行エディタ

    /// <summary>簡易行エディタに出している行（無ければ -1）。</summary>
    private int _insertLineEditIndex = -1;

    /// <summary>簡易行エディタにカーソルの行を出す（force=false なら、簡易行エディタで直している最中は書き換えない）。</summary>
    private void UpdateInsertLineEditor(bool force)
    {
        if (!force && InsertLineEditor.FocusState != FocusState.Unfocused) return;
        int li = ViewModel.MapInsertViewOffset(InsertEditor.SelectionStart) is var (l, _) ? l : -1;
        _insertLineEditIndex = li;
        InsertLineLabel.Text = li >= 0 ? $"行 {li + 1}" : "行";
        string raw = li >= 0 ? ViewModel.GetLineRawText(li) : "";
        if (InsertLineEditor.Text != raw) InsertLineEditor.Text = raw;
    }

    private void OnInsertLineApplyClick(object sender, RoutedEventArgs e) => ApplyInsertLineEditor();

    private void OnInsertLineEditClick(object sender, RoutedEventArgs e) => OpenInsertLineEditDialog(-1);

    /// <summary>左の行情報のダブルクリック: その行の編集画面。</summary>
    private void OnGutterRowDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is int index) OpenInsertLineEditDialog(index);
    }

    private bool _lineEditOpen;

    /// <summary>
    /// 行の編集画面（歌詞（タイムタグ付き）と表示開始・終了）を開き、適用したらまとめて反映する（1 回の Ctrl+Z で戻る）。
    /// <paramref name="index"/> が負ならカーソルの行。
    /// </summary>
    private async void OpenInsertLineEditDialog(int index)
    {
        if (_lineEditOpen || !InsertViewActive) return;
        int li = index >= 0 ? index : ViewModel.MapInsertViewOffset(InsertEditor.SelectionStart) is var (l, _) ? l : -1;
        if (li < 0 || li >= ViewModel.Document.Lines.Count) return;
        _lineEditOpen = true;
        try
        {
            var model = ViewModel.Document.Lines[li];
            ViewModel.PlanShowTimes().TryGetValue(li, out var plan);
            string sung = model.IsEmpty
                ? "空行（ページ区切り）です。表示時刻は直せません"
                : $"歌い出し {(model.GetFirstTimeCs() is int f ? FmtCs(f) : "なし")}・歌い終わり {(model.GetLastTimeCs() is int t ? FmtCs(t) : "なし")}"
                  + (model.FontSetName is { Length: > 0 } font ? $"・フォント設定「{font}」" : "");
            var dialog = new LineEditDialog(
                li + 1,
                ViewModel.GetLineRawText(li),
                model.HasManualShowBegin ? FmtCs(model.ShowBeginCs!.Value) : "",
                model.HasManualShowEnd ? FmtCs(model.ShowEndCs!.Value) : "",
                plan is not null ? FmtMs(plan.BeginMs) : "--:--:--",
                plan is not null ? FmtMs(plan.EndMs) : "--:--:--",
                sung,
                !model.IsEmpty)
            { XamlRoot = Content.XamlRoot };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            int caret = InsertEditor.SelectionStart;
            bool changed = false;
            TryRun(() => changed = ViewModel.EditLine(li, dialog.RawText, dialog.BeginCs, dialog.EndCs, dialog.ResetToAuto));
            if (!changed) return;
            ViewModel.StatusText = $"{li + 1} 行目を更新しました（Ctrl+Z で元に戻せます）";
            ViewModel.KeepNoticeBeforeCheck(); // 直したあとのチェックの結果で消えないように
            int start = ViewModel.GetInsertViewLineStart(li);
            int end = start + ViewModel.Document.Lines[li].GetDisplayText().Length;
            RefreshInsertView(index >= 0 ? start : Math.Clamp(caret, start, end));
            ScheduleValidation();
        }
        finally
        {
            _lineEditOpen = false;
            InsertEditor.Focus(FocusState.Programmatic);
            UpdateInsertLineEditor(force: true);
        }
    }

    private void OnInsertLineEditorPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case Windows.System.VirtualKey.Enter:
                ApplyInsertLineEditor();
                e.Handled = true;
                break;
            case Windows.System.VirtualKey.Escape:
                // 直す前に戻して、挿入ビューへ（ビューを閉じる Esc にはしない）
                UpdateInsertLineEditor(force: true);
                InsertEditor.Focus(FocusState.Programmatic);
                e.Handled = true;
                break;
        }
    }

    /// <summary>簡易行エディタの内容をその行に反映し、挿入ビューへ戻る（Ctrl+Z で戻せる）。</summary>
    private void ApplyInsertLineEditor()
    {
        int li = _insertLineEditIndex;
        if (li < 0) return;
        int caret = InsertEditor.SelectionStart;
        TryRun(() =>
        {
            if (!ViewModel.ApplyRawTextToLine(li, InsertLineEditor.Text)) return;
            ViewModel.StatusText = $"行 {li + 1} を更新しました（Ctrl+Z で元に戻せます）";
            ViewModel.KeepNoticeBeforeCheck(); // 直したあとのチェックの結果で消えないように
            int start = ViewModel.GetInsertViewLineStart(li);
            int end = start + (ViewModel.Document.Lines[li].GetDisplayText().Length);
            RefreshInsertView(Math.Clamp(caret, start, end));
            ScheduleValidation();
        });
        InsertEditor.Focus(FocusState.Programmatic);
        UpdateInsertLineEditor(force: true);
    }

    /// <summary>定型文のキー（N）を押して、番号を待っているか。</summary>
    private bool _phrasePending;

    /// <summary>定型文のキー: 番号を待つ（ステータスバーに番号と定型文を出す）。</summary>
    private void BeginPhraseSelect()
    {
        var items = ViewModel.InsertPhraseItems.Where(p => p.KeyLabel.Length > 0).ToList();
        if (items.Count == 0)
        {
            ViewModel.StatusText = "定型文がありません（絵文字 > 定型文の編集... か、パレットの「定型文」の 編集... で登録できます）";
            return;
        }
        _phrasePending = true;
        ViewModel.StatusText = $"定型文: {string.Join("　", items.Select(p => $"{p.KeyLabel} {p.Text}"))}　← 番号を押してください（ほかのキーでやめる）";
    }

    /// <summary>挿入ビューのカーソル位置に定型文を入れる（前後の歌に合わせたタイムタグ）。</summary>
    private void InsertPhraseInView(string phrase)
    {
        TryRun(() =>
        {
            int? caret = ViewModel.InsertPhraseAtViewOffset(InsertEditor.SelectionStart, phrase);
            if (caret is int c)
            {
                RefreshInsertView(c);
                ScheduleValidation();
            }
        });
    }

    /// <summary>パレットの定型文を押したとき。</summary>
    private void OnPhraseClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not ViewModels.PhraseItem item) return;
        if (!InsertViewActive)
        {
            ViewModel.StatusText = "定型文は絵文字挿入ビュー（F2）で入れられます";
            return;
        }
        _phrasePending = false;
        InsertPhraseInView(item.Text);
        InsertEditor.Focus(FocusState.Programmatic);
    }

    /// <summary>定型文の編集（絵文字 > 定型文の編集...・パレットの 編集...）。</summary>
    private async void OnPhraseListClick(object sender, RoutedEventArgs e)
    {
        var dialog = new PhraseListDialog(ViewModel.Settings, filter => ViewModel.BuildFontPickGroups(filter, allOwnFonts: true, clickHint: "押すと、定型文にこのフォント設定を使います")) { XamlRoot = Content.XamlRoot };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        ViewModel.RefreshInsertPhrases();
        ViewModel.StatusText = $"定型文を保存しました（{ViewModel.InsertPhraseItems.Count} 件）";
    }

    private void InsertEmojiStringInView(string emoji)
    {
        TryRun(() =>
        {
            int? caret = ViewModel.InsertEmojiAtViewOffset(InsertEditor.SelectionStart, emoji);
            if (caret is int c)
            {
                RefreshInsertView(c);
                ScheduleValidation();
            }
        });
    }

    /// <summary>
    /// 挿入ビューのテキストを組み立て直してカーソルを設定する。
    /// テキスト再構築で TextBox が勝手にスクロールするため、元のスクロール位置を復元する。
    /// </summary>
    private void RefreshInsertView(int caret)
    {
        var sv = FindDescendant<ScrollViewer>(InsertEditor);
        double? vOffset = sv?.VerticalOffset;
        double? hOffset = sv?.HorizontalOffset;

        SetInsertEditorText(ViewModel.BuildInsertViewText());
        InsertEditor.SelectionStart = Math.Min(Math.Max(0, caret), InsertEditor.Text.Length);
        RefreshInsertGutter();
        UpdateInsertCursorInfo();

        if (sv is not null)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                sv.ChangeView(hOffset, vOffset, null, disableAnimation: true);
                EnsureInsertCaretMarginVisible();
            });
        }
    }

    /// <summary>カーソル行の下（上）に 2 行分の余白が見えるようにスクロールする。</summary>
    private void EnsureInsertCaretMarginVisible()
    {
        var sv = FindDescendant<ScrollViewer>(InsertEditor);
        if (sv is null || _insertViewText.Length == 0) return;

        int totalLines = 1;
        foreach (char c in _insertViewText)
        {
            if (c == '\r') totalLines++;
        }

        int caretPos = Math.Min(InsertEditor.SelectionStart, _insertViewText.Length);
        int caretLine = 0;
        for (int i = 0; i < caretPos; i++)
        {
            if (_insertViewText[i] == '\r') caretLine++;
        }

        double lineHeight = sv.ExtentHeight / totalLines;
        if (lineHeight <= 0 || sv.ViewportHeight <= 0) return;

        const int MarginLines = 2;
        double topNeeded = Math.Max(0, (caretLine - MarginLines) * lineHeight);
        double bottomNeeded = Math.Min(sv.ExtentHeight, (caretLine + 1 + MarginLines) * lineHeight);

        if (bottomNeeded > sv.VerticalOffset + sv.ViewportHeight)
        {
            sv.ChangeView(null, bottomNeeded - sv.ViewportHeight, null, disableAnimation: true);
        }
        else if (topNeeded < sv.VerticalOffset)
        {
            sv.ChangeView(null, topNeeded, null, disableAnimation: true);
        }
    }

    private void OnInsertEditorSelectionChanged(object sender, RoutedEventArgs e)
    {
        if (!InsertViewActive) return;
        EnsureInsertCaretMarginVisible();
        UpdateInsertCursorInfo();
    }

    // ------------------------------------------------ 挿入ビューの行情報・カーソル情報

    private ScrollViewer? _insertEditorScroll;

    /// <summary>エディタ内部の ScrollViewer に行情報欄のスクロール同期を仕込む。</summary>
    private void HookInsertEditorScroll()
    {
        if (_insertEditorScroll is not null) return;
        _insertEditorScroll = FindDescendant<ScrollViewer>(InsertEditor);
        if (_insertEditorScroll is null) return;
        _insertEditorScroll.ViewChanged += (_, _) =>
            InsertGutterScroll.ChangeView(null, _insertEditorScroll.VerticalOffset, null, disableAnimation: true);
        // ウィンドウリサイズ後もスクロール位置の同期を取り直す
        InsertEditor.SizeChanged += (_, _) => ScheduleInsertGutterScrollSync();
    }

    /// <summary>チェック結果の重要度 → 行情報欄の文字色（null は既定色のまま）。</summary>
    private static Microsoft.UI.Xaml.Media.Brush? GutterBrushFor(Core.Validation.IssueSeverity? severity) => severity switch
    {
        Core.Validation.IssueSeverity.Error => ViewModels.LineViewModel.ErrorTimeBrush,
        Core.Validation.IssueSeverity.Warning => ViewModels.LineViewModel.WarningTimeBrush,
        _ => null,
    };

    // プローブで測った「行テキスト → 行の実高さ」キャッシュ（同じ行の再測定を避ける）
    private readonly Dictionary<string, double> _gutterLinePitchCache = new();
    private double _gutterProbeH2 = double.NaN; // 「あ\rあ」2 行のときのプローブ高さ
    private double _gutterProbeBasePitch = 27;

    /// <summary>
    /// プローブ TextBox の高さ = 定数 + Σ各行の実高さ、の定数部分を測定する。
    /// 行によって実高さが微妙に違う（全角記号や特定の漢字がフォールバックフォントを
    /// 引いて行が高くなる）ため、均一な行送りではなく行ごとの実測で積む。
    /// </summary>
    private void EnsureGutterProbeBaseline()
    {
        if (!double.IsNaN(_gutterProbeH2)) return;
        GutterPitchProbe.Text = "あ";
        GutterPitchProbe.UpdateLayout();
        double h1 = GutterPitchProbe.ActualHeight;
        GutterPitchProbe.Text = "あ\rあ";
        GutterPitchProbe.UpdateLayout();
        double h2 = GutterPitchProbe.ActualHeight;
        GutterPitchProbe.Text = "";
        if (h1 < 4 || h2 <= h1 + 4) return; // レイアウト未確定（次回の再構築で再試行）
        _gutterProbeH2 = h2;
        _gutterProbeBasePitch = h2 - h1;
    }

    /// <summary>1 行分のテキストをプローブに入れて、その行のエディタ上の実高さを測る。</summary>
    private double MeasureGutterLinePitch(string lineText)
    {
        if (_gutterLinePitchCache.TryGetValue(lineText, out double cached)) return cached;

        // 対象行を 8 回繰り返して「あ」2 行で挟み、基準（あ 2 行）との差分 ÷ 8 を取る。
        // 単独で測ると空行などで複数行テキスト中の実高さと一致せず、1 回だけの測定では
        // 高さの量子化誤差（±1px 弱）が同じ行の繰り返しで相関して累積するため。
        const int Repeat = 8;
        var sb = new System.Text.StringBuilder("あ");
        for (int i = 0; i < Repeat; i++)
        {
            sb.Append('\r').Append(lineText);
        }
        sb.Append('\r').Append('あ');
        GutterPitchProbe.Text = sb.ToString();
        GutterPitchProbe.UpdateLayout();
        double h = GutterPitchProbe.ActualHeight;
        GutterPitchProbe.Text = "";

        double pitch = (h - _gutterProbeH2) / Repeat;
        if (pitch < 4) return _gutterProbeBasePitch;
        _gutterLinePitchCache[lineText] = pitch;
        return pitch;
    }

    /// <summary>
    /// 行情報欄の幅を想定最大の情報文字列から一度だけ決めて固定する。
    /// Auto 幅のままだと編集のたびに内容の桁数で列幅が伸縮し、
    /// 情報と歌詞の境目が動いて見づらくなるため。
    /// </summary>
    private void EnsureGutterFixedWidth()
    {
        if (!double.IsNaN(InsertGutterScroll.Width)) return;
        var tb = new TextBlock { FontSize = 12, Text = "00:00:00→00:00:00 8888px 888%" };
        tb.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        InsertGutterScroll.Width = Math.Ceiling(tb.DesiredSize.Width) + 8;
    }

    /// <summary>行情報欄（開始→終了時刻・横幅）をドキュメントの現在内容から作り直す。</summary>
    private void RefreshInsertGutter()
    {
        if (!InsertViewActive) return;
        EnsureGutterFixedWidth();
        EnsureGutterProbeBaseline();

        var defaultBrush = (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources["TextFillColorSecondaryBrush"];
        var children = InsertGutterStack.Children;
        children.Clear();

        for (int index = 0; index < ViewModel.Lines.Count; index++)
        {
            var l = ViewModel.Lines[index];

            // エディタに実際に表示される文字列（行末空白の可視化込み）で高さを測る
            string lineText = l.Model.IsEmpty
                ? ""
                : ViewModels.MainViewModel.FormatInsertViewLine(l.Model.GetDisplayText());
            double pitch = double.IsNaN(_gutterProbeH2) ? _gutterProbeBasePitch : MeasureGutterLinePitch(lineText);

            var row = new TextBlock
            {
                FontSize = 12,
                Foreground = defaultBrush,
                TextTrimming = Microsoft.UI.Xaml.TextTrimming.CharacterEllipsis, // 固定幅からはみ出す場合は省略
                VerticalAlignment = VerticalAlignment.Top,
            };

            void AddRun(string text, Microsoft.UI.Xaml.Media.Brush? brush)
            {
                if (text.Length == 0) return;
                var run = new Microsoft.UI.Xaml.Documents.Run { Text = text };
                if (brush is not null) run.Foreground = brush;
                row.Inlines.Add(run);
            }

            if (!l.Model.IsEmpty)
            {
                if (l.Exported)
                {
                    AddRun("✓", null); // エクスポート済み
                }
                // 時間はページ衝突・表示時刻のチェック、横幅は横幅チェックの重要度で色分け（通常ビューの列と同じ規則）
                if (l.TimeText.Length > 0 || l.EndTimeText.Length > 0)
                {
                    AddRun(l.TimeText, GutterBrushFor(l.StartTimeSeverity));
                    AddRun("→", null);
                    AddRun(l.EndTimeText, GutterBrushFor(l.EndTimeSeverity));
                }
                if (l.WidthText.Length > 0)
                {
                    // マージン不足・はみ出しは重要度の色、それ以外でも使用率 90% 超なら警告色で予告
                    var widthBrush = GutterBrushFor(l.WidthSeverity)
                        ?? (l.WidthUsagePercent > 90 ? ViewModels.LineViewModel.WarningTimeBrush : null);
                    AddRun(" ", null);
                    AddRun(l.WidthText, widthBrush);
                }
            }

            // クリックで行選択できるようにホストの Border で包む（透明背景はヒットテスト用）
            var host = new Border
            {
                Height = pitch,
                Background = l.IsSelected ? GutterSelectedBrush : GutterTransparentBrush,
                Child = row,
                Tag = index,
            };
            host.Tapped += OnGutterRowTapped;
            host.RightTapped += OnGutterRowRightTapped;
            host.DoubleTapped += OnGutterRowDoubleTapped;
            children.Add(host);
        }
        // 末尾の余白はエディタ下端（横スクロールバー分）とのずれ吸収用
        children.Add(new Border { Height = 60 });

        ScheduleInsertGutterScrollSync();
    }

    // ------------------------------------------ 挿入ビューの行選択（行情報欄クリック）

    private static readonly Microsoft.UI.Xaml.Media.Brush GutterSelectedBrush =
        new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0x30, 0x00, 0x99, 0xFF));

    private static readonly Microsoft.UI.Xaml.Media.Brush GutterTransparentBrush =
        new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);

    private int _gutterAnchorIndex = -1;
    private bool _gutterRefreshQueued;
    private MenuFlyout? _gutterContextMenu;

    /// <summary>行情報欄の再構築を 1 フレームにまとめて予約する（選択変更の連発対策）。</summary>
    private void QueueGutterRefresh()
    {
        if (!InsertViewActive || _gutterRefreshQueued) return;
        _gutterRefreshQueued = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _gutterRefreshQueued = false;
            RefreshInsertGutter();
        });
    }

    /// <summary>行情報欄クリック: 行選択をトグル（Shift+クリックで範囲選択）。</summary>
    private void OnGutterRowTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not int index) return;
        if (index < 0 || index >= ViewModel.Lines.Count) return;

        bool shift = (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
                      & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;

        if (shift && _gutterAnchorIndex >= 0 && _gutterAnchorIndex < ViewModel.Lines.Count)
        {
            int lo = Math.Min(_gutterAnchorIndex, index);
            int hi = Math.Max(_gutterAnchorIndex, index);
            for (int i = lo; i <= hi; i++)
            {
                var vm = ViewModel.Lines[i];
                if (!LineList.SelectedItems.Contains(vm)) LineList.SelectedItems.Add(vm);
            }
        }
        else
        {
            var vm = ViewModel.Lines[index];
            if (LineList.SelectedItems.Contains(vm))
            {
                LineList.SelectedItems.Remove(vm);
            }
            else
            {
                LineList.SelectedItems.Add(vm);
            }
            _gutterAnchorIndex = index;
        }

        int count = LineList.SelectedItems.Count;
        ViewModel.StatusText = count == 0
            ? "行の選択を解除しました"
            : $"{count} 行選択中（右クリックで分離・エクスポートなどの操作）";
        e.Handled = true;
    }

    /// <summary>行情報欄の右クリック: 未選択行ならその行だけを選択してから行操作メニューを出す。</summary>
    private void OnGutterRowRightTapped(object sender, Microsoft.UI.Xaml.Input.RightTappedRoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not int index) return;
        if (index < 0 || index >= ViewModel.Lines.Count) return;

        var vm = ViewModel.Lines[index];
        if (!LineList.SelectedItems.Contains(vm))
        {
            LineList.SelectedItems.Clear();
            LineList.SelectedItems.Add(vm);
            _gutterAnchorIndex = index;
        }

        _gutterContextMenu ??= BuildGutterContextMenu();
        _gutterContextMenu.ShowAt((FrameworkElement)sender, e.GetPosition((UIElement)sender));
        e.Handled = true;
    }

    /// <summary>挿入ビュー用の行操作メニュー（通常ビューの右クリックメニュー相当）。</summary>
    private MenuFlyout BuildGutterContextMenu()
    {
        var menu = new MenuFlyout();

        var split = new MenuFlyoutItem { Text = "選択行を新しいタブへ分離" };
        split.Click += OnSplitToTabClick;
        menu.Items.Add(split);

        var moveSub = new MenuFlyoutSubItem { Text = "選択行を既存のタブへ移動" };
        menu.Items.Add(moveSub);
        menu.Opening += (_, _) => PopulateMoveToTabItems(moveSub.Items);

        menu.Items.Add(new MenuFlyoutSeparator());

        var export = new MenuFlyoutItem { Text = "選択行をファイルへエクスポート（lrc / rlf / txt 形式）..." };
        export.Click += OnExportFileClick;
        menu.Items.Add(export);

        var exportClip = new MenuFlyoutItem { Text = "選択行をクリップボードへエクスポート" };
        exportClip.Click += OnExportClipboardClick;
        menu.Items.Add(exportClip);

        menu.Items.Add(new MenuFlyoutSeparator());

        var selectUnexported = new MenuFlyoutItem { Text = "未エクスポート行をすべて選択" };
        selectUnexported.Click += OnSelectUnexportedClick;
        menu.Items.Add(selectUnexported);

        var clearMarks = new MenuFlyoutItem { Text = "選択行の済マークを解除" };
        clearMarks.Click += OnClearMarksClick;
        menu.Items.Add(clearMarks);

        var clearSelection = new MenuFlyoutItem { Text = "選択をすべて解除" };
        clearSelection.Click += (_, _) => LineList.SelectedItems.Clear();
        menu.Items.Add(clearSelection);

        return menu;
    }

    /// <summary>行情報欄上のホイールはエディタ側をスクロールさせる（同期ずれ防止）。</summary>
    private void OnGutterWheel(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        HookInsertEditorScroll();
        if (_insertEditorScroll is { } sv)
        {
            int delta = e.GetCurrentPoint(InsertGutterScroll).Properties.MouseWheelDelta;
            sv.ChangeView(null, sv.VerticalOffset - delta, null, disableAnimation: true);
        }
        e.Handled = true;
    }

    private bool _gutterSyncPending;

    /// <summary>エディタのレイアウト確定後に行情報欄のスクロール位置を合わせる。</summary>
    private void ScheduleInsertGutterScrollSync()
    {
        if (_gutterSyncPending) return;
        _gutterSyncPending = true;

        void Handler(object? s, object e)
        {
            InsertEditor.LayoutUpdated -= Handler;
            _gutterSyncPending = false;
            HookInsertEditorScroll();
            if (_insertEditorScroll is { } sv)
            {
                InsertGutterScroll.ChangeView(null, sv.VerticalOffset, null, disableAnimation: true);
            }
        }
        InsertEditor.LayoutUpdated += Handler;
    }

    /// <summary>カーソル位置の行番号と直前・直後のタイムタグを下部バーに表示する。</summary>
    private void UpdateInsertCursorInfo()
    {
        UpdateInsertLineEditor(force: false);
        int offset = InsertEditor.SelectionStart;
        var (prev, next) = ViewModel.GetTagTimesAroundViewOffset(offset);
        static string F(int? cs) => cs is int c ? TimeTag.FormatSigned(c).Trim('[', ']') : "なし";
        InsertCursorInfo.Text = ViewModel.MapInsertViewOffset(offset) is var (li, _)
            ? $"行 {li + 1}　カーソル位置のタグ ─ 直前: {F(prev)}　直後: {F(next)}"
            : "";
    }

    private static T? FindDescendant<T>(Microsoft.UI.Xaml.DependencyObject root) where T : Microsoft.UI.Xaml.DependencyObject
    {
        int count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t) return t;
            if (FindDescendant<T>(child) is T found) return found;
        }
        return null;
    }

    // ------------------------------------------------------------ 絵文字

    private void OnEmojiSlotClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not ViewModels.EmojiSlotViewModel slot) return;
        if (InsertViewActive)
        {
            InsertEmojiInView(slot.Slot);
            InsertEditor.Focus(FocusState.Programmatic);
        }
        else
        {
            InsertEmojiSlot(slot.Slot);
        }
    }

    private bool _suppressSlotReorder;

    private void OnPromoteEmojiClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is EmojiEntry entry)
        {
            TryRun(() => ViewModel.PromoteEmojiToSlot(entry));
        }
    }

    private void OnUnslottedEmojiClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not EmojiEntry entry || entry.ReplaceChar.Length == 0) return;
        if (InsertViewActive)
        {
            InsertEmojiStringInView(entry.ReplaceChar);
            InsertEditor.Focus(FocusState.Programmatic);
        }
        else
        {
            InsertEmojiStringIntoLineEditor(entry.ReplaceChar);
        }
    }

    private async void OnEmojiListClick(object sender, RoutedEventArgs e)
    {
        var dialog = new EmojiListDialog(ViewModel.Settings, ViewModel.Document, filter => ViewModel.BuildFontPickGroups(filter, allOwnFonts: true, clickHint: "押すと、この名前を絵文字の「文字」に入れます")) { XamlRoot = Content.XamlRoot };
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
        {
            ViewModel.RefreshEmojiSlots();
            if (dialog.SongListChanged) ViewModel.MarkModified();
            RefreshN3LinePanel(); // 絵文字の分だけ遅らせる規則の対象が変わり、行設定の自動の表示時刻と説明が変わる
            ScheduleValidation();
        }
    }

    private void OnEmojiRetagClick(object sender, RoutedEventArgs e)
    {
        TryRun(ViewModel.RetagAllEmoji);
        LineEditor.Text = ViewModel.SelectedLine?.RawText ?? "";
        RenderPreview();
        ScheduleValidation();
    }

    /// <summary>キー → スロット番号（1–0 = 1..10, Q–P = 11..20）。0 = 該当なし。</summary>
    private static int SlotFromKey(Windows.System.VirtualKey key) => key switch
    {
        >= Windows.System.VirtualKey.Number1 and <= Windows.System.VirtualKey.Number9 => key - Windows.System.VirtualKey.Number0,
        Windows.System.VirtualKey.Number0 => 10,
        >= Windows.System.VirtualKey.NumberPad1 and <= Windows.System.VirtualKey.NumberPad9 => key - Windows.System.VirtualKey.NumberPad0,
        Windows.System.VirtualKey.NumberPad0 => 10,
        Windows.System.VirtualKey.Q => 11,
        Windows.System.VirtualKey.W => 12,
        Windows.System.VirtualKey.E => 13,
        Windows.System.VirtualKey.R => 14,
        Windows.System.VirtualKey.T => 15,
        Windows.System.VirtualKey.Y => 16,
        Windows.System.VirtualKey.U => 17,
        Windows.System.VirtualKey.I => 18,
        Windows.System.VirtualKey.O => 19,
        Windows.System.VirtualKey.P => 20,
        _ => 0,
    };

    private void OnLineEditorPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        bool ctrl = (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
                     & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;

        int slot = SlotFromKey(e.Key);
        if (slot == 0) return;

        // 行エディタでは Ctrl+数字（1–0）で挿入（素押しの挿入は絵文字挿入ビューで）
        if (ctrl && slot <= 10)
        {
            InsertEmojiSlot(slot);
            e.Handled = true;
        }
    }

    private void InsertEmojiSlot(int slot)
    {
        if (LineEditorOperationBlocked()) return;
        if (ViewModel.GetSlotEmojiString(slot) is not string emoji)
        {
            ViewModel.StatusText = $"スロット {ViewModels.EmojiSlotViewModel.KeyLabels[slot - 1]} は未設定です（絵文字 > 絵文字リスト編集）";
            return;
        }
        InsertEmojiStringIntoLineEditor(emoji);
    }

    private void InsertEmojiStringIntoLineEditor(string emoji)
    {
        if (LineEditorOperationBlocked()) return;
        if (ViewModel.SelectedLine is null)
        {
            ViewModel.StatusText = "行を選択してください";
            return;
        }

        TryRun(() =>
        {
            var result = ViewModel.InsertEmojiIntoRaw(LineEditor.Text, LineEditor.SelectionStart, emoji);
            if (result is not { } r) return;
            LineEditor.Text = r.NewRaw;
            LineEditor.SelectionStart = r.NewCursor;
            RenderPreview();
            ScheduleValidation();
        });
    }

    // ------------------------------------------------------------ プレビュー

    /// <summary>選択行のルビ・絵文字画像付きプレビューを描画する（適用中のフォントを使用）。</summary>
    private void RenderPreview()
    {
        PreviewPanel.Children.Clear();
        var line = ViewModel.SelectedLine?.Model;
        if (line is null) return;

        var previewFont = new Microsoft.UI.Xaml.Media.FontFamily(ViewModel.Settings.FontFamily);
        var previewWeight = ViewModel.Settings.FontBold
            ? Microsoft.UI.Text.FontWeights.Bold
            : Microsoft.UI.Text.FontWeights.Normal;

        var entryByString = ViewModel.GetEffectiveEmojiList()
            .Where(x => x.ReplaceChar.Length > 0)
            .GroupBy(x => x.ReplaceChar)
            .ToDictionary(g => g.Key, g => g.First());
        var matcher = ViewModel.CreateEmojiMatcher();
        var occurrences = matcher.FindOccurrences(line.Chars);
        int occIdx = 0;

        for (int i = 0; i < line.Chars.Count; i++)
        {
            // 絵文字の出現（複数文字の置き換え文字列）は 1 つの画像として描画
            if (occIdx < occurrences.Count && occurrences[occIdx].Start == i)
            {
                var occ = occurrences[occIdx];
                occIdx++;
                i = occ.EndExclusive - 1;

                if (entryByString.TryGetValue(occ.Value, out var emoji) && File.Exists(emoji.ImageBefore))
                {
                    // 絵文字リスト編集のプレビューと同じ式で実機同等のサイズ感にする:
                    // 高さ = フォントサイズ × Zoom%（プレビューの文字サイズ基準）、幅は縦横比、
                    // Fix は実寸相当、縁取り分だけ文字下端より下げる
                    const double previewFontPx = 20;
                    double pscale = previewFontPx / Math.Max(8, ViewModel.Settings.FontSizePx);
                    double edgePx = Math.Max(0, ViewModel.Settings.EdgeSizePx);
                    var opts = emoji.ParseOptions();
                    double iconW, iconH;
                    if (Core.Formats.ImageSizeReader.TryGetSize(emoji.ImageBefore, out int imgW, out int imgH) && imgW > 0 && imgH > 0)
                    {
                        if (opts.Fix)
                        {
                            iconW = imgW * pscale;
                            iconH = imgH * pscale;
                        }
                        else
                        {
                            iconH = previewFontPx * opts.ZoomPercent / 100.0;
                            iconW = iconH * imgW / imgH;
                        }
                    }
                    else
                    {
                        iconW = iconH = previewFontPx * opts.ZoomPercent / 100.0;
                    }
                    PreviewPanel.Children.Add(new Image
                    {
                        Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(emoji.ImageBefore)),
                        Width = iconW,
                        Height = iconH,
                        Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform,
                        VerticalAlignment = VerticalAlignment.Bottom,
                        Margin = new Thickness(
                            Math.Max(0, opts.MarginLeft) * pscale, 0,
                            Math.Max(0, opts.MarginRight) * pscale,
                            (opts.MarginBottom - edgePx) * pscale),
                    });
                }
                else
                {
                    PreviewPanel.Children.Add(new TextBlock
                    {
                        Text = occ.Value,
                        FontSize = 20,
                        FontFamily = previewFont,
                        FontWeight = previewWeight,
                        VerticalAlignment = VerticalAlignment.Bottom,
                    });
                }
                continue;
            }

            var c = line.Chars[i];
            if (c.IsSpacer) continue;

            var cell = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Bottom };
            cell.Children.Add(new TextBlock
            {
                Text = c.Ruby ?? "",
                FontSize = 10,
                FontFamily = previewFont,
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources["TextFillColorSecondaryBrush"],
            });
            cell.Children.Add(new TextBlock
            {
                Text = c.Text,
                FontSize = 20,
                FontFamily = previewFont,
                FontWeight = previewWeight,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            PreviewPanel.Children.Add(cell);
        }
    }

    // ------------------------------------------------------------ 共通

    private void TryRun(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            ViewModel.StatusText = $"エラー: {ex.Message}";
        }
    }
}
