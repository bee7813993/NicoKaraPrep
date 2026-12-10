using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NicoKaraPrep.App.Services;
using NicoKaraPrep.App.ViewModels;

namespace NicoKaraPrep.App;

/// <summary>
/// ほかのアプリでの更新の自動反映（RhythmicaLyrics で保存した歌詞ファイル・ニコカラメーカー3 で保存した n3proj）。
/// 見張るファイルは ViewModel が決め（<see cref="MainViewModel.GetWatchedFiles"/>）、書き込みを見つけたら（FileSystemWatcher と、
/// 画面に戻ったときの確認）、このアプリが最後に読んだ・書いた中身と比べて、本当に変わったものだけを反映する。
/// <list type="bullet">
/// <item>歌詞ファイル: 保存していない歌詞の変更が無ければ読み直す（設定でオフなら帯で知らせる）。変更があれば、読み直すかを帯で尋ねる。</item>
/// <item>n3proj: 設定の項目を確認画面なしで取り込む（設定でオフなら帯で知らせ、押すと読み込み確認画面）。</item>
/// </list>
/// 確認画面などを開いているあいだは待ち、閉じてから反映する。
/// </summary>
public sealed partial class MainWindow
{
    private ExternalFileWatcher? _fileWatcher;

    /// <summary>確かめる・反映するのを待っているファイル（見つけた順）。</summary>
    private readonly List<string> _pendingExternal = new();

    /// <summary>読めなかった（書き込み中・読み込みに失敗した）ファイルの、もう一度試した回数。</summary>
    private readonly Dictionary<string, int> _externalAttempts = new(StringComparer.OrdinalIgnoreCase);

    private DispatcherQueueTimer? _externalRetryTimer;
    private bool _watchRefreshQueued;

    /// <summary>帯で知らせている・尋ねているファイル（帯を出していなければ null）。</summary>
    private WatchedFile? _externalBarFile;

    /// <summary>読み直し・取り込みを何回試すか（ほかのアプリが書き終えていないうちに読んだときなど）。</summary>
    private const int ExternalMaxAttempts = 5;

