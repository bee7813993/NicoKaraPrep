using NicoKaraPrep.Core.Formats;
using NicoKaraPrep.Core.Model;
using NicoKaraPrep.Core.Project;

namespace NicoKaraPrep.App.ViewModels;

/// <summary>見張るファイルの種類。</summary>
public enum WatchedFileKind
{
    /// <summary>メインの歌詞ファイル（rlf・lrc など。分離タブの行も入っている）。</summary>
    MainLyrics,

    /// <summary>タブの歌詞ファイル（自分のファイルを持つタブのファイル・分離タブを別ファイルへ保存した写し）。</summary>
    TabLyrics,

    /// <summary>ニコカラメーカー3 のプロジェクト（書き出した n3proj。書き出したことが無ければ歌詞と同じフォルダの n3proj）。</summary>
    N3Proj,
}

/// <summary>ほかのアプリでの更新を見張るファイル 1 つ。</summary>
public sealed record WatchedFile(string Path, WatchedFileKind Kind, TabState? Tab)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>ほかのアプリで更新された歌詞ファイルを読み直した結果（<see cref="Tabs"/> は <see cref="LyricsReloadResult.Documents"/> と同じ並び）。</summary>
public sealed record ExternalReload(LyricsReloadResult Result, IReadOnlyList<TabState> Tabs, string Message)
{
    /// <summary>読み直す前に <paramref name="tab"/> の <paramref name="line"/> 行目だった行が、そのタブのどこにあるか（無くなった・別のタブへ移ったなら null）。</summary>
    public int? MapLine(TabState tab, int line)
    {
        int k = Tabs.ToList().IndexOf(tab);
        if (k < 0 || Result.Find(k, line) is not { } to || to.Tab != k) return null;
        return to.Line;
    }
}

/// <summary>
/// ほかのアプリ（RhythmicaLyrics・ニコカラメーカー3）での更新の自動反映。
/// このアプリが読んだ・書いたときのファイルの中身を覚えておき（<see cref="FileStamp"/>）、それと違う中身になったら更新とみなす
/// （このアプリの保存・書き出しは更新に数えない）。見張り自体（FileSystemWatcher・画面に戻ったときの確認）と、
/// 尋ねる帯は MainWindow.ExternalFiles.cs。
/// </summary>
public partial class MainViewModel
{
    private readonly Dictionary<string, FileStamp> _fileStamps = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>メインの歌詞ファイルと同じ中身だったときの、全行（分離タブ含む）の歌詞の書き方（分からなければ null）。</summary>
    private string? _mainSyncKey;

    /// <summary>メインの歌詞ファイルと同じ中身だったときのファイルの指紋（.tttproj に書く。<see cref="SongProject.FileFingerprint"/>）。</summary>
    private string? _mainSyncFingerprint;

    /// <summary>見張るファイルが変わったかもしれないとき（開く・保存・書き出し・タブを開く/閉じる）に発生する。</summary>
    public event EventHandler? WatchedFilesChanged;

