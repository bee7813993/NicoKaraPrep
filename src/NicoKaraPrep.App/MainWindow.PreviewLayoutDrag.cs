using NicoKaraPrep.App.ViewModels;
using NicoKaraPrep.App.Views;
using NicoKaraPrep.Core.Formats;
using NicoKaraPrep.Core.Model;

namespace NicoKaraPrep.App;

/// <summary>
/// メディア再生の字幕のプレビューで字幕の行をドラッグして、その行のページのレイアウト設定（上下余白・左右余白・行間）を変える。
/// レイアウト設定はアプリ共通なので、同じレイアウト設定を使うほかのページ・ほかの曲も変わる。
/// Ctrl を押しながら離したときは、そのレイアウト設定は変えずに、ドラッグした値の新しいレイアウト設定を作り、ドラッグした行のページだけに指定する。
/// Ctrl+Z で戻せる（歌詞の 元に戻す とは別に覚え、表示中のタブの歌詞の履歴のどこで行ったかを添える。歌詞の履歴がその位置にあるときに戻し、
/// そのあとに歌詞を変えていれば、先に歌詞を戻す。ほかでレイアウト設定が変わったら捨てる。Ctrl＋ドラッグは、新しいレイアウトの追加と
/// ページへの指定を 1 回で戻す）。
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>
    /// ドラッグで変えた 1 回分（前と後のレイアウト設定の一覧）。Ctrl＋ドラッグなら、<paramref name="Name"/> は作ったレイアウトの名前、
    /// <paramref name="Pages"/> は新しいレイアウトを指定したページの歌詞の記録（一緒に戻す）。
    /// <paramref name="Tab"/>〜<paramref name="RedoTop"/> は、行った（戻した）ときの表示中のタブの歌詞の履歴の位置（元に戻す・やり直しの履歴の数と、
    /// いちばん上の記録）。戻せる・やり直せるかを、この位置と今の履歴を比べて決める（<see cref="UndoFit"/>・<see cref="RedoFit"/>）。
    /// </summary>
    private sealed record PreviewLayoutChange(
        List<N3Layout> Before, List<N3Layout> After, string Name, string Change, LinkedPageWrites? Pages,
        TabState? Tab = null, int Depth = 0, LyricsDocument? Top = null, int RedoDepth = 0, LyricsDocument? RedoTop = null);

    /// <summary>ドラッグの記録が、今の歌詞の履歴に対してどうか。</summary>
    private enum PreviewFit
    {
        /// <summary>今戻せる（やり直せる）。</summary>
        Ready,

        /// <summary>先に歌詞を戻す（やり直す）。記録は残す（ほかのタブを出しているときも）。</summary>
        Later,

        /// <summary>もう戻せない（そのあとに履歴の下の歌詞まで戻した・歌詞を変えて枝分かれした）。記録を捨てる。</summary>
        Stale,
    }

    private readonly List<PreviewLayoutChange> _previewLayoutUndo = new();
    private readonly List<PreviewLayoutChange> _previewLayoutRedo = new();

    private void InitializePreviewLayoutDrag()
    {
        SubtitlePreview.LayoutDragEnabled = true;
        SubtitlePreview.NewLayoutTarget = "このページだけ";
        SubtitlePreview.LayoutDragStarting += OnPreviewLayoutDragStarting;
        SubtitlePreview.LayoutDragCompleted += OnPreviewLayoutDragCompleted;
    }

    private void OnPreviewLayoutDragStarting(object? sender, LayoutDragStartingEventArgs e)
    {
        if (!ViewModel.N3ProjSettings.MergeLayouts)
        {
            e.Cancel = true;
            ViewModel.StatusText = "この曲は、編集したレイアウト設定をベースへ反映しない設定のため、字幕のプレビューでは動かせません" +
                                   "（エクスポート(X) の n3proj の書き出し画面の「NicoKaraPrep で編集したレイアウト設定をベースへ反映する」を入れると動かせます）";
            return;
        }
        PauseMedia(); // 再生中は行が出たり消えたりするので止める
        string targets = N3LayoutDrag.Targets(e.Line.Layout, e.Line.Row, e.Line.RowsInPage);
        ViewModel.StatusText = targets.Length > 0
            ? $"レイアウト設定「{e.Line.Layout.Name}」の{targets}を変えます（離すと決まります。同じレイアウト設定を使うページすべてが変わります。" +
              "Ctrl を押しながら離すと、このレイアウト設定は変えずに、このページだけの新しいレイアウト設定を作ります）"
            : $"この段は動かせません（レイアウト設定「{e.Line.Layout.Name}」の中央寄せの真ん中の段・中央の段）";
    }

    private void OnPreviewLayoutDragCompleted(object? sender, LayoutDragCompletedEventArgs e)
    {
        if (e.NewLayout)
        {
            ApplyPreviewDragAsNewLayout(e);
            return;
        }
        string change = N3LayoutDrag.DescribeChange(e.Before, e.After);
        var before = N3LayoutHistory.Copy(ViewModel.Settings.N3Layouts);
        if (change.Length == 0 || ViewModel.EnsureEditableLayout(e.After.Name) is not { } layout)
        {
            SubtitlePreview.CancelLayoutDrag();
            return;
        }
        layout.VerticalMarginPx = e.After.VerticalMarginPx;
        layout.HorizontalMarginPx = e.After.HorizontalMarginPx;
        layout.LineSpacePx = e.After.LineSpacePx;
        ViewModel.SaveLayouts(); // 行リストのレイアウトの表示・プレビューを作り直す
        RememberPreviewLayoutChange(new PreviewLayoutChange(before, N3LayoutHistory.Copy(ViewModel.Settings.N3Layouts), e.After.Name, change, null));
        ViewModel.StatusText = $"レイアウト設定「{e.After.Name}」の{change}にしました（字幕のプレビューのドラッグ。続けて Ctrl+Z で戻せます。" +
                               "同じレイアウト設定を使うページすべてが変わります）";
    }

    /// <summary>
    /// Ctrl＋ドラッグ: ドラッグした行のページのレイアウト設定を写し、ドラッグした値にした新しいレイアウト設定（名前はもとの名前＋番号）を作って、
    /// そのページだけに指定する（もとのレイアウト設定と、ほかのページは変えない）。表示中でないタブの行なら、タブを切り替えずにそのタブへ書く。
    /// </summary>
    private void ApplyPreviewDragAsNewLayout(LayoutDragCompletedEventArgs e)
    {
        string change = N3LayoutDrag.DescribeChange(e.Before, e.After);
        if (change.Length == 0)
        {
            SubtitlePreview.CancelLayoutDrag();
            return;
        }
        // ドラッグした行のページ（字幕のプレビューのタブ・ページの番号は、レイアウト設定ビューのページの一覧と同じ数え方）
        var page = ViewModel.GetLayoutPages().FirstOrDefault(p => p.TabIndex == e.Line.Tab && p.PageIndex == e.Line.Page);
        if (page is null)
        {
            SubtitlePreview.CancelLayoutDrag();
            ViewModel.StatusText = "ドラッグした行のページが見つからなかったため、新しいレイアウト設定は作りませんでした";
            return;
        }

        var before = N3LayoutHistory.Copy(ViewModel.Settings.N3Layouts);
        var pages = new LinkedPageWrites();
        N3Layout layout;
        int lines;
        try
        {
            layout = ViewModel.AddDerivedLayout(e.After, new[] { page.Tab });
            lines = ViewModel.SetPageLinesLayout(page.Tab, page.Lines, layout.Name);
            if (lines > 0) pages.Add(page.Tab);
        }
        catch (Exception ex)
        {
            SubtitlePreview.CancelLayoutDrag();
            RefreshAfterPreviewPageLayout(lyricsRestored: false);
            ViewModel.StatusText = $"エラー: 新しいレイアウト設定を作れませんでした（{ex.Message}）";
            return;
        }
        RefreshAfterPreviewPageLayout(lyricsRestored: false);
        RememberPreviewLayoutChange(new PreviewLayoutChange(before, N3LayoutHistory.Copy(ViewModel.Settings.N3Layouts), layout.Name, change, pages));
        string where = ReferenceEquals(page.Tab, ViewModel.ActiveTab) ? "" : $"タブ「{page.TabName}」の";
        ViewModel.StatusText = $"レイアウト設定「{e.Before.Name}」を写して値を変えた（{change}）新しいレイアウト設定「{layout.Name}」を作り、" +
                               $"{where}このページ（{lines} 行）に指定しました（字幕のプレビューの Ctrl＋ドラッグ。続けて Ctrl+Z で作成と指定の両方を戻せます。" +
                               "名前はレイアウト設定ビュー（F4）で変えられます）";
    }

    /// <summary>ドラッグの記録を、今の歌詞の履歴の位置を添えて覚える（やり直しの記録は捨てる）。</summary>
    private void RememberPreviewLayoutChange(PreviewLayoutChange change)
    {
        _previewLayoutUndo.Add(AtLyricsPosition(change));
        if (_previewLayoutUndo.Count > 50) _previewLayoutUndo.RemoveAt(0);
        _previewLayoutRedo.Clear();
    }

    /// <summary>
    /// ページへのレイアウトの指定を変えたあと（Ctrl＋ドラッグ・その 元に戻す とやり直し）: 行リストのレイアウトの表示・手動指定の印・字幕のプレビュー・
    /// 行設定と右のパネルを作り直す（チェックはしないので、ステータスバーの知らせは消えない。右のパネルでのページへの指定と同じ）。
    /// <paramref name="lyricsRestored"/> なら、表示中のタブの歌詞を戻した・やり直したので、行の編集欄なども読み直す。
    /// </summary>
    private void RefreshAfterPreviewPageLayout(bool lyricsRestored)
    {
        if (lyricsRestored)
        {
            if (InsertViewActive) RefreshInsertView(InsertEditor.SelectionStart);
            LineEditor.Text = ViewModel.SelectedLine?.RawText ?? "";
            RenderPreview();
        }
        foreach (var l in ViewModel.Lines) l.RaiseOverrideMark();
        TryRun(ViewModel.UpdateLineFonts);
        _layoutRefreshTimer?.Stop(); // レイアウト設定の保存で予約された作り直し（同じこと）は、いましたので取りやめる
        _n3LayoutNamesKey = null;
        RefreshN3LinePanel();
        LineSide.RefreshPagePane();
    }

    /// <summary>記録に、今の表示中のタブの歌詞の履歴の位置（元に戻す・やり直しの履歴の数と、いちばん上の記録）を添える。</summary>
    private PreviewLayoutChange AtLyricsPosition(PreviewLayoutChange change)
    {
        var tab = ViewModel.ActiveTab;
        return change with
        {
            Tab = tab,
            Depth = tab.UndoStack.Count,
            Top = tab.UndoStack.Count > 0 ? tab.UndoStack[^1] : null,
            RedoDepth = tab.RedoStack.Count,
            RedoTop = tab.RedoStack.Count > 0 ? tab.RedoStack[^1] : null,
        };
    }

    /// <summary>
    /// 元に戻す の記録を今戻せるか。記録したときの位置の記録（履歴の Depth 番目）がそのまま残っていて、履歴の数も同じなら戻せる。
    /// 数が多ければ、そのあとに歌詞を変えたので先に歌詞を戻す。少ない・その位置の記録が替わっていれば、もう戻せない。
    /// 表示中のタブが違えば、そのタブの歌詞を先に戻す（記録は残す）。
    /// </summary>
    private PreviewFit UndoFit(PreviewLayoutChange change)
    {
        var tab = ViewModel.ActiveTab;
        if (!ReferenceEquals(tab, change.Tab)) return PreviewFit.Later;
        int n = tab.UndoStack.Count;
        if (n < change.Depth || (change.Depth > 0 && !ReferenceEquals(tab.UndoStack[change.Depth - 1], change.Top))) return PreviewFit.Stale;
        if (n > change.Depth) return PreviewFit.Later;
        return change.Pages is { CanUndo: false } ? PreviewFit.Stale : PreviewFit.Ready;
    }

    /// <summary>
    /// やり直しの記録を今やり直せるか（戻したときの位置で見る）。歌詞のやり直しの履歴が多ければ、先に歌詞をやり直す。少ない・いちばん上の記録が
    /// 替わっていれば、そのあとに歌詞を変えた（やり直しの履歴が捨てられた）ので、もうやり直せない。
    /// </summary>
    private PreviewFit RedoFit(PreviewLayoutChange change)
    {
        var tab = ViewModel.ActiveTab;
        if (!ReferenceEquals(tab, change.Tab)) return PreviewFit.Later;
        int r = tab.RedoStack.Count;
        if (r < change.RedoDepth || (change.RedoDepth > 0 && !ReferenceEquals(tab.RedoStack[change.RedoDepth - 1], change.RedoTop))) return PreviewFit.Stale;
        if (r > change.RedoDepth) return PreviewFit.Later;
        if (tab.UndoStack.Count != change.Depth) return PreviewFit.Stale;
        return change.Pages is { CanRedo: false } ? PreviewFit.Stale : PreviewFit.Ready;
    }

    /// <summary>
    /// 歌詞の履歴が、字幕のプレビューのドラッグをした位置にあれば、レイアウト設定を前の値に戻す（戻したら true）。Ctrl＋ドラッグなら、ページへの指定も戻す。
    /// そのあとに歌詞を変えていれば false（先に歌詞を戻す。ドラッグの記録は残すので、歌詞を戻していくと、その位置で戻せる）。
    /// もう戻せない記録は捨てる。ほかでレイアウト設定が変わっていたら、覚えていた分をすべて捨てる。
    /// </summary>
    private bool TryUndoPreviewLayoutDrag()
    {
        PreviewLayoutChange? top = null;
        while (_previewLayoutUndo.Count > 0)
        {
            var last = _previewLayoutUndo[^1];
            if (!SameLayouts(last.After))
            {
                _previewLayoutUndo.Clear();
                _previewLayoutRedo.Clear();
                return false;
            }
            var fit = UndoFit(last);
            if (fit == PreviewFit.Later) return false;
            _previewLayoutUndo.RemoveAt(_previewLayoutUndo.Count - 1);
            if (fit == PreviewFit.Ready)
            {
                top = last;
                break;
            }
        }
        if (top is null) return false;
        RestoreLayouts(top.Before);
        if (top.Pages is { } pages)
        {
            bool active = ActiveTabChanged(() => pages.Undo(ViewModel));
            RefreshAfterPreviewPageLayout(active);
        }
        _previewLayoutRedo.Add(AtLyricsPosition(top));
        ViewModel.StatusText = top.Pages is null
            ? $"レイアウト設定「{top.Name}」の変更（{top.Change}）を元に戻しました（Ctrl+Y でやり直し）"
            : $"新しいレイアウト設定「{top.Name}」（{top.Change}）の作成とページへの指定を元に戻しました（Ctrl+Y でやり直し）";
        return true;
    }

    /// <summary>歌詞の履歴が、字幕のプレビューのドラッグを戻した位置にあれば、やり直す（やり直したら true）。</summary>
    private bool TryRedoPreviewLayoutDrag()
    {
        PreviewLayoutChange? top = null;
        while (_previewLayoutRedo.Count > 0)
        {
            var last = _previewLayoutRedo[^1];
            var fit = SameLayouts(last.Before) ? RedoFit(last) : PreviewFit.Stale;
            if (fit == PreviewFit.Later) return false;
            if (fit == PreviewFit.Stale)
            {
                _previewLayoutRedo.Clear(); // 枝分かれしたので、ほかのやり直しの記録も捨てる
                return false;
            }
            _previewLayoutRedo.RemoveAt(_previewLayoutRedo.Count - 1);
            top = last;
            break;
        }
        if (top is null) return false;
        RestoreLayouts(top.After);
        if (top.Pages is { } pages)
        {
            bool active = ActiveTabChanged(() => pages.Redo(ViewModel));
            RefreshAfterPreviewPageLayout(active);
        }
        _previewLayoutUndo.Add(AtLyricsPosition(top));
        ViewModel.StatusText = top.Pages is null
            ? $"レイアウト設定「{top.Name}」の変更（{top.Change}）をやり直しました"
            : $"新しいレイアウト設定「{top.Name}」（{top.Change}）の作成とページへの指定をやり直しました";
        return true;
    }

    /// <summary>歌詞を戻す・やり直す操作をして、表示中のタブの歌詞が入れ替わったか（歌詞の履歴の数が動いたか）。</summary>
    private bool ActiveTabChanged(Action action)
    {
        long serial = ViewModel.UndoSerial;
        action();
        return ViewModel.UndoSerial != serial;
    }

    private bool SameLayouts(List<N3Layout> layouts) =>
        N3LayoutHistory.Signature(ViewModel.Settings.N3Layouts) == N3LayoutHistory.Signature(layouts);

    private void RestoreLayouts(List<N3Layout> layouts)
    {
        ViewModel.Settings.N3Layouts.Clear();
        ViewModel.Settings.N3Layouts.AddRange(N3LayoutHistory.Copy(layouts));
        ViewModel.SaveLayouts();
    }
}