    private void InitializeExternalFileWatch()
    {
        _fileWatcher = new ExternalFileWatcher(DispatcherQueue);
        _fileWatcher.Changed += QueueExternalChanges;

        _externalRetryTimer = DispatcherQueue.CreateTimer();
        _externalRetryTimer.Interval = TimeSpan.FromMilliseconds(1000);
        _externalRetryTimer.IsRepeating = false;
        _externalRetryTimer.Tick += (_, _) => ProcessExternalChanges();

        // 開く・保存・書き出し・タブを開く/閉じるで見張るファイルが変わる（操作の途中で呼ばれるので、終わってから入れ替える）
        ViewModel.WatchedFilesChanged += (_, _) =>
        {
            if (_watchRefreshQueued) return;
            _watchRefreshQueued = true;
            DispatcherQueue.TryEnqueue(() =>
            {
                _watchRefreshQueued = false;
                RefreshFileWatches();
            });
        };

        // 画面に戻ったとき（RhythmicaLyrics・ニコカラメーカー3 から切り替えたとき）にも確かめる（見張れないフォルダや、見落としのため）
        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) return;
            QueueExternalChanges(ViewModel.GetWatchedFiles().Select(f => f.Path).ToList());
        };
        Closed += (_, _) => _fileWatcher?.Dispose();
    }

    /// <summary>見張るファイルを今の文書に合わせる（初めて見張るファイルは今の中身を覚える）。</summary>
    private void RefreshFileWatches()
    {
        if (_fileWatcher is null) return;
        var files = ViewModel.GetWatchedFiles();
        ViewModel.EnsureFileStamps(files);
        _fileWatcher.SetPaths(files.Select(f => f.Path));
    }

    private void QueueExternalChanges(IReadOnlyList<string> paths)
    {
        foreach (var p in paths)
        {
            if (!_pendingExternal.Contains(p, StringComparer.OrdinalIgnoreCase)) _pendingExternal.Add(p);
        }
        ProcessExternalChanges();
    }

    /// <summary>待っているファイルを確かめ、変わっていれば反映する（読めないものは少し待ってもう一度）。</summary>
    private void ProcessExternalChanges()
    {
        _externalRetryTimer?.Stop();
        if (_pendingExternal.Count == 0) return;

        // 確認画面などを開いているあいだは待つ（開いている画面は今の歌詞・設定で作っていて、閉じるときにそれを書き戻すものがあるため）
        if (IsModalDialogOpen())
        {
            _externalRetryTimer?.Start();
            return;
        }

        var files = ViewModel.GetWatchedFiles();
        bool retry = false;
        foreach (var path in _pendingExternal.ToList())
        {
            var file = files.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
            if (file is null)
            {
                // もう見張っていない（ほかの曲を開いた・タブを閉じた）
                _pendingExternal.Remove(path);
                _externalAttempts.Remove(path);
                continue;
            }
            if (_externalBarFile is { } shown && string.Equals(shown.Path, path, StringComparison.OrdinalIgnoreCase))
            {
                // 帯で尋ねているファイルがまた更新された: 帯はそのまま（押したときに今の中身を読む）
                ViewModel.AcknowledgeExternalChange(path);
                _pendingExternal.Remove(path);
                continue;
            }

            bool? changed = ViewModel.HasExternalChange(path);
            if (changed is null)
            {
                retry |= CountAttempt(path); // 書き込み中で読めない
                continue;
            }
            if (changed == false)
            {
                _pendingExternal.Remove(path);
                _externalAttempts.Remove(path);
                continue;
            }

            var outcome = HandleExternalChange(file);
            if (outcome == ExternalOutcome.Failed)
            {
                retry |= CountAttempt(path); // 読み込みに失敗した（書き終えていなかったなど）
                continue;
            }
            _externalAttempts.Remove(path);
            if (outcome == ExternalOutcome.Done) _pendingExternal.Remove(path);
            // Deferred（ほかのファイルを帯で尋ねている）は、帯を閉じてから確かめ直す
        }
        if (retry) _externalRetryTimer?.Start();
    }

    /// <summary>もう一度試す回数を数える。試せるなら true、回数を超えたら待つのをやめて false。</summary>
    private bool CountAttempt(string path)
    {
        int n = _externalAttempts.GetValueOrDefault(path) + 1;
        if (n <= ExternalMaxAttempts)
        {
            _externalAttempts[path] = n;
            return true;
        }
        _externalAttempts.Remove(path);
        _pendingExternal.Remove(path);
        ViewModel.AcknowledgeExternalChange(path); // 同じ中身でくり返さない
        return false;
    }

    private enum ExternalOutcome
    {
        /// <summary>反映した・帯で知らせた（もう待たない）。</summary>
        Done,

        /// <summary>ほかのファイルを帯で尋ねているので、あとで確かめ直す。</summary>
        Deferred,

        /// <summary>読み込みに失敗した（もう一度試す）。</summary>
        Failed,
    }

    private ExternalOutcome HandleExternalChange(WatchedFile file)
    {
        switch (file.Kind)
        {
            case WatchedFileKind.MainLyrics:
            case WatchedFileKind.TabLyrics:
            {
                bool unsaved = ViewModel.HasUnsyncedLyrics(file) || LineEditorHasPendingEdit();
                if (ViewModel.Settings.AutoReloadLyrics && !unsaved)
                {
                    return ReloadFromDisk(file, quiet: true) ? ExternalOutcome.Done : ExternalOutcome.Failed;
                }
                return ShowExternalBar(file, unsaved) ? ExternalOutcome.Done : ExternalOutcome.Deferred;
            }
            case WatchedFileKind.N3Proj:
                if (ViewModel.Settings.N3AutoImport)
                {
                    return AutoImportN3Proj(file.Path) ? ExternalOutcome.Done : ExternalOutcome.Failed;
                }
                return ShowExternalBar(file, unsaved: false) ? ExternalOutcome.Done : ExternalOutcome.Deferred;
            default:
                return ExternalOutcome.Done;
        }
    }

    /// <summary>行エディタ（行リストの下の欄）に、まだ行へ反映していない書きかけがあるか（読み直すと消えるので尋ねる）。</summary>
    private bool LineEditorHasPendingEdit() =>
        ViewModel.SelectedLine is { } line && LineEditor.Text != line.RawText;

    /// <summary>
    /// 歌詞ファイルを読み直して画面を作り直す（選んでいた行は、読み直したあとの同じ行を選ぶ）。読み込みに失敗したら false。
    /// quiet なら失敗をステータスバーに出さない（もう一度試すため）。
    /// </summary>
    private bool ReloadFromDisk(WatchedFile file, bool quiet)
    {
        var activeTab = ViewModel.ActiveTab;
        int? selected = ViewModel.SelectedLine?.Index;
        int caret = InsertViewActive ? InsertEditor.SelectionStart : 0;

        ExternalReload reload;
        try
        {
            reload = file.Kind == WatchedFileKind.MainLyrics
                ? ViewModel.ReloadMainFromDisk()
                : ViewModel.ReloadTabFromDisk(file.Tab ?? throw new InvalidOperationException("タブがありません"));
        }
        catch (Exception ex)
        {
            DebugLog($"ほかのアプリで更新されたファイルの読み直しで例外: {file.Path}: {ex}");
            if (!quiet) ViewModel.StatusText = $"エラー: 「{file.FileName}」を読み直せませんでした: {Core.ErrorText.Describe(ex)}";
            return false;
        }

        // 画面の作り直し（元に戻したときと同じ。表示中のタブ・ビューはそのまま）
        SyncTabSelection();
        if (InsertViewActive) RefreshInsertView(caret);
        if (selected is int s && reload.MapLine(activeTab, s) is int line) SelectLineAt(line);
        LineEditor.Text = ViewModel.SelectedLine?.RawText ?? "";
        RenderPreview();
        RefreshN3LinePanel();
        NotifyLayoutViewDocumentChanged();
        ViewModel.KeepNoticeBeforeCheck(); // 「読み直しました」がチェックの結果で消えないように
        ScheduleValidation();
        return true;
    }

    /// <summary>ニコカラメーカー3 で保存された n3proj を設定の項目で取り込み、画面を作り直す。読み込みに失敗したら false。</summary>
    private bool AutoImportN3Proj(string path)
    {
        N3ProjImportChoices choices;
        try
        {
            choices = ViewModel.AutoImportN3Proj(path);
        }
        catch (Exception ex)
        {
            DebugLog($"ニコカラメーカー3 で保存された n3proj の取り込みで例外: {path}: {ex}");
            return false;
        }
        AfterN3ProjImported(path, choices, lyricsNote: null, addRecent: false);
        return true;
    }

    // ------------------------------------------------------------ 帯

    /// <summary>
    /// 帯で知らせる・尋ねる（ほかのファイルを尋ねているあいだは出さずに false）。
    /// unsaved は、歌詞ファイルに保存していない歌詞の変更がある（読み直すと今の歌詞がファイルのものになる）とき。
    /// </summary>
    private bool ShowExternalBar(WatchedFile file, bool unsaved)
    {
        if (_externalBarFile is not null) return false;
        _externalBarFile = file;
        ViewModel.AcknowledgeExternalChange(file.Path); // 帯を出しているあいだ、同じ更新で何度も知らせない

        string where = file.Kind == WatchedFileKind.TabLyrics && file.Tab is { } tab ? $"（タブ「{tab.Name}」）" : "";
        if (file.Kind == WatchedFileKind.N3Proj)
        {
            ExternalChangeBar.Title = $"「{file.FileName}」がニコカラメーカー3 などで保存されました";
            ExternalChangeBar.Message = "読み込み確認画面で、取り込む項目を選べます（ファイル > 設定 で、自動で取り込むようにできます）。";
            ExternalChangeBar.Severity = InfoBarSeverity.Informational;
            ExternalApplyButton.Content = "取り込む...";
            ExternalDismissButton.Content = "閉じる";
        }
        else if (unsaved)
        {
            ExternalChangeBar.Title = $"「{file.FileName}」{where}がほかのアプリで更新されました";
            ExternalChangeBar.Message = "歌詞ファイルに保存していない歌詞の変更があります。読み直すと、歌詞とタイミングはファイルのものになり、" +
                                        "行の設定（表示時刻・フォントなど）は歌詞が同じ行に引き継ぎます（Ctrl+Z で読み直す前に戻せます）。";
            ExternalChangeBar.Severity = InfoBarSeverity.Warning;
            ExternalApplyButton.Content = "読み直す";
            ExternalDismissButton.Content = "このままにする";
        }
        else
        {
            ExternalChangeBar.Title = $"「{file.FileName}」{where}がほかのアプリで更新されました";
            ExternalChangeBar.Message = "読み直すと、行の設定（表示時刻・フォントなど）は歌詞が同じ行に引き継ぎます（Ctrl+Z で読み直す前に戻せます。" +
                                        "ファイル > 設定 で、自動で読み直すようにできます）。";
            ExternalChangeBar.Severity = InfoBarSeverity.Informational;
            ExternalApplyButton.Content = "読み直す";
            ExternalDismissButton.Content = "閉じる";
        }
        ExternalChangeBar.IsOpen = true;
        return true;
    }

    private void CloseExternalBar()
    {
        _externalBarFile = null;
        ExternalChangeBar.IsOpen = false;
        // 帯を出しているあいだに待たせた更新を確かめる
        if (_pendingExternal.Count > 0) DispatcherQueue.TryEnqueue(ProcessExternalChanges);
    }

    private async void OnExternalApplyClick(object sender, RoutedEventArgs e)
    {
        if (_externalBarFile is not { } shown) return;
        CloseExternalBar();
        // 帯を出してからタブを閉じた・ほかの曲を開いたときは、今の見張りの中から探し直す
        var file = ViewModel.GetWatchedFiles().FirstOrDefault(f => string.Equals(f.Path, shown.Path, StringComparison.OrdinalIgnoreCase));
        if (file is null || !File.Exists(file.Path))
        {
            ViewModel.StatusText = $"「{shown.FileName}」は今は開いていないか、見つかりません";
            return;
        }
        if (file.Kind == WatchedFileKind.N3Proj)
        {
            await ImportN3ProjAsync(file.Path);
            ViewModel.AcknowledgeExternalChange(file.Path); // 確認画面で読んだ中身
            return;
        }
        ReloadFromDisk(file, quiet: false);
    }

    private void OnExternalDismissClick(object sender, RoutedEventArgs e)
    {
        if (_externalBarFile is { } shown && shown.Kind != WatchedFileKind.N3Proj)
        {
            ViewModel.StatusText = $"「{shown.FileName}」は読み直していません（上書き保存すると、ほかのアプリで直した内容はこのアプリの内容で上書きされます）";
        }
        CloseExternalBar();
    }
}
