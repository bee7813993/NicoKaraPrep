using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using NicoKaraPrep.Core.Formats;
using NicoKaraPrep.Core.Model;
using NicoKaraPrep.Core.Project;
using NicoKaraPrep.Core.Validation;

namespace NicoKaraPrep.App.ViewModels;

/// <summary>読み書きするファイルの形式。</summary>
public enum DocumentFormat
{
    Lrc,
    Rlf,
}

public partial class MainViewModel : ObservableObject
{
    public const string AppName = "NicoKaraPrep";

    [ObservableProperty]
    private LineViewModel? selectedLine;

    [ObservableProperty]
    private string statusText = "ファイルを開くか、クリップボードから貼り付けてください";

    [ObservableProperty]
    private string windowTitle = AppName;

    [ObservableProperty]
    private bool isModified;

    public ObservableCollection<LineViewModel> Lines { get; } = new();

    public ObservableCollection<ValidationIssue> Issues { get; } = new();

    public LyricsDocument Document { get; private set; } = new();

    // ------------------------------------------------------------ タブ

    /// <summary>ドキュメントタブ（先頭は常にメイン）。</summary>
    public ObservableCollection<TabState> Tabs { get; } = new();

    private TabState _activeTab;

    public MainViewModel()
    {
        _activeTab = new TabState { IsMain = true };
        Tabs.Add(_activeTab);
    }

    public TabState ActiveTab => _activeTab;

    public int ActiveTabIndex => Tabs.IndexOf(_activeTab);

    public bool ActiveTabIsMain => _activeTab.IsMain;

    /// <summary>アクティブタブの内容をタブ状態へ書き戻す（切替・保存の前に呼ぶ）。</summary>
    private void StoreActiveTab()
    {
        _activeTab.Document = Document;
        _activeTab.FilePath = CurrentFilePath;
        _activeTab.Format = CurrentFormat;
        _activeTab.IsModified = IsModified;
    }

    private void ActivateTab(TabState tab)
    {
        _activeTab = tab;
        Document = tab.Document;
        CurrentFilePath = tab.FilePath;
        CurrentFormat = tab.Format;
        IsModified = tab.IsModified;
        RebuildLines();
        RefreshEmojiSlots();
        UpdateTitle();
    }

    public void SwitchTab(int index)
    {
        if (index < 0 || index >= Tabs.Count || Tabs[index] == _activeTab) return;
        StoreActiveTab();
        ActivateTab(Tabs[index]);
        StatusText = $"タブ「{_activeTab.Name}」に切り替えました";
    }

    /// <summary>
    /// 選択行を新しいタブへ移動して分離する。タブを閉じるとメインへ戻る。
    /// </summary>
    public TabState? SplitSelectedToNewTab(IReadOnlyList<int> indexes)
    {
        if (indexes.Count == 0) return null;
        if (indexes.Count >= Document.Lines.Count(l => !l.IsEmpty))
        {
            StatusText = "すべての行を分離することはできません";
            return null;
        }

        // 元の位置へ戻すためのキーが未設定なら振っておく（他の分離タブが無いときだけ。
        // 分離タブがあるときに振り直すと既存タブのキーと整合しなくなる。自分のファイルを持つタブの行はメインへ戻さないので関係しない）
        if (!HasSplitTabs && Document.Lines.Any(l => l.SplitOrderKey is null))
        {
            Document.AssignSplitOrderKeys();
        }

        var newDoc = LineOperations.ExtractLines(Document, indexes, GetEffectiveEmojiList());
        // アプリ共通の絵文字の写しは、タブの絵文字にせずアプリ共通のものを使う（パレットで「曲」の絵文字に見えないように）
        FoldCommonEmojiCopies(newDoc, CurrentFilePath);
        foreach (int i in indexes.OrderByDescending(x => x))
        {
            LineOperations.DeleteLine(Document, i);
        }

        // 分離は「タブを閉じる」で戻せるため、混乱を避けて Undo 履歴はリセットする
        _activeTab.UndoStack.Clear();
        _activeTab.RedoStack.Clear();
        RebuildLines();
        MarkModified();
        StoreActiveTab();

        var tab = new TabState
        {
            Name = $"パート{Tabs.Count}",
            Document = newDoc,
            Format = CurrentFormat,
            IsModified = true,
        };
        Tabs.Add(tab);
        SaveProject();
        StatusText = $"{indexes.Count} 行を「{tab.Name}」タブへ分離しました（タブを閉じるとメインへ戻ります）";
        return tab;
    }

    /// <summary>
    /// 選択行を既存のタブへ移動する（時刻順にマージ。済マークなどの行状態は維持）。
    /// </summary>
    public bool MoveSelectedToTab(IReadOnlyList<int> indexes, TabState target)
    {
        if (target == _activeTab || indexes.Count == 0 || !Tabs.Contains(target)) return false;

        var lines = indexes.Distinct().OrderBy(x => x)
            .Where(i => i >= 0 && i < Document.Lines.Count)
            .Select(i => Document.Lines[i])
            .ToList();
        if (lines.Count == 0) return false;

        foreach (int i in indexes.Distinct().OrderByDescending(x => x))
        {
            LineOperations.DeleteLine(Document, i);
        }

        // タブ間の行移動は Undo 対象外（逆向きの移動で戻せる）
        _activeTab.UndoStack.Clear();
        _activeTab.RedoStack.Clear();
        RebuildLines(keepRows: true); // このタブにとどまるので、行リストの表示位置を保つ
        MarkModified();
        StoreActiveTab();

        var carrier = new LyricsDocument();
        carrier.Lines.AddRange(lines);
        MergeLinesByTime(target.Document, carrier);
        target.IsModified = true;
        target.UndoStack.Clear();
        target.RedoStack.Clear();

        SaveProject();
        StatusText = $"{lines.Count} 行を「{target.Name}」タブへ移動しました（時刻順に挿入）";
        return true;
    }

    /// <summary>メインの歌詞ファイルの行を分けた分離タブがあるか（自分のファイルを持つタブは数えない）。</summary>
    private bool HasSplitTabs => Tabs.Any(t => !t.IsMain && !t.OwnFile);

    /// <summary>
    /// タブを閉じる。分離タブは行をメインへ時刻順にマージして戻す。自分のファイルを持つタブはそのまま閉じる
    /// （保存していない変更は捨てる。保存するかは画面側で尋ねる）。
    /// </summary>
    public void CloseTab(TabState tab)
    {
        if (tab.IsMain || !Tabs.Contains(tab)) return;
        StoreActiveTab();

        var main = Tabs.First(t => t.IsMain);
        if (!tab.OwnFile)
        {
            MergeLinesByTime(main.Document, tab.Document);
            main.IsModified = true;
            main.UndoStack.Clear();
            main.RedoStack.Clear();
        }
        Tabs.Remove(tab);

        if (_activeTab == tab)
        {
            ActivateTab(main);
        }
        else if (_activeTab == main && !tab.OwnFile)
        {
            RebuildLines();
            MarkModified();
        }
        SaveProject();
        NotifyWatchedFilesChanged(); // 閉じたタブのファイルは見張らない
        StatusText = tab.OwnFile
            ? $"タブ「{tab.Name}」を閉じました（{Path.GetFileName(tab.CopyFilePath)} の歌詞はメインへは戻していません）"
            : $"タブ「{tab.Name}」の行をメインへ時刻順に戻しました";
        _noticeBeforeCheck = StatusText; // タブを閉じたあとのチェックの結果で消えないように
    }

    /// <summary>タブに保存していない変更があるか（表示中のタブは今の状態で見る）。</summary>
    public bool IsTabModified(TabState tab) => tab == _activeTab ? IsModified : tab.IsModified;

    /// <summary>自分のファイルを持つタブを、そのファイルへ保存する（表示中かどうかに関係なく）。</summary>
    public void SaveOwnFileTab(TabState tab)
    {
        if (!tab.OwnFile || tab.CopyFilePath is not string path) return;
        StoreActiveTab();
        WriteLyricsFile(path, tab.Document, FormatFromExtension(path));
        tab.IsModified = false;
        if (tab == _activeTab)
        {
            IsModified = false;
            UpdateTitle();
        }
        MarkTabSynced(tab);
        SaveProject();
        StatusText = $"タブ「{tab.Name}」を保存しました: {Path.GetFileName(path)}（{tab.Document.Lines.Count} 行）";
    }

    /// <summary>歌詞ファイル（rlf / lrc・テキスト）を読む。</summary>
    private static LyricsDocument ReadLyricsFile(string path)
    {
        if (Path.GetExtension(path).Equals(".rlf", StringComparison.OrdinalIgnoreCase)) return RlfFormat.ReadFile(path);
        string text = EncodingDetector.ReadAllText(path, out _);
        return TextEditModeFormat.Parse(text);
    }

    /// <summary>
    /// 歌詞ファイルを書く（rlf / lrc）。0 秒より前の時刻は 0 秒にして書き（文書はマイナスのまま。本当の値は .tttproj に残す）、
    /// 0 秒にしたタイムタグの数を返す（<see cref="NegativeTimes.ForOutput"/>）。
    /// </summary>
    private int WriteLyricsFile(string path, LyricsDocument doc, DocumentFormat format)
    {
        var output = NegativeTimes.ForOutput(doc, out int clamped);
        if (format == DocumentFormat.Rlf)
        {
            RlfFormat.WriteFile(path, output);
        }
        else
        {
            File.WriteAllText(path, LrcFormat.Write(output, LrcOptionsWithEffectiveEmoji(path)), LrcEncoding);
        }
        return clamped;
    }

    /// <summary>保存・書き出しの知らせに添える、0 秒にして書いた時刻の数（無ければ空）。</summary>
    public static string ClampedNote(int clamped) =>
        clamped > 0 ? $"（0 秒より前の時刻 {clamped} 個は 0 秒で書きました。アプリの中ではマイナスのまま持っています）" : "";

    /// <summary>行（表示中のタブ。null は全行）の 0 秒より前のタイムタグの数（行のエクスポートの前の確認用）。</summary>
    public int CountNegativeTimes(IReadOnlyList<int>? lineIndexes = null) =>
        (lineIndexes ?? Enumerable.Range(0, Document.Lines.Count).ToList())
            .Where(i => i >= 0 && i < Document.Lines.Count)
            .Sum(i => NegativeTimes.TagValues(Document.Lines[i]).Count(v => v < 0));

    /// <summary>n3proj に書き出すタブの 0 秒より前のタイムタグの数（書き出しの前の確認用）。</summary>
    public int CountNegativeTimesForN3Proj() => GetN3ProjExportTabs().Sum(t => NegativeTimes.Count(t.Document));

    /// <summary>タブの行をメインへ挿入して戻す（元の行位置キー優先、無ければ時刻順）。</summary>
    private static void MergeLinesByTime(LyricsDocument main, LyricsDocument part) =>
        LineOperations.MergeLines(main, part);

    /// <summary>分離タブ（自分のファイルを持つタブは除く）の数。</summary>
    public int SplitTabCount => Tabs.Count(t => !t.IsMain && !t.OwnFile);

    /// <summary>すべての分離タブを閉じて、行をメインへ時刻順に戻す（タブ分離の初期化。自分のファイルを持つタブはそのまま）。</summary>
    public void ResetAllTabs()
    {
        if (!HasSplitTabs)
        {
            StatusText = "分離タブはありません";
            return;
        }
        StoreActiveTab();

        var main = Tabs.First(t => t.IsMain);
        int lineCount = 0;
        foreach (var tab in Tabs.Where(t => !t.IsMain && !t.OwnFile).ToList())
        {
            lineCount += tab.Document.Lines.Count;
            MergeLinesByTime(main.Document, tab.Document);
            Tabs.Remove(tab);
        }
        main.IsModified = true;
        main.UndoStack.Clear();
        main.RedoStack.Clear();
        ActivateTab(main);
        SaveProject();
        StatusText = $"タブ分離を解除し、{lineCount} 行をメインへ時刻順に戻しました";
        _noticeBeforeCheck = StatusText; // 解除したあとのチェックの結果で消えないように
    }