    private static string? FullPathOrNull(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>このアプリが読んだ・書いたファイルの今の中身を覚える（ほかのアプリでの更新と見分けるため）。</summary>
    internal void RememberFileStamp(string? path)
    {
        if (FullPathOrNull(path) is not string full) return;
        if (FileStamp.TryRead(full, out var stamp) && stamp is not null) _fileStamps[full] = stamp;
        WatchedFilesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>見張るファイルが変わったかもしれないことを知らせる（タブを閉じたときなど）。</summary>
    private void NotifyWatchedFilesChanged() => WatchedFilesChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>歌詞の書き方（行の設定・済マークは含まない）。保存していない歌詞の変更があるかを見るのに使う。</summary>
    private static string LyricsKey(LyricsDocument doc) => TextEditModeFormat.Write(doc);

    /// <summary>メインの歌詞ファイルと今の全行が同じ中身になったことを覚える（開いた・保存した・読み直したとき）。</summary>
    private void MarkMainSynced()
    {
        string? path = Tabs.FirstOrDefault(t => t.IsMain)?.FilePath;
        _mainSyncKey = path is null ? null : LyricsKey(BuildMergedDocument());
        _mainSyncFingerprint = path is null ? null : SongProject.ComputeFingerprint(path);
        RememberFileStamp(path);
    }

    /// <summary>タブの歌詞と、そのタブのファイル（<see cref="TabState.CopyFilePath"/>）が同じ中身になったことを覚える。</summary>
    private void MarkTabSynced(TabState tab)
    {
        tab.CopySyncKey = LyricsKey(tab == _activeTab ? Document : tab.Document);
        RememberFileStamp(tab.CopyFilePath);
    }

    /// <summary>見張るファイル（メインの歌詞ファイル・タブの歌詞ファイル・n3proj）。</summary>
    public List<WatchedFile> GetWatchedFiles()
    {
        var list = new List<WatchedFile>();
        bool Has(string p) => list.Any(w => string.Equals(w.Path, p, StringComparison.OrdinalIgnoreCase));

        var main = Tabs.FirstOrDefault(t => t.IsMain);
        if (FullPathOrNull(MainFilePath) is string mainPath) list.Add(new WatchedFile(mainPath, WatchedFileKind.MainLyrics, main));
        foreach (var tab in Tabs.Where(t => !t.IsMain))
        {
            if (FullPathOrNull(tab.CopyFilePath) is string p && !Has(p)) list.Add(new WatchedFile(p, WatchedFileKind.TabLyrics, tab));
        }
        if (WatchedN3ProjPath() is string n3 && !Has(n3)) list.Add(new WatchedFile(n3, WatchedFileKind.N3Proj, null));
        return list;
    }

    /// <summary>見張る n3proj（書き出した n3proj、無ければ歌詞ファイルと同じフォルダに 1 つだけある n3proj）。</summary>
    public string? WatchedN3ProjPath()
    {
        if (FullPathOrNull(N3ProjSettings.OutputPath) is string output && File.Exists(output)) return output;
        if (MainFilePath is string mainPath && N3ProjFormat.FindNear(mainPath) is string near) return FullPathOrNull(near);
        return null;
    }

    /// <summary>
    /// 見張りを始めるファイルの今の中身を覚える（まだ覚えていないものだけ）。見張りを始める前の中身は、開いたときに読んでいる
    /// （n3proj は開いたときの自動読み込み・確認画面で読む）ので、更新に数えない。
    /// </summary>
    public void EnsureFileStamps(IEnumerable<WatchedFile> files)
    {
        foreach (var f in files)
        {
            if (_fileStamps.ContainsKey(f.Path)) continue;
            if (FileStamp.TryRead(f.Path, out var stamp) && stamp is not null) _fileStamps[f.Path] = stamp;
        }
    }

    /// <summary>
    /// ほかのアプリで中身が変わったか（このアプリが最後に読んだ・書いた中身と違うか）。
    /// null は読めない（ほかのアプリが書き込み中など。少し待ってもう一度）。無くなったファイルは false（無くなったことでは何もしない）。
    /// </summary>
    public bool? HasExternalChange(string path)
    {
        if (!FileStamp.TryRead(path, out var stamp)) return null;
        if (stamp is null) return false;
        if (!_fileStamps.TryGetValue(path, out var known) || known.SameContent(stamp))
        {
            _fileStamps[path] = stamp; // 初めて見た・更新時刻だけ変わった
            return false;
        }
        return true;
    }

    /// <summary>更新を受け止めた（読み直さずにこのままにした・知らせた）ことを覚え、同じ更新で何度も知らせない。</summary>
    public void AcknowledgeExternalChange(string path)
    {
        if (FileStamp.TryRead(path, out var stamp) && stamp is not null) _fileStamps[path] = stamp;
    }

    /// <summary>
    /// 歌詞ファイルに保存していない歌詞の変更があるか（ファイルと同じ中身だったときから歌詞が変わったか）。
    /// 行の設定（表示時刻・フォントなど）は .tttproj にすぐ保存していて、読み直しても歌詞が同じ行に引き継ぐので数えない。
    /// </summary>
    public bool HasUnsyncedLyrics(WatchedFile file)
    {
        StoreActiveTab();
        switch (file.Kind)
        {
            case WatchedFileKind.MainLyrics:
                return _mainSyncKey is null
                    ? Tabs.Where(t => t.IsMain || !t.OwnFile).Any(t => t.IsModified)
                    : LyricsKey(BuildMergedDocument()) != _mainSyncKey;
            case WatchedFileKind.TabLyrics when file.Tab is { } tab:
                return tab.CopySyncKey is null || LyricsKey(tab.Document) != tab.CopySyncKey;
            default:
                return false;
        }
    }

    /// <summary>
    /// ほかのアプリで更新されたメインの歌詞ファイルを読み直す。分離タブの行はそのタブへ、行の設定は歌詞が同じ行へ引き継ぐ（<see cref="LyricsReload"/>）。
    /// 各タブの Undo で読み直す前に戻せる。読み直したあとは、ファイルと同じ中身（保存していない変更なし）になる。
    /// </summary>
    public ExternalReload ReloadMainFromDisk()
    {
        StoreActiveTab();
        var main = Tabs.First(t => t.IsMain);
        string path = main.FilePath ?? throw new InvalidOperationException("歌詞ファイルを開いていません");
        LyricsDocument fresh;
        if (FormatFromExtension(path) == DocumentFormat.Rlf)
        {
            fresh = RlfFormat.ReadFile(path);
        }
        else
        {
            string text = EncodingDetector.ReadAllText(path, out var detected);
            LrcEncoding = detected;
            fresh = TextEditModeFormat.Parse(text);
        }
        FoldCommonEmojiCopies(fresh, path);

        var group = new List<TabState> { main };
        group.AddRange(Tabs.Where(t => !t.IsMain && !t.OwnFile));
        var result = LyricsReload.Apply(group.Select(t => t.Document).ToList(), fresh);
        ReplaceTabDocuments(group, result);
        foreach (var t in group) t.IsModified = false;
        IsModified = _activeTab.IsModified;
        UpdateTitle();
        MarkMainSynced();
        SaveProject();

        string undo = group.Count > 1 ? "Ctrl+Z（タブごと）" : "Ctrl+Z";
        string message = $"「{Path.GetFileName(path)}」がほかのアプリで更新されたので読み直しました（{DescribeReload(result)}。" +
                         $"行の設定{(group.Count > 1 ? "・タブ分け" : "")}は歌詞が同じ行に引き継ぎました。{undo} で読み直す前に戻せます）";
        StatusText = message;
        return new ExternalReload(result, group, message);
    }

    /// <summary>
    /// ほかのアプリで更新されたタブの歌詞ファイル（自分のファイルを持つタブのファイル・分離タブを別ファイルへ保存した写し）を、そのタブへ読み直す。
    /// 行の設定は歌詞が同じ行へ引き継ぐ。分離タブの写しを読み直したときは、メインの歌詞ファイルへの保存が必要な状態（変更あり）になる。
    /// </summary>
    public ExternalReload ReloadTabFromDisk(TabState tab)
    {
        StoreActiveTab();
        string path = tab.CopyFilePath ?? throw new InvalidOperationException("タブの歌詞ファイルがありません");
        var fresh = ReadLyricsFile(path);
        var group = new List<TabState> { tab };
        // 分離タブは、メインの行と元の位置の順を合わせたまま差し替える（タブを閉じる・上書き保存でメインの行のあいだへ戻すため）
        var result = LyricsReload.Apply(new[] { tab.Document }, fresh, renumber: tab.OwnFile);
        ReplaceTabDocuments(group, result);
        tab.IsModified = !tab.OwnFile; // 分離タブの行はメインの歌詞ファイルの一部なので、保存するまで変更あり
        if (tab == _activeTab) IsModified = tab.IsModified;
        UpdateTitle();
        MarkTabSynced(tab);
        SaveProject();

        string message = $"「{Path.GetFileName(path)}」がほかのアプリで更新されたので、タブ「{tab.Name}」へ読み直しました（{DescribeReload(result)}。" +
                         $"行の設定は歌詞が同じ行に引き継ぎました。{(tab.OwnFile ? "" : "メインの歌詞ファイルへは上書き保存で保存します。")}Ctrl+Z で読み直す前に戻せます）";
        StatusText = message;
        return new ExternalReload(result, group, message);
    }

    /// <summary>タブの文書を読み直したものに差し替える（各タブの Undo に前の文書を積む）。</summary>
    private void ReplaceTabDocuments(List<TabState> group, LyricsReloadResult result)
    {
        UndoSerial++;
        for (int k = 0; k < group.Count; k++)
        {
            var tab = group[k];
            tab.UndoStack.Add(tab.Document); // 前の文書はもう書き換えないので、そのまま積む
            if (tab.UndoStack.Count > MaxUndo) tab.UndoStack.RemoveAt(0);
            tab.RedoStack.Clear();
            tab.Document = result.Documents[k];
        }
        if (group.Contains(_activeTab))
        {
            Document = _activeTab.Document;
            RebuildLines();
            AssignSlotsToSongEmoji();
            RefreshEmojiSlots();
        }
        RestartTimeShiftSession(); // 字幕全体の時刻をずらす欄を開いていれば、ずらした量を数え直す
    }

    /// <summary>読み直しで変わったもの（「タイミングが変わった行 3・増えた行 1」など）。</summary>
    public static string DescribeReload(LyricsReloadResult r)
    {
        var parts = new List<string>();
        if (r.Retimed > 0) parts.Add($"タイミングが変わった行 {r.Retimed}");
        if (r.Edited > 0) parts.Add($"歌詞が変わった行 {r.Edited}");
        if (r.Added > 0) parts.Add($"増えた行 {r.Added}");
        if (r.Removed > 0) parts.Add($"減った行 {r.Removed}");
        return parts.Count == 0 ? "行の変更はありません" : string.Join("・", parts);
    }

    // ------------------------------------------------------------ n3proj

    /// <summary>
    /// n3proj の読み込み確認画面で、最初からチェックが入る項目（<see cref="Views.N3ProjImportDialog"/> の初期選択と同じ。
    /// フォント設定・表示時刻の設定値は入れない）。
    /// </summary>
    public N3ProjImportChoices DefaultN3ProjImportChoices(N3ProjImportPreview preview)
    {
        var s = preview.Settings;
        var (matched, _) = CountMatchedLyricLines(preview);

        string? currentBase = N3ProjSettings.BasePath;
        bool sameBase = currentBase is { Length: > 0 } && SameFullPath(currentBase, preview.Path);

        bool global = Settings.N3ImportIconsGlobal;
        var icons = preview.Icons
            .Where(i => i.ImageExists && DescribeIconImport(i.Entry, global) is "追加" or "置き換え")
            .Select(i => i.Entry.ReplaceChar)
            .ToList();

        string? currentMedia = MediaPath;
        bool mediaAvailable = preview.MediaPath is { Length: > 0 } && preview.MediaExists;
        bool sameMedia = currentMedia is { Length: > 0 } && preview.MediaPath is { Length: > 0 } && SameFullPath(currentMedia, preview.MediaPath);

        return new N3ProjImportChoices
        {
            CheckFont = true,
            LineTimes = matched > 0 && s.LineTimes.Count > 0, // 実際の表示区間は、行の表示時刻と一緒に取り込む（読み込み確認画面と同じ）
            Timing = false,
            LineShowTimes = matched > 0,
            PageLayouts = matched > 0 && CountPageLayoutImports(preview) > 0,
            LineActions = CountLineActionImports(preview).Default is not null,
            ExportBase = currentBase is not { Length: > 0 } || sameBase,
            IconNames = icons,
            IconsGlobal = global,
            Media = mediaAvailable && !sameMedia && (currentMedia is not { Length: > 0 } || !File.Exists(currentMedia)),
        };
    }

    /// <summary>ニコカラメーカー3 で保存された n3proj から自動で取り込む項目（確認画面の既定のうち、設定で選んだもの）。</summary>
    public N3ProjImportChoices AutoN3ProjImportChoices(N3ProjImportPreview preview)
    {
        var items = Settings.N3AutoImportItems;
        var choices = DefaultN3ProjImportChoices(preview);
        choices.CheckFont &= items.CheckFont;
        choices.LineShowTimes &= items.LineShowTimes;
        choices.LineTimes &= choices.LineShowTimes;
        choices.PageLayouts &= items.PageLayouts;
        choices.LineActions &= items.LineActions;
        choices.ExportBase &= items.ExportBase;
        if (!items.Icons) choices.IconNames.Clear();
        choices.Media &= items.Media;
        choices.Timing = items.Timing && preview.Timing is not null;
        if (items.FontSets)
        {
            var names = new HashSet<string>(preview.FontSets.Select(f => f.Name));
            choices.FontSetNames = preview.FontSets
                .Where(f => f.Name.Length > 0 && !N3PageFontSize.IsDerivedName(f.Name, names))
                .Select(f => f.Name)
                .ToList();
        }
        return choices;
    }

    /// <summary>ニコカラメーカー3 で保存された n3proj を、設定の項目で取り込む（確認画面は出さない）。取り込んだ項目を返す。</summary>
    public N3ProjImportChoices AutoImportN3Proj(string path)
    {
        var preview = PrepareN3ProjImport(path);
        var choices = AutoN3ProjImportChoices(preview);
        ApplyN3ProjImport(preview, choices, auto: true);
        RememberFileStamp(path);
        return choices;
    }

    private static bool SameFullPath(string a, string b)
    {
        try
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }
}