    public void RenameTab(TabState tab, string newName)
    {
        newName = newName.Trim();
        if (newName.Length == 0) return;
        tab.Name = newName;
        if (tab == _activeTab) UpdateTitle();
        SaveProject();
    }

    /// <summary>保存・エクスポートの推奨ファイル名（拡張子なし）。分離タブは「メイン名_タブ名」。</summary>
    public string GetSuggestedFileBaseName()
    {
        if (CurrentFilePath is string p) return Path.GetFileNameWithoutExtension(p);
        string baseName = Tabs.FirstOrDefault(t => t.IsMain)?.FilePath is string mp
            ? Path.GetFileNameWithoutExtension(mp)
            : "lyrics";
        return _activeTab.IsMain ? baseName : $"{baseName}_{_activeTab.Name}";
    }

    /// <summary>アプリ設定（検証・絵文字）。</summary>
    public AppSettings Settings { get; } = AppSettings.Load();

    public string? CurrentFilePath { get; private set; }

    public DocumentFormat CurrentFormat { get; private set; } = DocumentFormat.Lrc;

    /// <summary>lrc 保存時のエンコーディング（デフォルト BOM 付き UTF-8）。</summary>
    public Encoding LrcEncoding { get; set; } = EncodingDetector.Utf8Bom;

    // ------------------------------------------------------------ 読み込み

    /// <param name="path">歌詞ファイル（rlf・lrc など）。</param>
    /// <param name="autoImportNearby">
    /// 同じフォルダの n3proj を自動で読み込むか（設定で有効なとき）。n3proj を開いてその歌詞を開くときは、
    /// そのあとの読み込み確認画面で選んだ項目だけを取り込むので false にする。
    /// </param>
    public void OpenFile(string path, bool autoImportNearby = true)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".rlf")
        {
            LoadDocument(RlfFormat.ReadFile(path), path, DocumentFormat.Rlf);
        }
        else
        {
            string text = EncodingDetector.ReadAllText(path, out var detected);
            LrcEncoding = detected;
            LoadDocument(TextEditModeFormat.Parse(text), path, DocumentFormat.Lrc);
        }

        // 曲プロジェクト（.tttproj）から済マーク・メディアパス・スロット並び順・分離タブを復元
        string? tabRestoreNote = null;
        if (SongProject.TryLoad(path) is { } project)
        {
            MediaPath = project.MediaPath;

            // タブ分離状態の復元:
            // 分離はファイル自体を書き換えないため、分離後のメインは MainText から、分離タブは各タブの Text から復元する。
            // 歌詞ファイルが前回からほかのアプリで更新されていたら（フィンガープリント不一致）、前回のタブ分けと行の設定を、
            // 読み直した歌詞の同じ行へ引き継ぐ（LyricsReload。歌詞・タイミングはファイルのものになる）。
            // 自分のファイルを持つタブ（ニコカラメーカー3 のプロジェクトのコーラスなど）は、これとは別にそのファイルから開く。
            bool restoreTabs = project.Tabs.Any(t => !t.OwnFile) && project.MainText.Length > 0;
            var splitDocs = new Queue<LyricsDocument>(); // 分離タブの文書（project.Tabs の分離タブの順）

            if (restoreTabs)
            {
                var mainDoc = TextEditModeFormat.Parse(project.MainText);
                FoldCommonEmojiCopies(mainDoc, path);
                mainDoc.RlfExtras = Document.RlfExtras; // rlf 固有情報はファイル読込分を引き継ぐ
                ApplySavedLineKeys(mainDoc, project.MainLineKeys);
                MarkExported(mainDoc, project.ExportedLines);
                LineExportSettings.Apply(mainDoc, project.LineSettings);

                var docs = new List<LyricsDocument> { mainDoc };
                foreach (var pt in project.Tabs.Where(t => !t.OwnFile))
                {
                    var tabDoc = TextEditModeFormat.Parse(pt.Text);
                    FoldCommonEmojiCopies(tabDoc, path);
                    ApplySavedLineKeys(tabDoc, pt.LineKeys);
                    MarkExported(tabDoc, pt.ExportedLines);
                    LineExportSettings.Apply(tabDoc, pt.LineSettings);
                    docs.Add(tabDoc);
                }

                if (project.FileFingerprint != SongProject.ComputeFingerprint(path))
                {
                    var reload = LyricsReload.Apply(docs, Document);
                    docs = reload.Documents;
                    tabRestoreNote = $"（前回からほかのアプリで歌詞ファイルが更新されていたので、タブ分けと行の設定を歌詞が同じ行に引き継いで読み直しました: {DescribeReload(reload)}）";
                }

                Document = docs[0];
                _activeTab.Document = docs[0];
                RebuildLines();
                foreach (var d in docs.Skip(1)) splitDocs.Enqueue(d);
            }
            else
            {
                foreach (int i in project.ExportedLines)
                {
                    if (i >= 0 && i < Lines.Count) Lines[i].Exported = true;
                }
                LineExportSettings.Apply(Document, project.LineSettings);
            }
            ApplySavedSlotOrder(project.EmojiSlots);
            N3ProjSettings = project.N3Proj ?? new N3ProjSongSettings();
            SongFontSets = project.FontSets;

            var missing = new List<string>();
            foreach (var pt in project.Tabs)
            {
                if (!pt.OwnFile)
                {
                    if (splitDocs.Count == 0) continue; // タブ分けを復元しないとき
                    Tabs.Add(new TabState
                    {
                        Name = pt.Name,
                        Document = splitDocs.Dequeue(),
                        Format = CurrentFormat,
                        CopyFilePath = pt.FilePath,
                    });
                    continue;
                }

                // 自分のファイルを持つタブは、そのファイルから読み込む（ほかのアプリで直されていても今の内容になる）
                if (pt.FilePath is not { Length: > 0 } own || !File.Exists(own))
                {
                    missing.Add(pt.Name);
                    continue;
                }
                LyricsDocument tabDoc;
                try
                {
                    tabDoc = ReadLyricsFile(own);
                }
                catch (Exception)
                {
                    // 読めないファイルがあっても、メインの歌詞は開く
                    missing.Add(pt.Name);
                    continue;
                }
                LineExportSettings.Apply(tabDoc, pt.LineSettings);
                MarkExported(tabDoc, pt.ExportedLines);
                var ownTab = new TabState
                {
                    Name = pt.Name,
                    Document = tabDoc,
                    Format = FormatFromExtension(pt.FilePath!),
                    CopyFilePath = pt.FilePath,
                    OwnFile = true,
                };
                Tabs.Add(ownTab);
                MarkTabSynced(ownTab); // ファイルから読んだばかりなので、ファイルと同じ中身
            }
            if (missing.Count > 0)
            {
                tabRestoreNote = (tabRestoreNote ?? "") + $"（タブ {string.Join("・", missing)} の歌詞ファイルが見つからないため開いていません）";
            }
        }
        else
        {
            MediaPath = null;
        }

        // ここまでの内容が歌詞ファイルと同じ中身（ほかのアプリでの更新は、これと比べて読み直す）
        MarkMainSynced();

        Settings.AddRecentFile(path);
        Settings.Save();

        StatusText = $"読み込みました: {Path.GetFileName(path)}（{Lines.Count} 行）";

        // 同じフォルダに n3proj が 1 つだけあれば、字幕フォント・画面サイズと実際の表示区間を自動で読み込む
        if (autoImportNearby)
        {
            AutoImportNearbyN3Proj(path);
        }
        else
        {
            _n3projLineTimes = null; // 前の曲の実際の表示区間を持ち越さない
        }

        if (tabRestoreNote is not null)
        {
            StatusText += tabRestoreNote;
            _noticeBeforeCheck = StatusText; // 開いたあとのチェックの結果で消えないように（タブ分けを引き継いだ・開けなかったタブ）
        }
    }

    /// <summary>.tttproj に保存した済マーク（行の番号）をドキュメントの行へ付ける。</summary>
    private static void MarkExported(LyricsDocument doc, IEnumerable<int> lineIndexes)
    {
        foreach (int i in lineIndexes)
        {
            if (i >= 0 && i < doc.Lines.Count) doc.Lines[i].Exported = true;
        }
    }

    /// <summary>.tttproj に保存した行位置キーをドキュメントの行へ適用する（行数が合う範囲で）。</summary>
    private static void ApplySavedLineKeys(LyricsDocument doc, List<int?> keys)
    {
        for (int i = 0; i < doc.Lines.Count && i < keys.Count; i++)
        {
            doc.Lines[i].SplitOrderKey = keys[i];
        }
    }

    /// <summary>未保存の変更があるか（メイン・分離タブのいずれか）。</summary>
    public bool HasUnsavedChanges => IsModified || Tabs.Any(t => t.IsModified);

    /// <summary>歌詞を開いていないか（歌詞ファイルが無く、歌詞行も無く、保存していない変更も無い）。</summary>
    public bool IsDocumentBlank
    {
        get
        {
            StoreActiveTab();
            return Tabs.FirstOrDefault(t => t.IsMain)?.FilePath is null
                && !HasUnsavedChanges
                && Tabs.All(t => t.Document.Lines.All(l => l.IsEmpty));
        }
    }

    /// <summary>新規（空）ドキュメントに切り替える。ファイルを閉じる操作を兼ねる。</summary>
    public void NewDocument()
    {
        _n3projLineTimes = null;
        MediaPath = null;
        LoadDocument(new LyricsDocument(), null, DocumentFormat.Rlf);
        StatusText = "新規ドキュメントを作成しました";
    }

    /// <summary>クリップボード等のテキストを取り込む（テキスト編集モード形式 / lrc 両対応）。</summary>
    public void LoadFromText(string text)
    {
        _n3projLineTimes = null;
        LoadDocument(TextEditModeFormat.Parse(text), null, DocumentFormat.Lrc);
        StatusText = $"テキストを取り込みました（{Lines.Count} 行）";
    }

    public void LoadDocument(LyricsDocument doc, string? path, DocumentFormat format)
    {
        // 曲専用のフォント設定は曲ごとに持つので空にする（ファイルを開いたときは .tttproj から読み込み直す）
        ResetSongFontSets();

        // ファイルを開き直したらタブ構成もリセット（分離タブは .tttproj から復元される）
        Tabs.Clear();
        N3ProjSettings = new N3ProjSongSettings();
        _activeTab = new TabState
        {
            IsMain = true,
            Document = doc,
            FilePath = path,
            Format = format,
        };
        Tabs.Add(_activeTab);

        Document = doc;
        CurrentFilePath = path;
        CurrentFormat = format;
        IsModified = false;
        _mainSyncKey = null; // 歌詞ファイルを開いたときは OpenFile の最後で覚える
        _mainSyncFingerprint = null;
        _fileStamps.Clear(); // 前の曲のファイルの中身は忘れる（見張りを始めるときに覚え直す）
        NotifyWatchedFilesChanged();
        doc.AssignSplitOrderKeys(); // タブ分離を元の位置へ戻すための行位置キー
        RebuildLines();
        FoldCommonEmojiCopies(doc, path);
        AssignSlotsToSongEmoji();
        RefreshEmojiSlots();
        UpdateTitle();
    }

    /// <summary>
    /// 歌詞の @Emoji のうち、アプリ共通の絵文字と同じ定義のものを、この曲の絵文字にせずアプリ共通のものを使うようにする。
    /// lrc の保存ではアプリ共通の絵文字も @Emoji として歌詞に書く（ニコカラメーカー3 が読むため）ので、開き直すと全部が
    /// 「この曲の絵文字」になり、あとでアプリ共通の側を直してもその曲には効かなくなっていた。保存するときはこれまでどおり全部を書く。
    /// </summary>
    private void FoldCommonEmojiCopies(LyricsDocument doc, string? path)
    {
        if (doc.EmojiEntries.Count == 0 || Settings.GlobalEmojiList.Count == 0) return;
        string? folder = path is null ? null : Path.GetDirectoryName(path);
        doc.EmojiEntries.RemoveAll(e => Settings.GlobalEmojiList.Any(g => e.SameDefinition(g, folder)));
    }

    /// <summary>
    /// 読み込んだファイル内の @Emoji タグをパレットのスロットへ自動登録する。
    /// グローバルリストが使っていないスロットを優先し、足りなければ上書きで割り当てる。
    /// </summary>
    private void AssignSlotsToSongEmoji()
    {
        var usedSlots = new HashSet<int>(
            Document.EmojiEntries.Where(e => e.Slot is >= 1 and <= 20).Select(e => e.Slot!.Value));
        var globalSlots = new HashSet<int>(
            Settings.GlobalEmojiList.Where(e => e.Slot is >= 1 and <= 20).Select(e => e.Slot!.Value));

        foreach (var e in Document.EmojiEntries.Where(e => e.Slot is null && e.ReplaceChar.Length > 0))
        {
            int slot = Enumerable.Range(1, 20).FirstOrDefault(i => !usedSlots.Contains(i) && !globalSlots.Contains(i));
            if (slot == 0) slot = Enumerable.Range(1, 20).FirstOrDefault(i => !usedSlots.Contains(i));
            if (slot == 0) break; // 20 スロット全て埋まっている
            e.Slot = slot;
            usedSlots.Add(slot);
        }
    }

    private void RebuildLines() => RebuildLines(keepRows: false);

    /// <summary>
    /// 行 VM を今の文書から作り直す。<paramref name="keepRows"/>（同じタブの歌詞を変えた・元に戻した・やり直した）なら、今の行の入れ物を
    /// 使い回して中身の行だけを差し替える（全部作り直すと、行リストが先頭まで戻り、選択も外れるため）。新旧の行は行の文字で突き合わせ
    /// （<see cref="RowReuse.Map"/>）、無くなった行の入れ物だけを外し、増えた行の入れ物だけを足す。
    /// </summary>
    private void RebuildLines(bool keepRows)
    {
        if (!keepRows || Lines.Count == 0)
        {
            CharSelectionLine = null; // 行を作り直すと、文字の選択は外れる
            Lines.Clear();
            for (int i = 0; i < Document.Lines.Count; i++)
            {
                Lines.Add(new LineViewModel(Document.Lines[i], i));
            }
            UpdateLineActions();
            return;
        }

        ClearCharSelection(); // 文字の位置は変わりうるので、文字の選択は外す
        int count = Document.Lines.Count;
        var newKeys = Document.Lines.Select(l => TextEditModeFormat.WriteLyricLine(l)).ToList();
        var map = RowReuse.Map(Lines.Select(l => l.RawText).ToList(), newKeys);
        var target = new LineViewModel?[count];
        var reused = new HashSet<LineViewModel>(ReferenceEqualityComparer.Instance);
        for (int j = 0; j < count; j++)
        {
            if (map[j] < 0) continue;
            target[j] = Lines[map[j]];
            reused.Add(Lines[map[j]]);
        }
        // 無くなった行を後ろから外し、増えた行を前から足す（使い回す行は順が変わらないので、これで新しい並びになる）
        for (int i = Lines.Count - 1; i >= 0; i--)
        {
            if (!reused.Contains(Lines[i])) Lines.RemoveAt(i);
        }
        for (int j = 0; j < count; j++)
        {
            if (target[j] is not null) continue;
            target[j] = new LineViewModel(Document.Lines[j], j);
            Lines.Insert(j, target[j]!);
        }
        for (int j = 0; j < count; j++) Lines[j].Rebind(Document.Lines[j], j);
        UpdateLineActions();
    }

    // ------------------------------------------------------------ 保存

    public void SaveTo(string path, DocumentFormat? format = null)
    {
        var f = format ?? FormatFromExtension(path);
        int clamped = WriteLyricsFile(path, Document, f);
        CurrentFilePath = path;
        CurrentFormat = f;
        IsModified = false;
        UpdateTitle();
        if (_activeTab.IsMain)
        {
            StoreActiveTab();
            MarkMainSynced();
        }
        SaveProject();
        RememberSaveFolder(path);
        Settings.AddRecentFile(path);
        Settings.Save();
        StatusText = $"保存しました: {Path.GetFileName(path)}{ClampedNote(clamped)}";
    }

    /// <summary>メインタブのファイルパス（上書き保存の対象）。</summary>
    public string? MainFilePath
    {
        get
        {
            StoreActiveTab();
            return Tabs.FirstOrDefault(t => t.IsMain)?.FilePath;
        }
    }

    /// <summary>メインと分離タブを時刻順に統合した全行ドキュメントを作る（タブ構成は変更しない。自分のファイルを持つタブは含めない）。</summary>
    public LyricsDocument BuildMergedDocument()
    {
        StoreActiveTab();
        var main = Tabs.First(t => t.IsMain);
        var merged = main.Document.Clone();
        foreach (var tab in Tabs.Where(t => !t.IsMain && !t.OwnFile))
        {
            var carrier = new LyricsDocument();
            carrier.Lines.AddRange(tab.Document.Lines.Select(l => l.Clone()));
            MergeLinesByTime(merged, carrier);
        }
        return merged;
    }

    /// <summary>
    /// タブ含む全行を時刻順に統合してファイルへ保存する（マスター保存）。
    /// 画面上のタブ分離はそのまま維持される。自分のファイルを持つタブは、変更があればそれぞれのファイルへ保存する。
    /// </summary>
    public void SaveFullTo(string path, DocumentFormat? format = null)
    {
        var f = format ?? FormatFromExtension(path);
        var merged = BuildMergedDocument();
        int clamped = WriteLyricsFile(path, merged, f);

        // 自分のファイルを持つタブ（ニコカラメーカー3 のプロジェクトのコーラスなど）は、それぞれのファイルへ
        var ownSaved = new List<string>();
        var ownSavedTabs = new List<TabState>();
        foreach (var tab in Tabs.Where(t => t.OwnFile && t.IsModified && t.CopyFilePath is not null))
        {
            clamped += WriteLyricsFile(tab.CopyFilePath!, tab.Document, FormatFromExtension(tab.CopyFilePath!));
            ownSaved.Add(Path.GetFileName(tab.CopyFilePath!));
            ownSavedTabs.Add(tab);
        }

        var main = Tabs.First(t => t.IsMain);
        main.FilePath = path;
        main.Format = f;
        foreach (var tab in Tabs) tab.IsModified = false;
        if (_activeTab.IsMain)
        {
            CurrentFilePath = path;
            CurrentFormat = f;
        }
        IsModified = false;
        UpdateTitle();
        // 書いた中身を覚える（このアプリの保存は、ほかのアプリでの更新に数えない）
        MarkMainSynced();
        foreach (var tab in ownSavedTabs) MarkTabSynced(tab);
        SaveProject();
        RememberSaveFolder(path);
        Settings.AddRecentFile(path);
        Settings.Save();

        string own = ownSaved.Count > 0 ? $"　＋ 別ファイルのタブ: {string.Join("・", ownSaved)}" : "";
        StatusText = (HasSplitTabs
            ? $"タブ含む全 {merged.Lines.Count} 行を保存しました: {Path.GetFileName(path)}（タブ分離は維持）{own}"
            : $"保存しました: {Path.GetFileName(path)}{own}") + ClampedNote(clamped);
    }

    /// <summary>
    /// 表示中のタブの内容をファイルから読み込んで差し替える
    /// （RhythmicaLyrics でタイムタグ修正したタブ書き出しファイルを戻す用途。Ctrl+Z で戻せる）。
    /// </summary>
    public void ReloadActiveTabFromFile(string path)
    {
        var doc = ReadLyricsFile(path);

        PushUndo();
        // 行数が変わっていなければ元の行位置キーを引き継ぐ（分離解除で元の位置へ戻すため）
        if (doc.Lines.Count == Document.Lines.Count)
        {
            for (int i = 0; i < doc.Lines.Count; i++)
            {
                doc.Lines[i].SplitOrderKey = Document.Lines[i].SplitOrderKey;
            }
        }
        Document = doc;
        _activeTab.Document = doc;
        _activeTab.CopyFilePath = path; // 読み込んだファイルが「タブの上書き保存」の対象になる
        RebuildLines();
        AssignSlotsToSongEmoji();
        RefreshEmojiSlots();
        MarkModified();
        if (!_activeTab.IsMain) MarkTabSynced(_activeTab); // このファイルがほかのアプリで更新されたら、このタブへ読み直す
        SaveProject();
        StatusText = $"タブ「{_activeTab.Name}」へ読み込みました: {Path.GetFileName(path)}（{doc.Lines.Count} 行。Ctrl+Z で差し替え前に戻せます）";
    }

    /// <summary>
    /// 表示中のタブの内容だけをファイルへ書き出す（タブのファイル紐付けは変更しない）。
    /// </summary>
    public void SaveActiveTabCopyTo(string path, DocumentFormat? format = null)
    {
        int clamped = WriteLyricsFile(path, Document, format ?? FormatFromExtension(path));
        RememberSaveFolder(path);
        _activeTab.CopyFilePath = path; // 次回から「表示中のタブを上書き保存」の対象になる
        if (_activeTab.OwnFile)
        {
            // 自分のファイルを持つタブは、このファイルが保存先なので保存済みにする
            _activeTab.IsModified = false;
            IsModified = false;
            UpdateTitle();
        }
        if (!_activeTab.IsMain) MarkTabSynced(_activeTab); // ほかのアプリ（RhythmicaLyrics など）でこの写しを直したら、このタブへ読み直す
        SaveProject();
        StatusText = $"表示中のタブ「{_activeTab.Name}」を保存しました: {Path.GetFileName(path)}（{Document.Lines.Count} 行）{ClampedNote(clamped)}";
    }

    /// <summary>表示中のタブの上書き保存先（別ファイルへ保存した先。未保存なら null）。</summary>
    public string? GetActiveTabCopyPath() => _activeTab.CopyFilePath;

    /// <summary>
    /// 保存・エクスポートダイアログの初期フォルダ。
    /// 歌詞ファイルのフォルダ → メディアのフォルダ → 前回保存したフォルダ の優先順。
    /// </summary>
    public string? GetDefaultSaveFolder()
    {
        if (CurrentFilePath is string p &&
            Path.GetDirectoryName(p) is string lyricsDir && Directory.Exists(lyricsDir))
        {
            return lyricsDir;
        }
        if (Tabs.FirstOrDefault(t => t.IsMain)?.FilePath is string mainPath &&
            Path.GetDirectoryName(mainPath) is string mainDir && Directory.Exists(mainDir))
        {
            return mainDir; // 分離タブ（未保存）はメインのフォルダを既定にする
        }
        if (MediaPath is string m &&
            Path.GetDirectoryName(m) is string mediaDir && Directory.Exists(mediaDir))
        {
            return mediaDir;
        }
        if (!string.IsNullOrEmpty(Settings.LastSaveFolder) && Directory.Exists(Settings.LastSaveFolder))
        {
            return Settings.LastSaveFolder;
        }
        return null;
    }

    private void RememberSaveFolder(string filePath)
    {
        if (Path.GetDirectoryName(filePath) is string dir && dir.Length > 0)
        {
            Settings.LastSaveFolder = dir;
            Settings.Save();
        }
    }

    /// <summary>曲プロジェクト（.tttproj）を保存する（済マーク・メディアパス・分離タブ・曲専用のフォント設定）。</summary>
    public void SaveProject()
    {
        StoreActiveTab();
        var main = Tabs.FirstOrDefault(t => t.IsMain);
        if (main?.FilePath is not string path)
        {
            // 歌詞ファイルを保存していないあいだは .tttproj に書けない。この曲専用のフォント設定を作ったら「変更あり」にして、
            // 新規作成・ほかの曲を開くときに尋ねる（曲の絵文字は歌詞の変更なので、もとから「変更あり」になる）
            if (SongFontSets.Count > 0 && !IsModified) MarkModified();
            return;
        }

        var project = new SongProject
        {
            MediaPath = MediaPath,
            ExportedLines = main.Document.Lines
                .Select((l, i) => (Line: l, Index: i))
                .Where(x => x.Line.Exported)
                .Select(x => x.Index)
                .ToList(),
            LineSettings = LineExportSettings.Collect(main.Document),
            N3Proj = N3ProjSettings,
            FontSets = SongFontSets,
        };
        foreach (var e in main.Document.EmojiEntries)
        {
            if (e.Slot is int slot && e.ReplaceChar.Length > 0)
            {
                project.EmojiSlots[e.ReplaceChar] = slot;
            }
        }
        foreach (var tab in Tabs.Where(t => !t.IsMain))
        {
            project.Tabs.Add(new SongProjectTab
            {
                Name = tab.Name,
                FilePath = tab.CopyFilePath,
                OwnFile = tab.OwnFile,
                Text = TextEditModeFormat.Write(tab.Document),
                ExportedLines = tab.Document.Lines
                    .Select((l, i) => (Line: l, Index: i))
                    .Where(x => x.Line.Exported)
                    .Select(x => x.Index)
                    .ToList(),
                LineKeys = tab.Document.Lines.Select(l => l.SplitOrderKey).ToList(),
                LineSettings = LineExportSettings.Collect(tab.Document),
            });
        }

        // 分離タブがあるときは、分離後のメインの内容も保存する
        // （分離は歌詞ファイル自体を書き換えないため、これが無いと開き直しで行が重複する。自分のファイルを持つタブは関係しない）
        if (project.Tabs.Any(t => !t.OwnFile))
        {
            project.MainText = TextEditModeFormat.Write(main.Document);
            project.MainLineKeys = main.Document.Lines.Select(l => l.SplitOrderKey).ToList();
            // 歌詞ファイルと同じ中身だったときの指紋（ほかのアプリでの更新をまだ読み直していなければ、次に開いたときに読み直す）
            project.FileFingerprint = _mainSyncFingerprint ?? SongProject.ComputeFingerprint(path);
        }

        project.Save(path);
    }

    public static DocumentFormat FormatFromExtension(string path) =>
        Path.GetExtension(path).ToLowerInvariant() == ".rlf" ? DocumentFormat.Rlf : DocumentFormat.Lrc;

    /// <summary>
    /// lrc 書き出しオプション。@Emoji はドキュメント内の定義だけでなく、
    /// グローバル（テンプレート）分も含む実効リストを全件出力する。
    /// 保存先フォルダ配下にある画像は相対パスで出力される。
    /// </summary>
    private LrcWriteOptions LrcOptionsWithEffectiveEmoji(string path) => new()
    {
        EmojiEntriesOverride = GetEffectiveEmojiList(),
        BaseFolder = Path.GetDirectoryName(path),
    };

    /// <summary>テキスト編集モード形式の全文（アプリの中の値のまま。0 秒より前は [-mm:ss:cc]。MCP 用）。</summary>
    public string GetTextEditModeText() => TextEditModeFormat.Write(Document);

    /// <summary>テキスト編集モード形式の全文（クリップボードへ出す用。0 秒より前の時刻は 0 秒にする）。</summary>
    public string GetTextEditModeTextForOutput(out int clamped) => TextEditModeFormat.Write(NegativeTimes.ForOutput(Document, out clamped));

    // ------------------------------------------------------------ 行編集

    /// <summary>行エディタの生テキストを選択行へ反映する。</summary>
    /// <summary>行の生テキスト（タイムタグ付きのテキスト編集モードの書き方）。</summary>
    public string GetLineRawText(int index) =>
        index >= 0 && index < Document.Lines.Count ? TextEditModeFormat.WriteLyricLine(Document.Lines[index]) : "";

    /// <summary>
    /// 行を生テキストで置き換える（絵文字挿入ビューの簡易行エディタ。行の手動指定・文字ごとのフォントは引き継ぐ）。変えたら true。
    /// </summary>
    public bool ApplyRawTextToLine(int index, string rawText)
    {
        if (index < 0 || index >= Document.Lines.Count || index >= Lines.Count) return false;
        if (rawText == GetLineRawText(index)) return false; // 変更なし
        PushUndo();
        ReplaceLineText(index, rawText);
        MarkModified();
        return true;
    }

    /// <summary>
    /// 行の歌詞を生テキストで置き換える（元に戻すの記録は呼び出し側）。文字ごとのフォントは同じ文字へ、
    /// 行の設定（表示時刻・フォント・ページの文字の大きさ・タブ分離の元の位置）は <see cref="LineViewModel.ReplaceModel"/> で引き継ぐ。
    /// </summary>
    private LyricsLine ReplaceLineText(int index, string rawText)
    {
        var old = Document.Lines[index];
        var newLine = TextEditModeFormat.ParseLyricLine(rawText);
        CharFontOperations.CopyCharFonts(old, newLine);
        Document.Lines[index] = newLine;
        Lines[index].ReplaceModel(newLine);
        return newLine;
    }

    /// <summary>
    /// 行の歌詞（生テキスト）と表示開始・終了をまとめて直す（絵文字挿入ビューの行の編集。1 回の Ctrl+Z で戻る）。変えたら true。
    /// 表示時刻は行設定の欄と同じ: 値があれば手で指定した値、空なら手で指定した値だけを外す（読み込んだ値・自動調整の値は残す）。
    /// <paramref name="resetToAuto"/> なら、空の側は読み込んだ値・自動調整の値も外して自動に戻す。
    /// </summary>
    public bool EditLine(int index, string rawText, int? beginCs, int? endCs, bool resetToAuto)
    {
        if (index < 0 || index >= Document.Lines.Count || index >= Lines.Count) return false;
        var old = Document.Lines[index];
        bool textChanged = rawText != GetLineRawText(index);
        (int? Cs, ShowTimeOrigin Origin) Next(int? typed, int? cs, ShowTimeOrigin origin) =>
            typed is int t ? (t, ShowTimeOrigin.Manual)
            : resetToAuto || (cs is not null && origin == ShowTimeOrigin.Manual) ? (null, origin)
            : (cs, origin);
        var (b, bo) = Next(beginCs, old.ShowBeginCs, old.ShowBeginOrigin);
        var (e, eo) = Next(endCs, old.ShowEndCs, old.ShowEndOrigin);
        bool timeChanged = !(b == old.ShowBeginCs && e == old.ShowEndCs && (b is null || bo == old.ShowBeginOrigin) && (e is null || eo == old.ShowEndOrigin));
        if (!textChanged && !timeChanged) return false;

        PushUndo();
        var line = textChanged ? ReplaceLineText(index, rawText) : old;
        line.ShowBeginCs = b;
        line.ShowBeginOrigin = bo;
        line.ShowEndCs = e;
        line.ShowEndOrigin = eo;
        Lines[index].RaiseOverrideMark();
        MarkModified();
        SaveProject();
        return true;
    }

    public bool ApplyRawTextToSelectedLine(string rawText)
    {
        if (SelectedLine is null) return false;
        if (rawText == SelectedLine.RawText) return false; // 変更なし
        PushUndo();
        var newLine = TextEditModeFormat.ParseLyricLine(rawText);
        int idx = SelectedLine.Index;
        CharFontOperations.CopyCharFonts(Document.Lines[idx], newLine); // 文字ごとのフォントの指定は同じ文字へ引き継ぐ
        Document.Lines[idx] = newLine;
        SelectedLine.ReplaceModel(newLine);
        MarkModified();
        return true;
    }

    public void MarkModified()
    {
        IsModified = true;
        UpdateTitle();
    }

    // ------------------------------------------------------------ Undo / Redo

    private const int MaxUndo = 100;

    /// <summary>
    /// 歌詞の 元に戻す の履歴が変わるたびに増える数（積む・戻す・やり直す・ほかのアプリでの更新の読み直し）。メディア再生の字幕のプレビューの
    /// Ctrl＋ドラッグを戻す・やり直すとき、表示中のタブの歌詞が入れ替わったか（行の編集欄などを読み直すか）を見るのに使う。
    /// </summary>
    public long UndoSerial { get; private set; }

    /// <summary>ドキュメントを変更する操作の直前に呼ぶ（アクティブタブの履歴に積む）。</summary>
    public void PushUndo()
    {
        UndoSerial++;
        _activeTab.UndoStack.Add(Document.Clone());
        if (_activeTab.UndoStack.Count > MaxUndo) _activeTab.UndoStack.RemoveAt(0);
        _activeTab.RedoStack.Clear();
    }

    public bool Undo()
    {
        var undo = _activeTab.UndoStack;
        if (undo.Count == 0)
        {
            StatusText = "元に戻す操作はありません";
            return false;
        }
        UndoSerial++;
        _activeTab.RedoStack.Add(Document.Clone());
        Document = undo[^1];
        undo.RemoveAt(undo.Count - 1);
        _activeTab.Document = Document;
        AfterDocumentRestored("元に戻しました");
        return true;
    }

    public bool Redo()
    {
        var redo = _activeTab.RedoStack;
        if (redo.Count == 0)
        {
            StatusText = "やり直す操作はありません";
            return false;
        }
        UndoSerial++;
        _activeTab.UndoStack.Add(Document.Clone());
        Document = redo[^1];
        redo.RemoveAt(redo.Count - 1);
        _activeTab.Document = Document;
        AfterDocumentRestored("やり直しました");
        return true;
    }

    private void AfterDocumentRestored(string message)
    {
        RebuildLines(keepRows: true); // 行リストの表示位置・選択を保つ
        RefreshEmojiSlots();
        MarkModified();
        // 行の設定（表示時刻・フォント・レイアウト・字幕アクションなど）は .tttproj にすぐ保存しているので、戻したあとの状態も保存する
        // （保存しないと、歌詞を保存せずに閉じて開き直したとき、戻す前の指定がよみがえる）
        SaveProject();
        // 字幕全体の時刻をずらす欄を開いていれば、ずらした量を数え直す（戻るのは表示中のタブだけなので）
        RestartTimeShiftSession();
        StatusText = message;
    }

    /// <summary>各タブの Undo 履歴のいちばん上（MCP の 1 回の操作の前に取り、操作のあとで <see cref="CollapseUndoSince"/> に渡す）。</summary>
    internal Dictionary<TabState, LyricsDocument?> SnapshotUndoTops()
    {
        StoreActiveTab();
        return Tabs.ToDictionary(t => t, t => t.UndoStack.Count > 0 ? t.UndoStack[^1] : null);
    }

    /// <summary>
    /// MCP の 1 回の操作で、タブの Undo 履歴が 2 つ以上増えたときは、操作の前の 1 つだけを残す（Ctrl+Z 1 回で操作の前に戻るように）。
    /// 履歴が多すぎて前のいちばん上が押し出されたときは、どこからが増えた分か分からないので何もしない。
    /// </summary>
    internal void CollapseUndoSince(Dictionary<TabState, LyricsDocument?> tops)
    {
        foreach (var (tab, top) in tops)
        {
            if (!Tabs.Contains(tab)) continue;
            var stack = tab.UndoStack;
            int start = top is null ? 0 : stack.LastIndexOf(top) + 1;
            if (top is not null && start == 0) continue;
            int added = stack.Count - start;
            if (added > 1) stack.RemoveRange(start + 1, added - 1);
        }
    }

    // ------------------------------------------------------------ 行操作

    /// <summary>構造変更後に行 VM を作り直す（済マークはモデル側に保持されている）。</summary>
    public void RebuildLinesPreservingMarks() => RebuildLines(keepRows: true); // 同じタブの中の行の変更なので、表示位置・選択を保つ

    /// <summary>
    /// 選択行を生テキストのカーソル位置で分割する。成功時は新しい行のインデックスを返す。
    /// 歌詞のある行の先頭では分けない（行を選び直すと行エディタのカーソルが先頭に戻るので、
    /// 編集メニューから押すと上に空行が入るだけになる）。
    /// </summary>
    public int? SplitSelectedLine(string rawText, int cursor)
    {
        if (SelectedLine is null) return null;
        int index = SelectedLine.Index;

        var line = TextEditModeFormat.ParseLyricLine(rawText);
        cursor = SnapCursorOutsideToken(rawText, Math.Clamp(cursor, 0, rawText.Length));
        int charIndex = TextEditModeFormat.ParseLyricLine(rawText[..cursor]).Chars.Count;
        if (charIndex == 0 && line.Chars.Any(c => !c.IsSpacer))
        {
            StatusText = "行エディタ（行リストの下の欄）で、分けたい位置をクリックしてから行分割してください（行の先頭では分けません）";
            _noticeBeforeCheck = StatusText; // 押したあとのチェックの結果で消えないように
            return null;
        }
        PushUndo();

        // 行の設定（表示時刻・フォント・ページの文字の大きさ・タブ分離の元の位置）は分割前の行から引き継ぐ（文字ごとのフォントは同じ文字へ。
        // 元の位置のキーは SplitLine で後半の行にも付く）
        var previous = Document.Lines[index];
        line.CopyLineSettingsFrom(previous);
        CharFontOperations.CopyCharFonts(previous, line);
        Document.Lines[index] = line;
        LineOperations.SplitLine(Document, index, charIndex);
        RebuildLinesPreservingMarks();
        MarkModified();
        StatusText = "行を分割しました";
        return index + 1;
    }

    /// <summary>選択行に次の行を結合する。</summary>
    public bool JoinSelectedWithNext(bool insertSpace = false)
    {
        if (SelectedLine is null) return false;
        int index = SelectedLine.Index;
        if (index + 1 >= Document.Lines.Count) return false;
        PushUndo();
        LineOperations.JoinWithNextLine(Document, index, insertSpace);
        RebuildLinesPreservingMarks();
        MarkModified();
        StatusText = insertSpace ? "行を結合しました（スペースを挿入）" : "行を結合しました";
        return true;
    }

    /// <summary>選択行の下に空行（ページ区切り）を挿入する。</summary>
    public void InsertEmptyLineBelowSelection() => InsertEmptyLineAt(SelectedLine?.Index + 1 ?? Document.Lines.Count);

    /// <summary>空行（ページ区切り）を index 行目に挿入する（絵文字挿入ビューでは、カーソルのある行の下）。</summary>
    public void InsertEmptyLineAt(int index)
    {
        index = Math.Clamp(index, 0, Document.Lines.Count);
        PushUndo();
        LineOperations.InsertEmptyLine(Document, index);
        RebuildLinesPreservingMarks();
        MarkModified();
        StatusText = "空行（ページ区切り）を挿入しました";
    }

    /// <summary>指定行を削除する。</summary>
    public void DeleteLines(IReadOnlyList<int> indexes)
    {
        PushUndo();
        foreach (int i in indexes.OrderByDescending(x => x))
        {
            LineOperations.DeleteLine(Document, i);
        }
        RebuildLinesPreservingMarks();
        MarkModified();
        StatusText = $"{indexes.Count} 行を削除しました";
    }

    // ------------------------------------------------------------ エクスポート

    /// <summary>選択行をテキスト編集モード形式のテキストにする（0 秒より前の時刻は 0 秒にする。<paramref name="clamped"/> はその数）。</summary>
    public string ExportLinesAsText(IReadOnlyList<int> indexes, out int clamped)
    {
        var doc = LineOperations.ExtractLines(Document, indexes, GetEffectiveEmojiList());
        return TextEditModeFormat.Write(NegativeTimes.ForOutput(doc, out clamped));
    }

    /// <summary>選択行をファイル（lrc / rlf / txt）へエクスポートする（0 秒より前の時刻は 0 秒にする）。</summary>
    public void ExportLinesToFile(string path, IReadOnlyList<int> indexes)
    {
        var doc = LineOperations.ExtractLines(Document, indexes, GetEffectiveEmojiList());
        int clamped = WriteLyricsFile(path, doc, FormatFromExtension(path));
        MarkExported(indexes, true);
        RememberSaveFolder(path);
        StatusText = $"{indexes.Count} 行をエクスポートしました: {Path.GetFileName(path)}{ClampedNote(clamped)}";
    }

    /// <summary>済マークを付け外しする。</summary>
    public void MarkExported(IReadOnlyList<int> indexes, bool value)
    {
        foreach (int i in indexes)
        {
            if (i >= 0 && i < Lines.Count) Lines[i].Exported = value;
        }
        SaveProject();
    }

    // ------------------------------------------------------------ メディア再生

    /// <summary>関連付けられたメディアファイル（動画/音源）のパス。</summary>
    [ObservableProperty]
    private string? mediaPath;

    /// <summary>@TimeRatio（winamp 時間補正）。未指定は 1.0。</summary>
    public double TimeRatio =>
        double.TryParse(Document.GetTag("TimeRatio"), out double r) && r > 0 ? r : 1.0;

    /// <summary>@Offset（ms）。未指定は 0。</summary>
    public double OffsetMs =>
        double.TryParse(Document.GetTag("Offset"), out double o) ? o : 0;

    /// <summary>タイムタグ時刻（10ms 単位）→ メディア再生位置（秒）。</summary>
    public double TagCsToMediaSeconds(int cs) => (cs * 10.0 * TimeRatio + OffsetMs) / 1000.0;

    /// <summary>メディア再生位置（秒）→ タイムタグ時刻（10ms 単位）。</summary>
    public int MediaSecondsToTagCs(double seconds) =>
        (int)Math.Round((seconds * 1000.0 - OffsetMs) / (10.0 * TimeRatio));

    /// <summary>再生位置（タグ時刻）に該当する行インデックスを返す。</summary>
    public int? FindLineIndexAtTime(int cs)
    {
        int? best = null;
        int bestStart = int.MinValue;
        for (int i = 0; i < Document.Lines.Count; i++)
        {
            var line = Document.Lines[i];
            if (line.IsEmpty) continue;
            if (line.GetFirstTimeCs() is not int start) continue;
            if (start <= cs && start > bestStart)
            {
                best = i;
                bestStart = start;
            }
        }
        return best;
    }

    /// <summary>再生追従ハイライトを更新し、現在行のインデックスを返す。</summary>
    public int? UpdateCurrentLine(int cs)
    {
        int? index = FindLineIndexAtTime(cs);
        for (int i = 0; i < Lines.Count; i++)
        {
            Lines[i].IsCurrent = i == index;
        }
        return index;
    }

    // ------------------------------------------------------------ 絵文字

    public ObservableCollection<EmojiSlotViewModel> EmojiSlots { get; } =
        new(Enumerable.Range(1, 20).Select(i => new EmojiSlotViewModel(i)));

    /// <summary>20 スロットに入りきらなかった曲内 @Emoji（クリック挿入のみ）。</summary>
    public ObservableCollection<EmojiEntry> UnslottedEmoji { get; } = new();

    /// <summary>スロット表示を（グローバル＋曲上書きから）更新する。</summary>
    public void RefreshEmojiSlots()
    {
        foreach (var slot in EmojiSlots)
        {
            var song = Document.EmojiEntries.FirstOrDefault(e => e.Slot == slot.Slot);
            var global = Settings.GlobalEmojiList.FirstOrDefault(e => e.Slot == slot.Slot);
            slot.Entry = song ?? global;
            slot.IsSongOverride = song is not null;
        }

        // スロット表示に出ていないエントリは、スロット番号の状態にかかわらず必ずここに出す
        // （スロット番号の二重占有などがあってもエントリが不可視にならないようにする）
        var displayed = new HashSet<EmojiEntry>(
            EmojiSlots.Where(s => s.Entry is not null).Select(s => s.Entry!));
        UnslottedEmoji.Clear();
        var seen = new HashSet<string>(displayed.Select(e => e.ReplaceChar));
        foreach (var e in Document.EmojiEntries.Where(e => !displayed.Contains(e) && e.ReplaceChar.Length > 0))
        {
            if (seen.Add(e.ReplaceChar)) UnslottedEmoji.Add(e);
        }
        foreach (var e in Settings.GlobalEmojiList.Where(e => !displayed.Contains(e) && e.ReplaceChar.Length > 0))
        {
            if (seen.Add(e.ReplaceChar)) UnslottedEmoji.Add(e);
        }
    }

    /// <summary>曲プロジェクトに保存されたスロット並び順を適用する。</summary>
    private void ApplySavedSlotOrder(Dictionary<string, int> savedSlots)
    {
        if (savedSlots.Count == 0) return;

        // いったん全曲内エントリのスロットを外し、保存された割り当てを適用
        foreach (var e in Document.EmojiEntries) e.Slot = null;

        var used = new HashSet<int>();
        foreach (var e in Document.EmojiEntries)
        {
            if (savedSlots.TryGetValue(e.ReplaceChar, out int slot) &&
                slot is >= 1 and <= 20 && used.Add(slot))
            {
                e.Slot = slot;
            }
        }

        // 保存に無かったエントリは空きスロットへ
        AssignSlotsToSongEmoji();
        RefreshEmojiSlots();
    }

    /// <summary>
    /// パレットの現在の並び順（EmojiSlots の順）どおりにスロット番号 1–20 を振り直す。
    /// ドラッグ＆ドロップによる並び替えの確定処理。
    /// </summary>
    public void ApplySlotOrderFromView()
    {
        var entries = EmojiSlots.Select(s => s.Entry).ToList();
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i] is { } e) e.Slot = i + 1;
        }

        // VM をスロット番号順に作り直す
        EmojiSlots.Clear();
        for (int i = 1; i <= 20; i++)
        {
            EmojiSlots.Add(new EmojiSlotViewModel(i));
        }
        RefreshEmojiSlots();
        Settings.Save();  // グローバル分の並びを保存
        SaveProject();    // 曲分の並びを保存
        StatusText = "絵文字スロットの並びを変更しました";
    }

    /// <summary>スロット外のエントリをキー付きスロットへ昇格させる（空きが無ければ末尾スロットと入れ替え）。</summary>
    public void PromoteEmojiToSlot(EmojiEntry entry)
    {
        int free = Enumerable.Range(1, 20).FirstOrDefault(i => EmojiSlots.First(s => s.Slot == i).Entry is null);
        if (free == 0)
        {
            // 空きが無い → スロット 20 を持つエントリを曲内・グローバルの両方から外して入れ替え
            // （曲内だけ外すと、グローバル側が 20 を持ったままの場合に二重占有になり
            //   昇格したエントリがどのリストにも表示されなくなる）
            free = 20;
            foreach (var e in Document.EmojiEntries.Where(e => e.Slot == free && e != entry).ToList()) e.Slot = null;
            foreach (var e in Settings.GlobalEmojiList.Where(e => e.Slot == free && e != entry).ToList()) e.Slot = null;
        }
        entry.Slot = free;
        RefreshEmojiSlots();
        Settings.Save();  // グローバルエントリの割り当て変更も保存する
        SaveProject();
        StatusText = $"{entry.ReplaceChar} をキー {EmojiSlotViewModel.KeyLabels[free - 1]} に割り当てました（ドラッグで並び替えできます）";
    }

    private EmojiTagSettings EmojiTagSettings => new()
    {
        LeadCs = Settings.EmojiLeadCs,
        PerEmoji = Settings.EmojiTagPerEmoji,
    };

    /// <summary>
    /// 実効絵文字リスト（＋追加の文字列）から出現マッチャーを作る。
    /// プレースホルダ文字（＿）も絵文字と同じタグ付け・除外の対象に含める。
    /// </summary>
    /// <summary>その文書（タブ）の @Emoji とアプリ共通の絵文字・プレースホルダ（＿）の matcher（表示時刻の計算をタブごとにするとき）。</summary>
    public EmojiMatcher CreateEmojiMatcherFor(LyricsDocument doc)
    {
        var strings = GetEffectiveEmojiList(doc).Select(e => e.ReplaceChar);
        if (!string.IsNullOrEmpty(Settings.PlaceholderChar)) strings = strings.Append(Settings.PlaceholderChar);
        return new EmojiMatcher(strings);
    }

    public EmojiMatcher CreateEmojiMatcher(string? extra = null)
    {
        var strings = GetEffectiveEmojiList().Select(e => e.ReplaceChar);
        if (!string.IsNullOrEmpty(Settings.PlaceholderChar)) strings = strings.Append(Settings.PlaceholderChar);
        if (extra is not null) strings = strings.Append(extra);
        return new EmojiMatcher(strings);
    }

    /// <summary>スロット番号 → 置き換え文字列。未設定なら null。</summary>
    public string? GetSlotEmojiString(int slotNumber)
    {
        var slot = EmojiSlots.FirstOrDefault(s => s.Slot == slotNumber);
        return slot is not null && slot.HasEntry ? slot.Entry!.ReplaceChar : null;
    }

    /// <summary>
    /// 選択行の生テキスト raw のカーソル位置 cursor に絵文字（置き換え文字列）を挿入し、
    /// タイムタグを自動付与した新しい生テキストとカーソル位置を返す。
    /// </summary>
    public (string NewRaw, int NewCursor)? InsertEmojiIntoRaw(string raw, int cursor, string emojiChar)
    {
        PushUndo();
        cursor = SnapCursorOutsideToken(raw, Math.Clamp(cursor, 0, raw.Length));

        var line = TextEditModeFormat.ParseLyricLine(raw);
        int charIndex = TextEditModeFormat.ParseLyricLine(raw[..cursor]).Chars.Count;
        if (SelectedLine is not null) CharFontOperations.CopyCharFonts(Document.Lines[SelectedLine.Index], line);

        var matcher = CreateEmojiMatcher(emojiChar);
        int inserted = EmojiTagger.InsertEmoji(line, charIndex, emojiChar, matcher, EmojiTagSettings, out int? closedEnd);

        if (SelectedLine is not null)
        {
            Document.Lines[SelectedLine.Index] = line;
            SelectedLine.ReplaceModel(line);
            MarkModified();
        }

        SetInsertedEmojiStatus(emojiChar, line, matcher, closedEnd);
        NoteComposedFonts(AutoComposeFontsFor(line)); // 2 種類続けて入れたら、組み合わせのフォント設定を作る

        string newRaw = TextEditModeFormat.WriteLyricLine(line);
        int newCursor = FindCursorAfterCharIndex(newRaw, charIndex + inserted);
        return (newRaw, newCursor);
    }

    /// <summary>ドキュメント全体の絵文字タイムタグを付け直す。</summary>
    public void RetagAllEmoji()
    {
        var matcher = CreateEmojiMatcher();
        if (matcher.IsEmpty)
        {
            StatusText = "絵文字リストが空です（絵文字 > 絵文字リスト編集 で設定してください）";
            return;
        }
        PushUndo();
        EmojiTagger.RetagAll(Document, matcher, EmojiTagSettings);
        foreach (var line in Lines) line.RaiseAllChanged();
        MarkModified();
        StatusText = "絵文字のタイムタグを再計算しました";
    }

    /// <summary>カーソルが [..] / {..} トークンの内側にある場合、トークンの直後へ移動する。</summary>
    internal static int SnapCursorOutsideToken(string raw, int cursor)
    {
        int i = 0;
        while (i < raw.Length)
        {
            char c = raw[i];
            if (c is '[' or '{')
            {
                char close = c == '[' ? ']' : '}';
                int end = raw.IndexOf(close, i + 1);
                if (end < 0) break;
                if (cursor > i && cursor <= end) return end + 1;
                i = end + 1;
                continue;
            }
            i++;
        }
        return cursor;
    }

    /// <summary>生テキスト上で charIndex 個の CharUnit を消費した直後の位置を返す。</summary>
    private static int FindCursorAfterCharIndex(string raw, int charIndex)
    {
        for (int pos = 0; pos <= raw.Length; pos++)
        {
            pos = SnapCursorOutsideToken(raw, pos);
            if (pos > raw.Length) break;
            if (TextEditModeFormat.ParseLyricLine(raw[..pos]).Chars.Count >= charIndex)
            {
                return pos;
            }
        }
        return raw.Length;
    }

    // ------------------------------------------------------ 絵文字挿入ビュー

    /// <summary>
    /// 挿入ビューの 1 行分の表示テキスト。行末の空白は目視できないため
    /// 可視化文字（半角 → ␣、全角 → □）に置き換えて表示する（1 文字 = 1 文字の
    /// 置き換えなのでオフセット計算には影響しない。データ自体は変わらない）。
    /// </summary>
    public static string FormatInsertViewLine(string displayText)
    {
        int end = displayText.Length;
        while (end > 0 && displayText[end - 1] is ' ' or '　')
        {
            end--;
        }
        if (end == displayText.Length) return displayText;

        var sb = new System.Text.StringBuilder(displayText[..end]);
        for (int i = end; i < displayText.Length; i++)
        {
            sb.Append(displayText[i] == ' ' ? '␣' : '□'); // ␣ / □
        }
        return sb.ToString();
    }

    /// <summary>
    /// 挿入ビュー用の全文テキスト（タグ・スペーサーなし、行区切りは \r）。
    /// WinUI の TextBox は改行を \r に正規化するため、オフセット計算も \r 前提で行う。
    /// </summary>
    public string BuildInsertViewText() =>
        string.Join("\r", Document.Lines.Select(l => FormatInsertViewLine(l.GetDisplayText())));

    /// <summary>挿入ビューの表示オフセット → (行, 行内の表示文字オフセット)。</summary>
    public (int LineIndex, int CharOffset)? MapInsertViewOffset(int offset)
    {
        int pos = 0;
        for (int i = 0; i < Document.Lines.Count; i++)
        {
            string t = Document.Lines[i].GetDisplayText();
            if (offset <= pos + t.Length) return (i, Math.Max(0, offset - pos));
            pos += t.Length + 1; // \r
        }
        return Document.Lines.Count == 0
            ? null
            : (Document.Lines.Count - 1, Document.Lines[^1].GetDisplayText().Length);
    }

    /// <summary>指定行の先頭の表示オフセット。</summary>
    public int GetInsertViewLineStart(int lineIndex)
    {
        int pos = 0;
        for (int i = 0; i < lineIndex && i < Document.Lines.Count; i++)
        {
            pos += Document.Lines[i].GetDisplayText().Length + 1;
        }
        return pos;
    }

    /// <summary>
    /// 挿入ビューのカーソル位置に絵文字（置き換え文字列）を挿入する。
    /// 成功時は挿入後のカーソル位置（表示オフセット）を返す。
    /// </summary>
    public int? InsertEmojiAtViewOffset(int offset, string emojiChar)
    {
        if (MapInsertViewOffset(offset) is not var (lineIndex, charOffset)) return null;

        PushUndo();
        var line = Document.Lines[lineIndex];

        // 表示文字オフセット → CharUnit 挿入位置（スペーサーは表示幅 0）
        int unitIndex = DisplayOffsetToUnitIndex(line, charOffset);

        var matcher = CreateEmojiMatcher(emojiChar);
        int before = line.GetDisplayText().Length;
        EmojiTagger.InsertEmoji(line, unitIndex, emojiChar, matcher, EmojiTagSettings, out int? closedEnd);

        if (lineIndex < Lines.Count) Lines[lineIndex].RaiseAllChanged();
        MarkModified();

        SetInsertedEmojiStatus(emojiChar, line, matcher, closedEnd);
        NoteComposedFonts(AutoComposeFontsFor(line)); // 2 種類続けて入れたら、組み合わせのフォント設定を作る

        // 絵文字の後ろへ（直前の文字の終わりのタグを載せる空白を足したときはその分も進める。スペーサーは表示幅 0）
        return GetInsertViewLineStart(lineIndex) + charOffset + (line.GetDisplayText().Length - before);
    }

    /// <summary>
    /// 絵文字を挿入したときのステータスバーの知らせ（closedEndCs は直前の文字の終わりのタグとして足した時刻）。
    /// 時刻を設定できなかった・終わりのタグを足したことは、挿入のあとのチェックの結果で消えないよう、次のチェックの結果の前にも出す。
    /// </summary>
    private void SetInsertedEmojiStatus(string emojiChar, LyricsLine line, EmojiMatcher matcher, int? closedEndCs)
    {
        string? detail = EmojiTagger.HasUntaggableEmoji(line, matcher)
            ? "直後にタイムタグ付きの文字が無いため時刻は未設定です"
            : closedEndCs is int cs
                ? $"直前の文字の終わりが巻き戻らないよう、終わりのタイムタグ {TimeTag.FormatSigned(cs)} を足しました"
                : null;
        StatusText = detail is null ? $"絵文字 {emojiChar} を挿入しました" : $"絵文字 {emojiChar} を挿入しました（{detail}）";
        _noticeBeforeCheck = detail is null ? null : StatusText;
    }

    /// <summary>行内の表示文字オフセット → CharUnit 挿入位置（スペーサーは表示幅 0）。</summary>
    internal static int DisplayOffsetToUnitIndex(LyricsLine line, int charOffset)
    {
        int unitIndex = 0;
        int disp = 0;
        foreach (var c in line.Chars)
        {
            if (disp >= charOffset) break;
            if (!c.IsSpacer) disp += c.Text.Length;
            unitIndex++;
        }
        return unitIndex;
    }

    /// <summary>
    /// 挿入ビューのカーソル位置にある絵文字を削除する。
    /// forward=true は Delete（カーソル位置の絵文字）、false は Backspace（カーソル直前の絵文字）。
    /// 成功時は削除後のカーソル位置を返す。絵文字以外は削除しない。
    /// </summary>
    public int? DeleteEmojiAtViewOffset(int offset, bool forward)
    {
        // 定型文（「（間奏）」など）はまとめて消す
        if (DeletePhraseAtViewOffset(offset, forward) is int afterPhrase) return afterPhrase;
        if (MapInsertViewOffset(offset) is not var (lineIndex, charOffset)) return null;
        var line = Document.Lines[lineIndex];
        var matcher = CreateEmojiMatcher();
        if (matcher.IsEmpty)
        {
            StatusText = "絵文字リストが空です";
            return null;
        }

        // 各出現の表示オフセット範囲を計算して対象を探す
        var occurrences = matcher.FindOccurrences(line.Chars);
        var emojiUnitIndexes = new HashSet<int>();
        foreach (var o in occurrences)
        {
            for (int i = o.Start; i < o.EndExclusive; i++) emojiUnitIndexes.Add(i);
        }

        EmojiMatcher.Occurrence? target = null;
        int targetDispStart = 0;
        {
            int disp = 0;
            int occIdx = 0;
            for (int i = 0; i < line.Chars.Count && occIdx < occurrences.Count; i++)
            {
                var occ = occurrences[occIdx];
                if (i == occ.Start)
                {
                    int dispEnd = disp + occ.Value.Length;
                    bool hit = forward
                        ? charOffset >= disp && charOffset < dispEnd   // Delete: カーソルが出現の中か先頭
                        : charOffset > disp && charOffset <= dispEnd;  // Backspace: カーソルが出現の中か直後
                    if (hit)
                    {
                        target = occ;
                        targetDispStart = disp;
                        break;
                    }
                    disp = dispEnd;
                    i = occ.EndExclusive - 1;
                    occIdx++;
                    continue;
                }
                if (!line.Chars[i].IsSpacer) disp += line.Chars[i].Text.Length;
            }
        }

        if (target is not { } t)
        {
            // 絵文字が無ければ空白（半角・全角）の削除を試みる
            return DeleteSpaceAtViewOffset(offset, lineIndex, charOffset, forward);
        }

        PushUndo();

        // 出現ユニット＋絵文字チェーン用の隣接スペーサーを削除
        var removeIndexes = new List<int>();
        for (int i = t.Start; i < t.EndExclusive; i++) removeIndexes.Add(i);
        int after = t.EndExclusive;
        if (after < line.Chars.Count && line.Chars[after].IsSpacer && emojiUnitIndexes.Contains(after + 1))
        {
            removeIndexes.Add(after);
        }
        else
        {
            int before = t.Start - 1;
            if (before >= 0 && line.Chars[before].IsSpacer && emojiUnitIndexes.Contains(before - 1))
            {
                removeIndexes.Add(before);
            }
        }
        foreach (int i in removeIndexes.OrderByDescending(x => x))
        {
            line.Chars.RemoveAt(i);
        }

        EmojiTagger.RetagLine(line, matcher, EmojiTagSettings);
        if (lineIndex < Lines.Count) Lines[lineIndex].RaiseAllChanged();
        MarkModified();
        StatusText = $"絵文字 {t.Value} を削除しました";

        return GetInsertViewLineStart(lineIndex) + targetDispStart;
    }

    private static bool IsSpaceChar(CharUnit c) => c.Text is " " or "　";

    /// <summary>
    /// カーソルに隣接する空白（半角・全角）を削除する。
    /// 空白にタイムタグが付いていた場合はタグをスペーサーに移して時刻情報を保持する。
    /// </summary>
    private int? DeleteSpaceAtViewOffset(int offset, int lineIndex, int charOffset, bool forward)
    {
        var line = Document.Lines[lineIndex];
        int unitIndex = DisplayOffsetToUnitIndex(line, charOffset);

        // Del はカーソル位置以降、BS はカーソル位置より前の最初の非スペーサー文字を見る
        int target = -1;
        if (forward)
        {
            for (int i = unitIndex; i < line.Chars.Count; i++)
            {
                if (line.Chars[i].IsSpacer) continue;
                target = i;
                break;
            }
        }
        else
        {
            for (int i = Math.Min(unitIndex, line.Chars.Count) - 1; i >= 0; i--)
            {
                if (line.Chars[i].IsSpacer) continue;
                target = i;
                break;
            }
        }

        if (target < 0 || !IsSpaceChar(line.Chars[target]))
        {
            StatusText = "カーソル位置に絵文字・空白がありません（歌詞の文字はここでは削除できません）";
            return null;
        }

        PushUndo();
        if (line.Chars[target].TimeCs is int tagCs)
        {
            // タグ付き空白 → 表示幅 0 のスペーサーに置き換えて時刻を残す
            line.Chars[target] = new CharUnit { Text = CharUnit.Spacer, TimeCs = tagCs };
        }
        else
        {
            line.Chars.RemoveAt(target);
        }
        if (lineIndex < Lines.Count) Lines[lineIndex].RaiseAllChanged();
        MarkModified();
        StatusText = "空白を削除しました";

        return forward ? offset : offset - 1;
    }

    /// <summary>
    /// 挿入ビューのカーソル位置に空白を挿入する（タイムタグなし。文字位置の調整用）。
    /// カーソルが絵文字（置き換え文字列）の内側にある場合は、その直後へずらして挿入する。
    /// 成功時は挿入後のカーソル位置を返す。
    /// </summary>
    public int? InsertSpaceAtViewOffset(int offset, bool fullWidth)
    {
        if (MapInsertViewOffset(offset) is not var (lineIndex, charOffset)) return null;
        var line = Document.Lines[lineIndex];
        int unitIndex = DisplayOffsetToUnitIndex(line, charOffset);

        // 絵文字の置き換え文字列を分断しないようにする
        var matcher = CreateEmojiMatcher();
        foreach (var occ in matcher.FindOccurrences(line.Chars))
        {
            if (unitIndex > occ.Start && unitIndex < occ.EndExclusive)
            {
                unitIndex = occ.EndExclusive;
                break;
            }
        }

        PushUndo();
        line.Chars.Insert(unitIndex, new CharUnit { Text = fullWidth ? "　" : " " });
        if (lineIndex < Lines.Count) Lines[lineIndex].RaiseAllChanged();
        MarkModified();
        StatusText = fullWidth ? "全角スペースを挿入しました" : "半角スペースを挿入しました";

        int disp = 0;
        for (int i = 0; i <= unitIndex; i++)
        {
            if (!line.Chars[i].IsSpacer) disp += line.Chars[i].Text.Length;
        }
        return GetInsertViewLineStart(lineIndex) + disp;
    }

    /// <summary>挿入ビューのカーソル位置で行を分割する。成功時は新しいカーソル位置を返す。</summary>
    public int? SplitLineAtViewOffset(int offset)
    {
        if (MapInsertViewOffset(offset) is not var (lineIndex, charOffset)) return null;
        var line = Document.Lines[lineIndex];
        int unitIndex = DisplayOffsetToUnitIndex(line, charOffset);

        PushUndo();
        LineOperations.SplitLine(Document, lineIndex, unitIndex);
        RebuildLinesPreservingMarks();
        MarkModified();
        StatusText = "行を分割しました";
        return offset + 1; // 改行が 1 文字分入る
    }

    /// <summary>挿入ビューのカーソル行に次の行を結合する。成功時はカーソル位置（変化なし）を返す。</summary>
    public int? JoinLineAtViewOffset(int offset, bool insertSpace = false)
    {
        if (MapInsertViewOffset(offset) is not var (lineIndex, _)) return null;
        if (lineIndex + 1 >= Document.Lines.Count) return null;

        PushUndo();
        LineOperations.JoinWithNextLine(Document, lineIndex, insertSpace);
        RebuildLinesPreservingMarks();
        MarkModified();
        StatusText = insertSpace ? "行を結合しました（スペースを挿入）" : "行を結合しました";
        return offset;
    }

    /// <summary>
    /// 挿入ビューのカーソル位置に「先行タイムタグ」を挿入する。
    /// 時刻は直後のタイムタグ付き実文字（絵文字・スペーサー除く）の開始時間 − 絵文字表示秒数。
    /// 文字は増やさず、タグを載せたスペーサー（RhythmicaLyrics の 2 連タグ表現）を挿入する。
    /// 成功時はカーソル位置（変化なし）を返す。
    /// </summary>
    public int? InsertLeadTagAtViewOffset(int offset)
    {
        if (MapInsertViewOffset(offset) is not var (lineIndex, charOffset)) return null;
        var line = Document.Lines[lineIndex];
        int unitIndex = DisplayOffsetToUnitIndex(line, charOffset);

        // 直後の「絵文字でもスペーサーでもない」タイムタグ付き文字を探す
        var matcher = CreateEmojiMatcher();
        var emojiUnitIndexes = new HashSet<int>();
        foreach (var o in matcher.FindOccurrences(line.Chars))
        {
            for (int i = o.Start; i < o.EndExclusive; i++) emojiUnitIndexes.Add(i);
        }
        int? baseCs = null;
        for (int i = unitIndex; i < line.Chars.Count; i++)
        {
            var c = line.Chars[i];
            if (c.IsSpacer || emojiUnitIndexes.Contains(i)) continue;
            if (c.TimeCs is int t)
            {
                baseCs = t;
                break;
            }
        }
        if (baseCs is not int b)
        {
            StatusText = "カーソル位置より後にタイムタグ付きの文字がありません（先行タグを付けられません）";
            return null;
        }

        // 0 秒より前になってもマイナスのまま持つ（保存・書き出しでは 0 秒。NegativeTimes）
        int leadCs = b - Settings.EmojiLeadCs;
        PushUndo();
        line.Chars.Insert(unitIndex, new CharUnit { Text = CharUnit.Spacer, TimeCs = leadCs });
        if (lineIndex < Lines.Count) Lines[lineIndex].RaiseAllChanged();
        MarkModified();
        string negative = leadCs < 0 ? "。0 秒より前なので、保存・書き出しでは 0 秒になります" : "";
        StatusText = $"先行タグ {TimeTag.FormatSigned(leadCs)} を挿入しました（直後のタグ {TimeTag.FormatSigned(b)} の {Settings.EmojiLeadSeconds:0.#} 秒前{negative}。削除は Ctrl+Z か行エディタで）";
        return offset;
    }

    // ------------------------------------------------------ テンプレート

    /// <summary>
    /// 現在の設定＋実効絵文字リスト（曲内 @Emoji 含む）をテンプレートとして保存する。
    /// ニコカラメーカー3 のフォント設定は含めない（CopyFrom が取り込まないので写しの N3FontSets は空）。
    /// </summary>
    public void SaveTemplate(string path)
    {
        var snapshot = new AppSettings();
        snapshot.CopyFrom(Settings);
        snapshot.GlobalEmojiList = GetEffectiveEmojiList().Select(e => e.Clone()).ToList();
        snapshot.Save(path);
        StatusText = $"テンプレートを保存しました: {Path.GetFileName(path)}（絵文字 {snapshot.GlobalEmojiList.Count} 件＋字幕フォント・チェック設定）";
    }

    /// <summary>
    /// テンプレートを読み込んでアプリ設定（グローバル）に適用する。
    /// 読み込めないときは例外を投げ、設定を変えない（既定値で上書きしない）。
    /// 起動時に設定ファイルを読み込めなかったときは、適用しても保存されない（<see cref="AppSettings.LoadFailed"/>）ので、そう表示する。
    /// </summary>
    public void LoadTemplate(string path)
    {
        var template = AppSettings.LoadStrict(path);
        Settings.CopyFrom(template);
        Settings.Save();
        RefreshEmojiSlots();
        string notSaved = Settings.LoadFailed ? "（設定ファイルを読み込めなかったため保存されません）" : "";
        StatusText = $"テンプレートを適用しました: {Path.GetFileName(path)}（絵文字 {Settings.GlobalEmojiList.Count} 件、{Settings.FontFamily} {Settings.FontSizePx:F0}px）{notSaved}";
    }

    // -------------------------------------------------- ニコカラメーカー連携

    /// <summary>
    /// 実表示区間を取り込んだ n3proj の歌詞設定タブ（ページ衝突チェックで推定値の代わりに使う。行と表示時刻は <see cref="N3ProjSourceTab"/>）。
    /// </summary>
    private List<N3ProjSourceTab>? _n3projLineTimes;

    /// <summary>
    /// n3proj の実表示区間と、行に持たせた表示時刻（表示終了）をドキュメントの行に対応付ける。
    /// 実表示区間は、歌詞（文字とタイムタグ。絵文字の開始タグは除く）が n3proj の行と同じ行だけに適用する
    /// （<see cref="N3ProjImport.FindSource"/>。読み込みの照合と同じ）。書き出したあとに歌詞を直した行・分けた行には当てない
    /// （同じフォルダの n3proj は前に書き出したものが多く、歌い出しの時刻だけで当てると、分ける前の行の表示終了が前半の行に付く）。
    /// ニコカラメーカーの時刻はタイムタグと同じ基準の ms（@Offset は適用前）。
    /// </summary>
    private Dictionary<int, (int StartCs, int EndCs)>? BuildLineDisplayOverrides(Func<CharUnit, bool>? exclude)
    {
        var result = new Dictionary<int, (int, int)>();
        if (_n3projLineTimes is { Count: > 0 } sources)
        {
            var (_, matched) = N3ProjImport.FindSource(Document, _activeTab.Name, sources, CreateEmojiMatcher());
            foreach (var (i, (beginMs, endMs)) in matched) result[i] = (beginMs / 10, endMs / 10);
        }

        // 行に持たせた表示時刻（手で直した値・読み込んだ値・自動調整の値）は実表示区間より優先する
        for (int i = 0; i < Document.Lines.Count; i++)
        {
            var line = Document.Lines[i];
            if (line.ShowEndCs is not int endCs) continue;
            int startCs = line.ShowBeginCs
                ?? (result.TryGetValue(i, out var disp) ? disp.Item1 : (line.GetFirstTimeCs(exclude) ?? endCs));
            result[i] = (startCs, endCs);
        }
        return result.Count > 0 ? result : null;
    }

    /// <summary>
    /// 挿入ビューのカーソル位置に対応するタイムタグ時刻を返す（カーソル位置から再生用）。
    /// カーソル位置以降で最初にタグを持つ実文字（絵文字・プレースホルダを除く）の時刻。
    /// </summary>
    /// <summary>
    /// カーソル位置の直前・直後のタイムタグ時刻（情報表示用）。
    /// 絵文字・スペーサーに付いたタグもそのまま含める（G で入れた先行タグの確認にも使う）。
    /// </summary>
    public (int? PrevCs, int? NextCs) GetTagTimesAroundViewOffset(int offset)
    {
        if (MapInsertViewOffset(offset) is not var (lineIndex, charOffset)) return (null, null);

        var line = Document.Lines[lineIndex];
        int unitIndex = DisplayOffsetToUnitIndex(line, charOffset);

        // 直前: 現在行のカーソルより前 → それでも無ければ前の行を末尾から
        int? prev = null;
        for (int i = Math.Min(unitIndex, line.Chars.Count) - 1; i >= 0 && prev is null; i--)
        {
            prev = line.Chars[i].TimeCs;
        }
        for (int li = lineIndex - 1; li >= 0 && prev is null; li--)
        {
            var l = Document.Lines[li];
            if (l.EndTimeCs is int e) { prev = e; break; }
            for (int i = l.Chars.Count - 1; i >= 0 && prev is null; i--) prev = l.Chars[i].TimeCs;
        }

        // 直後: 現在行のカーソル以降 → 無ければ後続行
        int? next = null;
        for (int li = lineIndex; li < Document.Lines.Count && next is null; li++)
        {
            var l = Document.Lines[li];
            int start = li == lineIndex ? unitIndex : 0;
            for (int i = start; i < l.Chars.Count && next is null; i++) next = l.Chars[i].TimeCs;
            if (next is null && l.EndTimeCs is int e) next = e;
        }

        return (prev, next);
    }

    public int? FindTimeAtViewOffset(int offset)
    {
        if (MapInsertViewOffset(offset) is not var (lineIndex, charOffset)) return null;
        var matcher = CreateEmojiMatcher();

        for (int li = lineIndex; li < Document.Lines.Count; li++)
        {
            var line = Document.Lines[li];
            var emojiUnits = matcher.IsEmpty ? null : matcher.CollectUnits(line);
            int startUnit = li == lineIndex ? DisplayOffsetToUnitIndex(line, charOffset) : 0;
            for (int i = startUnit; i < line.Chars.Count; i++)
            {
                var c = line.Chars[i];
                if (c.IsSpacer || emojiUnits?.Contains(c) == true) continue;
                if (c.TimeCs is int t) return t;
            }
            if (line.EndTimeCs is int end && li == lineIndex) return end;
        }
        return null;
    }

    /// <summary>
    /// 再生位置（タグ時刻）に対応する挿入ビューのカーソル位置。
    /// 「次に歌われる実文字」（絵文字を除く、時刻 &gt; cs の最初の文字）の直前を返す。
    /// </summary>
    public int? FindInsertViewOffsetForTime(int cs)
    {
        var matcher = CreateEmojiMatcher();
        int pos = 0;
        foreach (var line in Document.Lines)
        {
            var emojiUnits = matcher.IsEmpty ? null : matcher.CollectUnits(line);
            foreach (var c in line.Chars)
            {
                if (c.IsSpacer) continue;
                bool isEmoji = emojiUnits?.Contains(c) == true;
                if (!isEmoji && c.TimeCs is int t && t > cs)
                {
                    return pos;
                }
                pos += c.Text.Length;
            }
            pos += 1; // \r
        }
        return null;
    }

    // ------------------------------------------------------------ 検証

    /// <summary>グローバル＋曲ごと上書きをマージした実効 @Emoji リスト。</summary>
    public List<EmojiEntry> GetEffectiveEmojiList() => GetEffectiveEmojiList(Document);

    /// <summary>その文書（タブ）の @Emoji と、アプリ共通の絵文字（同じ置き換え文字列は文書のものを使う）。</summary>
    public List<EmojiEntry> GetEffectiveEmojiList(LyricsDocument doc)
    {
        var result = new List<EmojiEntry>();
        var songChars = new HashSet<string>(doc.EmojiEntries.Select(e => e.ReplaceChar));
        result.AddRange(doc.EmojiEntries);
        result.AddRange(Settings.GlobalEmojiList.Where(e => !songChars.Contains(e.ReplaceChar)));
        return result;
    }

    /// <summary>全チェックを実行して検証パネルと行リストの表示を更新する。</summary>
    public void RunValidation()
    {
        var matcher = CreateEmojiMatcher(); // プレースホルダ（＿）も除外対象に含む
        Func<CharUnit, bool>? exclude = null;
        if (!matcher.IsEmpty)
        {
            var emojiUnits = matcher.CollectUnits(Document);
            if (emojiUnits.Count > 0) exclude = emojiUnits.Contains;
        }

        Issues.Clear();
        foreach (var line in Lines) line.ResetIssueMarks();

        // 0) 各行に当たるフォント設定・字幕の見た目・プレビュー・横幅と、行の画面上の四角（1)・1') はこの四角を使い、
        //    レイアウトで別の場所に出る前後のページの行を組にしない）
        UpdateLineFonts();

        // 1) ページ間行衝突（最重要）
        // n3proj 由来の実表示区間があれば推定値の代わりに使う
        var collisionSettings = Settings.ToCollisionSettings(exclude);
        collisionSettings.LineDisplayCs = BuildLineDisplayOverrides(exclude);
        collisionSettings.LineShowBeginCs = BuildManualShowBegins();
        collisionSettings.LineAreas = CurrentLineAreas();
        collisionSettings.SingleLineAreas = CurrentSingleLineAreas(); // 1 行だけのページの行は、比べる段に出たときの場所
        collisionSettings.SingleLineRows = CurrentSingleLineRows(); // 1 行だけのページの段は字幕のプレビューと同じ
        var collisions = PageRowCollisionValidator.Validate(Document, collisionSettings);
        foreach (var issue in collisions) AddPairIssue(issue);

        // 1') 表示時刻（書き出しと同じ計算で、前の行がワイプの途中で消える組・絵文字が下限より短くなる行）。
        //     ページ衝突のエラーが出ている組には重ねて出さない
        var collisionErrors = collisions
            .Where(i => i.Severity == IssueSeverity.Error && i.RelatedLineIndex is int)
            .Select(i => (Prev: i.RelatedLineIndex!.Value, Next: i.LineIndex))
            .ToHashSet();
        var show = CreateShowTimeSettings(_activeTab.Name);
        foreach (var issue in N3ShowTimeValidator.Validate(Document, N3ShowTimePlanner.Plan(Document, show), show, collisionErrors))
        {
            AddPairIssue(issue);
        }

        // 2) 横幅（0) で、字幕のプレビューと同じ並べ方で測り、ページのレイアウト設定の左右余白で判定したもの）
        var widthResults = _lineWidths.Values.OrderBy(r => r.LineIndex).ToList();
        foreach (var issue in LineWidthValidator.ToIssues(widthResults))
        {
            Issues.Add(issue);
        }
        foreach (var r in widthResults)
        {
            if (r.Severity is IssueSeverity s && r.LineIndex < Lines.Count) Lines[r.LineIndex].SetRowIssue(s);
        }

        // 3) 同時歌唱などの重なり情報（正常ケースの目印）
        var overlapped = OverlapInfoDetector.Detect(Document, exclude);
        for (int i = 0; i < Lines.Count; i++)
        {
            Lines[i].SetOverlapInfo(overlapped.Contains(i));
        }

        // 4) 0 秒より前（マイナス）の時刻（アプリの中ではマイナスのまま持ち、保存・書き出しでは 0 秒になる）
        foreach (var issue in NegativeTimeValidator.Validate(Document)) AddPairIssue(issue);
        string? negativeNotice = NegativeTimeNotice();

        int errors = Issues.Count(i => i.Severity == IssueSeverity.Error);
        int warnings = Issues.Count(i => i.Severity == IssueSeverity.Warning);
        string result = Issues.Count == 0
            ? "チェック OK（問題なし）"
            : $"チェック結果: エラー {errors} 件 / 警告 {warnings} 件";
        StatusText = string.Join("　／　", new[] { _noticeBeforeCheck, negativeNotice, result }.Where(s => !string.IsNullOrEmpty(s)));
        _noticeBeforeCheck = null;
    }

    /// <summary>前のチェックのときの、表示中の文書の 0 秒より前のタイムタグの数（増えたときだけ知らせる）。</summary>
    private int _negativeTimesAtLastCheck;

    /// <summary>
    /// 0 秒より前のタイムタグが前のチェックより増えていれば、その知らせ（アイコン・先行タグ・定型文を曲の頭近くに入れたとき・早めたときなど）。
    /// 増えていなければ null。
    /// </summary>
    private string? NegativeTimeNotice()
    {
        int count = NegativeTimes.Count(Document);
        bool increased = count > _negativeTimesAtLastCheck;
        _negativeTimesAtLastCheck = count;
        if (!increased || NegativeTimes.Earliest(Document) is not int earliest) return null;
        return $"⚠ 0 秒より前の時刻があります（{count} 個、いちばん早いのは {NegativeTimes.FormatSeconds(earliest)}）。アプリの中ではこのまま持ち、保存・書き出しでは 0 秒になります";
    }

    /// <summary>
    /// 前後のページの同じ段の行の組のチェック結果（ページ衝突・表示時刻）を一覧に足し、
    /// 2 行の背景と、問題の時間の欄（次の行は表示開始、前の行は表示終了）を強調する。
    /// </summary>
    private void AddPairIssue(ValidationIssue issue)
    {
        Issues.Add(issue);
        if (issue.LineIndex >= 0 && issue.LineIndex < Lines.Count)
        {
            Lines[issue.LineIndex].SetRowIssue(issue.Severity);
            Lines[issue.LineIndex].MarkStartTimeIssue(issue.Severity); // 次行の表示開始
        }
        if (issue.RelatedLineIndex is int prev && prev >= 0 && prev < Lines.Count)
        {
            Lines[prev].SetRowIssue(issue.Severity);
            Lines[prev].MarkEndTimeIssue(issue.Severity); // 前行の表示終了
        }
    }

    private void UpdateTitle()
    {
        string? filePath = CurrentFilePath ?? Tabs.FirstOrDefault(t => t.IsMain)?.FilePath;
        string name = filePath is null ? "(無題)" : Path.GetFileName(filePath);
        string tab = _activeTab.IsMain ? "" : $" [{_activeTab.Name}]";
        WindowTitle = $"{name}{tab}{(IsModified ? " *" : "")} - {AppName}";
    }
}
