using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using NicoKaraPrep.Core.Model;

namespace NicoKaraPrep.Core.Formats;

/// <summary>n3proj へ書き出す歌詞設定タブ 1 つ分（ニコカラメーカーの歌詞設定パネルのタブに対応）。</summary>
public sealed class N3ProjExportTab
{
    /// <summary>歌詞設定の名称（メイン / コーラス1 / パート名 など）。</summary>
    public string Name { get; set; } = "メイン";

    public LyricsDocument Document { get; set; } = new();

    /// <summary>書き出す lrc の絶対パス。</summary>
    public string LyricsPath { get; set; } = "";

    /// <summary>固定レイアウト名（null / 空 = ページの行数に応じて自動選択）。</summary>
    public string? LayoutName { get; set; }

    /// <summary>上段の行を長めに表示するか（null = 全体設定に従う）。</summary>
    public bool? TopLong { get; set; }

    /// <summary>
    /// このタブの最初の行から使うフォント設定名（パート記号が出るまで。null = 既定のフォント設定）。
    /// ニコカラメーカー3 はタブをまたいでフォントを引き継がないので、タブごとにここから決め直す。
    /// </summary>
    public string? StartFontSetName { get; set; }

    /// <summary>このタブの表示時刻の設定（null = 書き出し全体の設定。タブの絵文字・行の画面上の四角を当てるとき）。</summary>
    public N3ShowTimeSettings? ShowTime { get; set; }
}

/// <summary>n3proj 書き出しのオプション。</summary>
public sealed class N3ProjExportOptions
{
    /// <summary>ベースにする既存 n3proj（背景素材・フォント・レイアウト・タイトル等を引き継ぐ）。null = 標準設定で生成。</summary>
    public string? BaseProjectPath { get; set; }

    /// <summary>読み込み済みのベース（テスト用。指定時は BaseProjectPath より優先）。</summary>
    public JsonObject? BaseProject { get; set; }

    /// <summary>プロジェクト名（空 = ファイル名）。</summary>
    public string ProjectName { get; set; } = "";

    /// <summary>背景素材にする動画（または音声）ファイル。null = ベースのまま。</summary>
    public string? MediaPath { get; set; }

    /// <summary>ベース無しのときの画面サイズ。</summary>
    public int ScreenWidth { get; set; } = 1920;

    public int ScreenHeight { get; set; } = 1080;

    /// <summary>行の表示時刻の計算設定。</summary>
    public N3ShowTimeSettings ShowTime { get; set; } = new();

    /// <summary>実効 @Emoji リスト（lrc のヘッダ出力とインライングラフィックス判定に使用）。</summary>
    public IReadOnlyList<EmojiEntry> EmojiEntries { get; set; } = Array.Empty<EmojiEntry>();

    /// <summary>NicoKaraPrep 側で定義したフォント設定（同名のベース設定を上書き、無ければ追加）。</summary>
    public IReadOnlyList<N3FontSet> FontSets { get; set; } = Array.Empty<N3FontSet>();

    public bool MergeFontSets { get; set; } = true;

    /// <summary>NicoKaraPrep で編集したレイアウト設定（同じ名前のベースのレイアウト設定に上書き、無い名前は追加）。</summary>
    public IReadOnlyList<N3Layout> Layouts { get; set; } = Array.Empty<N3Layout>();

    /// <summary><see cref="Layouts"/> をベースに合わせるか（false ならベースのレイアウト設定のまま）。</summary>
    public bool MergeLayouts { get; set; } = true;

    /// <summary>ベース無し・フォント設定無しのときに作る唯一のフォント設定。</summary>
    public N3FontSet? DefaultFont { get; set; }

    /// <summary>行の既定フォント設定名（パート記号が現れるまで適用。null = 先頭の設定）。</summary>
    public string? DefaultFontSetName { get; set; }

    /// <summary>パート記号によるフォント切り替えを次の行以降にも引き継ぐ（ニコカラメーカーの「行が変わっても維持」）。</summary>
    public bool ContinueFontAcrossLines { get; set; } = true;

    /// <summary>レイアウト自動選択の対象範囲（ニコカラメーカーの「適用対象レイアウト」。null = 全部）。</summary>
    public string? LayoutSelectableBegin { get; set; }

    public string? LayoutSelectableEnd { get; set; }

    /// <summary>
    /// ニコカラメーカー3 のアドオンの設定（字幕アクションの Id → AddOns\&lt;Id&gt;.json の中身。<c>$type</c> なし）。
    /// 自動で決めた既定の字幕アクションの値に使う（無い Id・null は既定値）。
    /// </summary>
    public IReadOnlyDictionary<string, JsonObject>? AddOnSettings { get; set; }

    /// <summary>曲の既定の字幕アクション（行ごとの指定が無い歌詞行に書くもの）。null = 自動（<see cref="N3ProjWriter.ResolveDefaultAction(JsonObject, N3ProjExportOptions)"/>）。</summary>
    public N3SubtitleAction? DefaultSubtitleAction { get; set; }

    /// <summary>
    /// ニコカラメーカー3 の「すべて同じ字幕アクションにする」の Id（自動のとき、ベースの n3proj に歌詞行のアクションが無ければ使う。
    /// null・知らない Id は文字単位フェード）。
    /// </summary>
    public string? DefaultSubtitleActionIdFromNkm3 { get; set; }

    /// <summary>CreateAppVer / ModifyAppVer に書くバージョン文字列。</summary>
    public string AppVersion { get; set; } = N3ProjWriter.DefaultAppVersion;

    /// <summary>lrc の文字コード（ニコカラメーカー推奨の BOM 付き UTF-8 が既定）。</summary>
    public Encoding LrcEncoding { get; set; } = EncodingDetector.Utf8Bom;
}

/// <summary>書き出し結果。</summary>
public sealed record N3ProjExportResult(
    string ProjectPath,
    IReadOnlyList<string> LyricsPaths,
    int LyricsLineCount,
    int FontSetCount,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string>? SizedFontSets = null);

/// <summary>
/// ニコカラメーカー3 のプロジェクト（.n3proj）を書き出す。
///
/// n3proj は ZIP（エントリ名 "0"）に UTF-8 の JSON を 1 つ入れたもので、内容はニコカラメーカーの
/// ProjectDataModel（SourceInfo / SourceLyricsInfos / TitleInfos / LyricsFonts / LyricsLayouts …）。
/// 歌詞設定（SourceLyricsInfos）はニコカラメーカーがアドオン（行分け・フォント選択・レイアウト選択・
/// 表示時刻調整・字幕アクション）を実行した結果と同じ形で生成し、ニコカラメーカー側での再計算を不要にする。
/// 行の種別: 0=空行 1=歌詞 2=ページ区切り 3=段落区切り（空行の直前に挿入される合成行）。
/// 文字の時刻: 同じタグ区間の文字は 先頭=(開始,-1) 中間=(-1,-1) 末尾=(-1,終了)、1 文字なら (開始,終了)。
/// </summary>
public static class N3ProjWriter
{
    public const string DefaultAppVersion = "Ver 13.79";

    /// <summary>ニコカラメーカーの TIME_TAG_TIME_MAX。</summary>
    public const int TimeMax = 5999990;

    private static readonly DateTime NoTime = DateTime.MinValue;

    /// <summary>lrc を書き出し、n3proj を保存する。</summary>
    public static N3ProjExportResult Write(string projectPath, IReadOnlyList<N3ProjExportTab> tabs, N3ProjExportOptions options)
    {
        if (tabs.Count == 0) throw new ArgumentException("書き出すタブがありません", nameof(tabs));

        var warnings = new List<string>();
        JsonObject? baseRoot = options.BaseProject;
        if (baseRoot is null && !string.IsNullOrEmpty(options.BaseProjectPath))
        {
            baseRoot = N3ProjFormat.ReadJsonObject(options.BaseProjectPath);
        }

        var sources = new List<TabSource>();
        var lrcPaths = new List<string>();
        foreach (var tab in tabs)
        {
            if (string.IsNullOrEmpty(tab.LyricsPath))
            {
                throw new ArgumentException($"タブ「{tab.Name}」の歌詞ファイルのパスが指定されていません");
            }
            string lrcPath = Path.GetFullPath(tab.LyricsPath);
            // lrc は n3proj の行（BuildProjectJson → BuildLineInfos）と同じく、絵文字の開始を表示開始へ寄せた歌詞から書く
            // （ニコカラメーカーが lrc を読み直しても文字の時刻が変わらないように）
            var (_, lyrics) = N3EmojiLead.PrepareTab(tab.Document, TabShowSettings(tab, options));
            string text = LrcFormat.Write(lyrics, new LrcWriteOptions
            {
                EmojiEntriesOverride = options.EmojiEntries,
                BaseFolder = Path.GetDirectoryName(lrcPath),
            });
            Directory.CreateDirectory(Path.GetDirectoryName(lrcPath)!);
            File.WriteAllText(lrcPath, text, options.LrcEncoding);
            sources.Add(new TabSource(tab, lrcPath, text, File.GetLastWriteTime(lrcPath)));
            lrcPaths.Add(lrcPath);
        }

        var sized = new List<string>();
        var root = BuildProjectJson(projectPath, sources, options, baseRoot, warnings, out int lineCount, out int fontCount, sized);
        SaveZip(projectPath, root);
        return new N3ProjExportResult(projectPath, lrcPaths, lineCount, fontCount, warnings, sized);
    }

    /// <summary>n3proj の ZIP を書く（エントリ "0" に BOM 付き UTF-8 の JSON）。</summary>
    public static void SaveZip(string projectPath, JsonObject root)
    {
        string json = root.ToJsonString();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(projectPath))!);
        using var fs = File.Create(projectPath);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        var entry = zip.CreateEntry(N3ProjFormat.ZipEntryName, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        writer.Write(json);
    }

    /// <summary>歌詞設定タブと、書き出した lrc の内容。</summary>
    internal sealed record TabSource(N3ProjExportTab Tab, string LyricsPath, string LrcText, DateTime LyricsLastModified);

    /// <summary>
    /// 書き出すプロジェクトのフォント設定名の並び（<see cref="BuildProjectJson"/> が作る LyricsFonts と同じ順）。
    /// ベースのフォント設定の順に、ベースに無い名前を後ろへ足す（合わせない設定ならベースのまま）。どちらも無ければ既定のフォント設定 1 件。
    /// 行のフォントを決める <see cref="N3FontResolver"/> にはこの並びを渡す（書き出す前に、行ごとに当たるフォント設定を書き出しと同じに出すため）。
    /// </summary>
    public static List<string> ExportFontNames(IEnumerable<string> baseNames, IEnumerable<N3FontSet> fontSets, bool mergeFontSets, string defaultName = "標準")
    {
        var names = baseNames.ToList();
        if (mergeFontSets)
        {
            var known = new HashSet<string>(names, StringComparer.Ordinal);
            foreach (var f in fontSets)
            {
                if (string.IsNullOrWhiteSpace(f.Name) || !known.Add(f.Name)) continue;
                names.Add(f.Name);
            }
        }
        if (names.Count == 0) names.Add(defaultName);
        return names;
    }

    /// <summary>プロジェクト全体の JSON を組み立てる（ファイルは書かない）。</summary>
    /// <param name="sizedFontSets">ページの文字の大きさの増減のために足した（置き直した）フォント設定の名前を入れる（null なら入れない）。</param>
    internal static JsonObject BuildProjectJson(
        string projectPath,
        IReadOnlyList<TabSource> sources,
        N3ProjExportOptions options,
        JsonObject? baseRoot,
        List<string> warnings,
        out int lineCount,
        out int fontCount,
        List<string>? sizedFontSets = null)
    {
        string ver = string.IsNullOrWhiteSpace(options.AppVersion) ? DefaultAppVersion : options.AppVersion;
        string projectDir = Path.GetDirectoryName(Path.GetFullPath(projectPath)) ?? "";
        var root = baseRoot ?? NewRoot(ver);

        // ---- 背景素材 ----
        if (root["SourceInfo"] is not JsonObject source)
        {
            source = NewSourceInfo(options.ScreenWidth, options.ScreenHeight, ver);
            root["SourceInfo"] = source;
        }
        int height = source["BackgroundHeight"]?.GetValue<int>() ?? options.ScreenHeight;
        if (height <= 0) height = 1080;
        ApplyMedia(source, options.MediaPath, projectDir, ver, warnings);

        // ---- フォント設定 ----
        if (root["LyricsFonts"] is not JsonArray fonts)
        {
            fonts = new JsonArray();
            root["LyricsFonts"] = fonts;
        }
        if (options.MergeFontSets)
        {
            foreach (var f in options.FontSets) MergeFontSet(fonts, f, height, ver);
        }
        if (fonts.Count == 0)
        {
            fonts.Add(NewFontSet(options.DefaultFont ?? new N3FontSet { Name = "標準" }, height, ver));
        }
        RenumberSettings(fonts);
        fontCount = fonts.Count;
        var fontNames = fonts.Select((n, i) => (Name: n?["SettingsName"]?.GetValue<string>() ?? "", Index: i)).ToList();

        // ---- レイアウト設定 ----
        if (root["LyricsLayouts"] is not JsonArray layouts || layouts.Count == 0)
        {
            layouts = NewDefaultLayouts(height, ver);
            root["LyricsLayouts"] = layouts;
        }
        if (options.MergeLayouts)
        {
            foreach (var l in options.Layouts) MergeLayout(layouts, l, height, ver);
        }
        RenumberSettings(layouts);
        var layoutInfos = layouts.Select((n, i) => new N3ProjLayoutInfo(
            n?["SettingsName"]?.GetValue<string>() ?? "",
            i,
            n?["HorizontalAlignments"] is JsonArray ha ? Math.Max(1, ha.Count) : 1)).ToList();

        // ---- タイトル ----
        if (root["TitleInfos"] is not JsonArray titles || titles.Count == 0)
        {
            root["TitleInfos"] = NewDefaultTitles(layoutInfos, ver);
        }

        // ---- 歌詞設定 ----
        var infos = new JsonArray();
        lineCount = 0;
        // 全タブで 1 つを使い、タブごとにタブの最初のフォントから決め直す（ニコカラメーカー3 はタブをまたいで引き継がない。実データで確認）
        var fontResolver = new N3FontResolver(fontNames.Select(f => f.Name).ToList(), options.DefaultFontSetName, options.ContinueFontAcrossLines);
        // 行ごとの指定が無い歌詞行の字幕アクション（ベースの歌詞行を書き換える前に決める）
        var defaultAction = ResolveDefaultAction(baseRoot, options);
        // ページの文字の大きさの増減: 大きさだけを変えたフォント設定を、使うものだけ後ろへ足す（フォントを決める並びには入れない）
        var sizeVariants = new FontSizeVariants(fonts, height, ver);
        for (int t = 0; t < sources.Count; t++)
        {
            var src = sources[t];
            var show = TabShowSettings(src.Tab, options);
            fontResolver.StartDocument(src.Tab.StartFontSetName);
            var layoutResolver = new LayoutResolver(layoutInfos, src.Tab.LayoutName, options.LayoutSelectableBegin, options.LayoutSelectableEnd, warnings, src.Tab.Name);
            var lines = BuildLineInfos(src.Tab.Document, show, options.EmojiEntries, fontResolver, layoutResolver, defaultAction, ver, out int count, sizeVariants, height);
            lineCount += count;
            if (UntimedLinesWarning(src.Tab) is string untimed) warnings.Add(untimed);
            infos.Add(BuildLyricsInfo(src, t, projectDir, lines, show, ver));
        }
        fontCount = fonts.Count;
        sizedFontSets?.AddRange(sizeVariants.Names);
        for (int t = sources.Count; t < 3; t++)
        {
            infos.Add(EmptyLyricsInfo(t, options.ShowTime, ver));
        }
        root["SourceLyricsInfos"] = infos;

        // ---- プロジェクト自体 ----
        string name = !string.IsNullOrWhiteSpace(options.ProjectName)
            ? options.ProjectName.Trim()
            : Path.GetFileNameWithoutExtension(projectPath);
        root["SettingsName"] = name;
        root["Index"] = 0;
        root["Synchronize"] = false;
        root["SynchronizedTime"] = NoTime;
        root["Guid"] = Guid.NewGuid().ToString();
        root["LastModified"] = DateTime.UtcNow;
        if (root["CreateAppVer"] is null) root["CreateAppVer"] = ver;
        root["ModifyAppVer"] = ver;
        if (!root.ContainsKey("DestPath")) root["DestPath"] = null;
        if (root["DestFormat"] is null) root["DestFormat"] = 1;
        if (root["Mp4SettingsIndex"] is null) root["Mp4SettingsIndex"] = 0;
        if (root["DoubleFrame"] is null) root["DoubleFrame"] = false;
        return root;
    }

    // ------------------------------------------------------------ 歌詞設定

    private static JsonObject BuildLyricsInfo(TabSource src, int index, string projectDir, JsonArray lines, N3ShowTimeSettings show, string ver)
    {
        string atTags = string.Join("\n",
            src.LrcText.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.StartsWith('@')));
        var o = new JsonObject
        {
            ["SourceLyricsPath"] = src.LyricsPath,
            ["SourceLyricsRelativePath"] = RelativePath(projectDir, src.LyricsPath),
            ["SourceLyricsLastModified"] = src.LyricsLastModified,
            ["LastSelectedAddOns"] = AddOns(show),
            ["AtTagsForSave"] = atTags,
            ["LineInfos"] = lines,
        };
        AddSettingsName(o, src.Tab.Name, index);
        AddIdentity(o, ver, DateTime.UtcNow, ver);
        return o;
    }

    private static JsonObject EmptyLyricsInfo(int index, N3ShowTimeSettings show, string ver)
    {
        var o = new JsonObject
        {
            ["SourceLyricsPath"] = null,
            ["SourceLyricsRelativePath"] = "",
            ["SourceLyricsLastModified"] = NoTime,
            ["LastSelectedAddOns"] = AddOns(show),
            ["AtTagsForSave"] = "",
            ["LineInfos"] = new JsonArray(),
        };
        AddSettingsName(o, index == 0 ? "メイン" : $"コーラス{index}", index);
        AddIdentity(o, ver, NoTime, ver);
        return o;
    }

    private static JsonObject AddOns(N3ShowTimeSettings show) => new()
    {
        ["LineBreakerId"] = show.PageMode == PageSplitMode.FixedLineCount ? "SHINTA.SeqLinesBreaker" : "SHINTA.EmptyLineBreaker",
        ["FontSelectorId"] = "SHINTA.PartFontSelector",
        ["LayoutSelectorId"] = "SHINTA.LinesLayoutSelector",
        ["ShowTimeAdjusterId"] = show.TopLong ? "SHINTA.TopLongAdjuster" : "SHINTA.TopShortAdjuster",
        ["SubtitleActionSelectorId"] = "SHINTA.UnificationSubtitleActionSelector",
    };

    /// <summary>
    /// 歌詞行（LineInfos）を生成する。空行の直前にページ区切り／段落区切りの合成行を挿入し、
    /// 各歌詞行に文字の時刻・フォント・レイアウト・表示時刻・字幕アクション（行の指定 <see cref="LyricsLine.SubtitleAction"/>、無ければ
    /// <paramref name="defaultAction"/>。どちらも <see cref="N3SubtitleActionCatalog.Normalize"/> で新しい書式にそろえて書く）を付ける。
    /// 絵文字の先行を譲る規則（<see cref="N3ShowTimeSettings.EmojiLeadYield"/>）がオンなら、文字の時刻・Raw・区切りの種類は
    /// 絵文字の開始を表示開始へ寄せた歌詞から、表示時刻は元の歌詞で計算した値から作る（<see cref="N3EmojiLead.PrepareTab"/>。lrc の書き出しと同じ）。
    /// </summary>
    /// <param name="sizeVariants">ページの文字の大きさの増減に使う、大きさを変えたフォント設定（null なら増減しない）。</param>
    /// <param name="screenHeight">書き出すプロジェクトの画面の高さ（字幕アクションの大きさ（px）の項目をこの高さの値にする。0 ならそのまま）。</param>
    internal static JsonArray BuildLineInfos(
        LyricsDocument source,
        N3ShowTimeSettings show,
        IReadOnlyList<EmojiEntry> emoji,
        N3FontResolver fonts,
        LayoutResolver layouts,
        N3SubtitleAction defaultAction,
        string ver,
        out int lyricCount,
        FontSizeVariants? sizeVariants = null,
        int screenHeight = 0)
    {
        var arr = new JsonArray();
        var (plans, doc) = N3EmojiLead.PrepareTab(source, show);
        var pages = doc.GetPages(show.PageMode, show.FixedLineCount);
        var sizeDeltas = sizeVariants is null ? new Dictionary<int, int>() : N3PageFontSize.LineDeltas(doc, show.PageMode, show.FixedLineCount);
        var layoutOfLine = new Dictionary<int, int>();
        foreach (var page in pages)
        {
            // ページの中で最初に手動指定のある行のレイアウト（無い名前なら行数から選ぶ。レイアウト設定ビューのページの一覧と同じ決め方）
            int layout = N3PageChoices.ChooseLayout(doc, page, layouts).LayoutIndex;
            foreach (int i in page) layoutOfLine[i] = layout;
        }
        var matcher = new EmojiMatcher(emoji.Select(e => e.ReplaceChar));
        var normalizedDefault = N3SubtitleActionCatalog.Normalize(defaultAction, ver, screenHeight);
        var normalized = new Dictionary<N3SubtitleAction, N3SubtitleAction>(ReferenceEqualityComparer.Instance);

        int pendingBlank = 0;
        bool started = false;
        int? prevLastMs = null;
        int lyricsSincePage = 0;
        lyricCount = 0;

        for (int i = 0; i < doc.Lines.Count; i++)
        {
            var line = doc.Lines[i];
            if (line.IsEmpty)
            {
                pendingBlank++;
                continue;
            }

            bool breakHere = started && (show.PageMode == PageSplitMode.FixedLineCount
                ? lyricsSincePage >= show.FixedLineCount
                : pendingBlank > 0);
            if (breakHere)
            {
                int kind = 2; // ページ区切り
                if (prevLastMs is int pl && N3ShowTimePlanner.SingStartMs(line) is int nf && show.IsParagraphGap(pl, nf))
                {
                    kind = 3; // 段落区切り（間奏など）
                }
                arr.Add(LineInfo(kind, new JsonArray(), -1, -1, "", NoActionSettings(ver), -1, "", ver));
                lyricsSincePage = 0;
            }
            for (int b = 0; b < pendingBlank; b++)
            {
                arr.Add(LineInfo(0, new JsonArray(), -1, -1, "", NoActionSettings(ver), -1, "", ver));
            }
            pendingBlank = 0;
            started = true;
            lyricsSincePage++;

            var tokens = Tokenize(line, matcher);
            var fontByUnit = fonts.Resolve(line);
            if (sizeVariants is not null && sizeDeltas.TryGetValue(i, out int delta))
            {
                for (int u = 0; u < fontByUnit.Length; u++) fontByUnit[u] = sizeVariants.Get(fontByUnit[u], delta);
            }
            var chars = BuildCharInfos(tokens, fontByUnit, line.EndTimeCs ?? (IsUntimed(line) ? UntimedLineCs(doc, i) : null));
            if (chars.Count == 0)
            {
                // タグだけの行: 文字の無い歌詞行はニコカラメーカー3 が読み込めない（UntimedLineCs と同じ例外になる）ので、空白 1 文字にする
                var blank = new Token(" ", false, line.GetFirstTimeCs() ?? UntimedLineCs(doc, i), 0);
                chars = BuildCharInfos(new List<Token> { blank }, fontByUnit, line.GetLastTimeCs() ?? blank.TagCs);
            }
            plans.TryGetValue(i, out var plan);
            var action = normalizedDefault;
            if (line.SubtitleAction is { Id.Length: > 0 } own)
            {
                // 行の指定（同じオブジェクトは 1 回だけそろえる）
                if (!normalized.TryGetValue(own, out var ownNormalized))
                {
                    ownNormalized = N3SubtitleActionCatalog.Normalize(own, ver, screenHeight);
                    normalized[own] = ownNormalized;
                }
                action = ownNormalized;
            }
            arr.Add(LineInfo(
                1,
                chars,
                plan?.BeginMs ?? -1,
                plan?.EndMs ?? -1,
                action.Id,
                (JsonObject)action.Settings.DeepClone(),
                layoutOfLine.GetValueOrDefault(i, -1),
                LrcFormat.WriteLyricLine(line),
                ver));
            lyricCount++;
            if (N3ShowTimePlanner.SingEndMs(line) is int last) prevLastMs = last;
        }
        // 末尾の空行（区切りは入らない）。lrc は最終行も改行で終わるため、ニコカラメーカーは
        // 最後の改行の後ろを空行 1 つとして数える（実プロジェクトとの照合で確認済み）。
        for (int b = 0; b < pendingBlank + 1; b++)
        {
            arr.Add(LineInfo(0, new JsonArray(), -1, -1, "", NoActionSettings(ver), -1, "", ver));
        }
        return arr;
    }

    /// <summary>タイムタグが 1 つも無い歌詞行か。</summary>
    private static bool IsUntimed(LyricsLine line) => !line.IsEmpty && line.GetLastTimeCs() is null;

    /// <summary>
    /// タイムタグの無い行の文字に付ける時刻（10ms 単位）: 次の時刻のある行の最初のタグ、無ければ前の時刻のある行の最後のタグ、どちらも無ければ 0。
    /// ニコカラメーカー3 は読み込むときに時刻の無い所（-1）を前後から補うが、補えない行が 1 つでもあると例外で止まり、
    /// その曲のすべての行でルビの適用と文字の時刻の補完が抜ける（Ver 13.90 の動作ログの LoadAtTagsAsync の例外で確認）。
    /// 行末のタグの無い前の行の終わりはこの時刻で補われるので、タグの無い行が無いときと同じになるように選ぶ。
    /// </summary>
    private static int UntimedLineCs(LyricsDocument doc, int index)
    {
        for (int i = index + 1; i < doc.Lines.Count; i++)
        {
            if (doc.Lines[i].GetFirstTimeCs() is int next) return next;
        }
        for (int i = index - 1; i >= 0; i--)
        {
            if (doc.Lines[i].GetLastTimeCs() is int prev) return prev;
        }
        return 0;
    }

    /// <summary>
    /// タイムタグが 1 つも無い行の警告（無ければ null）。表示時刻を決められず字幕に出ない行だけを数える（表示時刻を行に持たせた行は出る）。
    /// </summary>
    private static string? UntimedLinesWarning(N3ProjExportTab tab)
    {
        const int maxListed = 3;
        var lines = tab.Document.Lines
            .Select((line, i) => (Line: line, Number: i + 1))
            .Where(x => IsUntimed(x.Line) && x.Line.ShowBeginCs is null && x.Line.ShowEndCs is null)
            .ToList();
        if (lines.Count == 0) return null;
        string listed = string.Join("・", lines.Take(maxListed).Select(x => $"{x.Number}行目「{x.Line.GetDisplayText()}」"));
        if (lines.Count > maxListed) listed += $"・ほか {lines.Count - maxListed} 行";
        return $"タブ「{tab.Name}」にタイムタグの無い行があります（{listed}）。この行はニコカラメーカー3 の字幕に出ません";
    }

    /// <summary>歌詞行を構成する単位（1 文字、またはインライングラフィックスの置き換え文字列全体）。</summary>
    internal readonly record struct Token(string Text, bool IsEmoji, int? TagCs, int UnitIndex);

    /// <summary>行の CharUnit 列をトークンに分解する（絵文字は 1 トークン、スペーサーはタグだけの空トークン）。</summary>
    internal static List<Token> Tokenize(LyricsLine line, EmojiMatcher emoji)
    {
        var tokens = new List<Token>();
        var occurrences = emoji.IsEmpty ? new List<EmojiMatcher.Occurrence>() : emoji.FindOccurrences(line.Chars);
        int o = 0;
        int i = 0;
        while (i < line.Chars.Count)
        {
            if (o < occurrences.Count && occurrences[o].Start == i)
            {
                var occ = occurrences[o];
                int? tag = null;
                for (int k = occ.Start; k < occ.EndExclusive; k++)
                {
                    if (line.Chars[k].TimeCs is int t) { tag = t; break; }
                }
                tokens.Add(new Token(occ.Value, true, tag, i));
                i = occ.EndExclusive;
                o++;
                continue;
            }
            var c = line.Chars[i];
            tokens.Add(new Token(c.IsSpacer ? "" : c.Text, false, c.TimeCs, i));
            i++;
        }
        return tokens;
    }

    /// <summary>
    /// トークン列を LyricsCharInfos に変換する。同じタグ区間の文字グループは
    /// 先頭 (開始, -1)・中間 (-1, -1)・末尾 (-1, 終了)、1 文字なら (開始, 終了) とする（ニコカラメーカーと同じ）。
    /// 行頭のタグの無いグループは開始・終了とも最初のタグの時刻（行末のタグしか無い行も同じ）、行末のタグの無いグループは終了なし (-1)。
    /// </summary>
    internal static JsonArray BuildCharInfos(List<Token> tokens, int[] fontByUnit, int? lineEndCs)
    {
        var arr = new JsonArray();
        var group = new List<Token>();
        int begin = -1;

        void Flush(int end)
        {
            var real = group.Where(t => t.Text.Length > 0).ToList();
            for (int k = 0; k < real.Count; k++)
            {
                var t = real[k];
                int b = k == 0 ? begin : -1;
                int e = k == real.Count - 1 ? end : -1;
                arr.Add(new JsonObject
                {
                    ["Kind"] = t.IsEmoji ? 1 : 0,
                    ["Char"] = t.Text,
                    ["BeginTime"] = b,
                    ["EndTime"] = e,
                    ["FontIndex"] = t.UnitIndex < fontByUnit.Length ? fontByUnit[t.UnitIndex] : 0,
                    ["IsRuby"] = false,
                });
            }
            group.Clear();
        }

        foreach (var t in tokens)
        {
            if (t.TagCs is int tag)
            {
                // 行頭のタグの無い文字（行頭の絵文字など）は、最初のタグの時刻に始まり同じ時刻に終わる
                // （ニコカラメーカーと同じ。実プロジェクトで確認）
                if (begin < 0) begin = tag * 10;
                Flush(tag * 10);
                begin = tag * 10;
            }
            group.Add(t);
        }
        if (begin < 0 && lineEndCs is int only) begin = only * 10;
        Flush(lineEndCs is int le ? le * 10 : -1);
        return arr;
    }

    private static JsonObject LineInfo(int kind, JsonArray chars, int showBegin, int showEnd, string actionId, JsonObject actionSettings, int layoutIndex, string raw, string ver) => new()
    {
        ["Kind"] = kind,
        ["LyricsCharInfos"] = chars,
        ["ShowBeginTime"] = showBegin,
        ["ShowEndTime"] = showEnd,
        ["SubtitleActionId"] = actionId,
        ["SubtitleActionSettings"] = actionSettings,
        ["LayoutIndex"] = layoutIndex,
        ["Raw"] = raw,
        ["Guid"] = Guid.NewGuid().ToString(),
        ["LastModified"] = NoTime,
        ["CreateAppVer"] = ver,
        ["ModifyAppVer"] = "",
    };

    private static JsonObject NoActionSettings(string ver) => new()
    {
        ["$type"] = "AddOnSettingsModel",
        ["CreateAppVer"] = ver,
        ["ModifyAppVer"] = "",
    };

    /// <summary>
    /// 行ごとの指定が無い歌詞行に書く字幕アクション（書き出し・画面の表示とも、この関数で決める）。
    /// 曲の既定（<see cref="N3ProjExportOptions.DefaultSubtitleAction"/>）があればそれ。無ければ自動で、①ベースの n3proj の歌詞行でいちばん多い
    /// アクション（同数なら最初に出たもの）②ニコカラメーカー3 の「すべて同じ字幕アクションにする」の Id（<see cref="N3ProjExportOptions.DefaultSubtitleActionIdFromNkm3"/>）
    /// ③文字単位フェード の順。②③の値はニコカラメーカー3 の AddOns\&lt;Id&gt;.json（<see cref="N3ProjExportOptions.AddOnSettings"/>）があればその値、無ければ既定値。
    /// 返すのは写し（書式はそろえていない。書き出しでは <see cref="N3SubtitleActionCatalog.Normalize"/> を通す）。
    /// </summary>
    public static N3SubtitleAction ResolveDefaultAction(JsonObject? baseRoot, N3ProjExportOptions options) =>
        ResolveDefaultAction(baseRoot, options, out _);

    /// <inheritdoc cref="ResolveDefaultAction(JsonObject, N3ProjExportOptions)"/>
    /// <param name="source">決めた出どころ（画面の「自動: ベースのまま」などの表示用）。</param>
    public static N3SubtitleAction ResolveDefaultAction(JsonObject? baseRoot, N3ProjExportOptions options, out N3SubtitleActionSource source) =>
        ResolveDefaultAction(
            options.DefaultSubtitleAction,
            options.DefaultSubtitleAction is null ? N3ProjFormat.MostCommonSubtitleAction(baseRoot) : null,
            options.DefaultSubtitleActionIdFromNkm3,
            options.AddOnSettings,
            out source);

    /// <summary>
    /// <see cref="ResolveDefaultAction(JsonObject, N3ProjExportOptions)"/> の決め方の本体（ベースを読み込み済みのとき用。
    /// <paramref name="baseAction"/> は <see cref="N3ProjSettings.DefaultSubtitleAction"/> など、ベースの歌詞行でいちばん多いアクション）。
    /// </summary>
    public static N3SubtitleAction ResolveDefaultAction(
        N3SubtitleAction? songAction,
        N3SubtitleAction? baseAction,
        string? nkm3ActionId,
        IReadOnlyDictionary<string, JsonObject>? addOnSettings,
        out N3SubtitleActionSource source)
    {
        if (songAction is { Id.Length: > 0 })
        {
            source = N3SubtitleActionSource.Song;
            return songAction.Clone();
        }
        if (baseAction is { Id.Length: > 0 })
        {
            source = N3SubtitleActionSource.Base;
            return baseAction.Clone();
        }
        // ニコカラメーカー3 の Id が知らないもの（設定項目の分からないアクション）なら、書き出しで読めなくならないよう文字単位フェードにする
        string id;
        if (N3SubtitleActionCatalog.IsKnown(nkm3ActionId))
        {
            id = nkm3ActionId!;
            source = N3SubtitleActionSource.Nkm3;
        }
        else
        {
            id = N3SubtitleActionCatalog.StandardId;
            source = N3SubtitleActionSource.Standard;
        }
        return N3SubtitleActionCatalog.CreateDefault(id, addOnSettings?.GetValueOrDefault(id));
    }

    /// <summary>
    /// タブの表示時刻の設定（タブの設定か全体の設定の写しに、タブの「上段を長めに」を当てたもの）。
    /// lrc の書き出し（<see cref="Write"/>）と n3proj の行（<see cref="BuildProjectJson"/>）で同じものを使う。
    /// </summary>
    private static N3ShowTimeSettings TabShowSettings(N3ProjExportTab tab, N3ProjExportOptions options)
    {
        var source = tab.ShowTime ?? options.ShowTime;
        var show = CloneShowSettings(source);
        show.TopLong = tab.TopLong ?? source.TopLong;
        return show;
    }

    /// <summary>表示時刻の設定の写し（項目を足したらここにも足す。足し忘れはテストで分かる）。</summary>
    internal static N3ShowTimeSettings CloneShowSettings(N3ShowTimeSettings s) => new()
    {
        PageMode = s.PageMode,
        FixedLineCount = s.FixedLineCount,
        LeadMs = s.LeadMs,
        TailMs = s.TailMs,
        IntervalMs = s.IntervalMs,
        ProtectMs = s.ProtectMs,
        OverlapMs = s.OverlapMs,
        TopLong = s.TopLong,
        AlignFromTop = s.AlignFromTop,
        SingleLinePromoteGapMs = s.SingleLinePromoteGapMs,
        EmojiLeadYield = s.EmojiLeadYield,
        LeadMatcher = s.LeadMatcher,
        LineAreas = s.LineAreas,
        SingleLineAreas = s.SingleLineAreas,
    };

    // ------------------------------------------------------------ レイアウト選択（行数）

    /// <summary>ニコカラメーカーの「行数に応じてレイアウトを設定」相当（固定名の指定も可）。字幕のプレビューも同じ選び方を使う。</summary>
    public sealed class LayoutResolver
    {
        private readonly List<N3ProjLayoutInfo> _layouts;
        private readonly int? _fixed;
        private readonly int _rangeBegin;
        private readonly int _rangeEnd;
        private readonly Dictionary<int, int> _cache = new();

        public LayoutResolver(List<N3ProjLayoutInfo> layouts, string? fixedName, string? selectableBegin, string? selectableEnd, List<string> warnings, string tabName)
        {
            _layouts = layouts;
            if (!string.IsNullOrEmpty(fixedName))
            {
                var f = layouts.FirstOrDefault(l => l.Name == fixedName);
                if (f is null)
                {
                    warnings.Add($"タブ「{tabName}」のレイアウト「{fixedName}」がベースに無いため、行数から自動選択しました");
                }
                else
                {
                    _fixed = f.Index;
                }
            }
            _rangeBegin = 0;
            _rangeEnd = layouts.Count - 1;
            if (selectableBegin is not null && layouts.FirstOrDefault(l => l.Name == selectableBegin) is { } b) _rangeBegin = b.Index;
            if (selectableEnd is not null && layouts.FirstOrDefault(l => l.Name == selectableEnd) is { } e) _rangeEnd = e.Index;
            if (_rangeEnd < _rangeBegin)
            {
                _rangeBegin = 0;
                _rangeEnd = layouts.Count - 1;
            }
        }

        /// <summary>名前のレイアウト設定の番号（無ければ null）。</summary>
        public int? FindIndex(string name) => _layouts.FirstOrDefault(l => l.Name == name)?.Index;

        /// <summary>タブに固定したレイアウトを使うか（固定の名前が並びにあるとき。<see cref="Resolve"/> は行数によらずそれを返す）。</summary>
        public bool IsFixed => _fixed is not null;

        /// <summary>
        /// ページの行数に応じたレイアウトの番号。ニコカラメーカー3 の「行数に応じてレイアウトを設定」と同じく、適用対象の範囲（環境設定）の中から、
        /// ページの行数と同じ行数のものを選ぶ。範囲の中に無ければ、範囲の中で行数が多いもののうち最も少ないもの、それも無ければ範囲の中で最も行数の多いもの
        /// （範囲の外のレイアウトは選ばない。範囲の外の 1 行のレイアウトがあっても、1 行のページは範囲の中の 2 行のレイアウトになる）。
        /// </summary>
        public int Resolve(int lineCount)
        {
            if (_fixed is int f) return f;
            if (_layouts.Count == 0) return 0;
            if (_cache.TryGetValue(lineCount, out int cached)) return cached;

            var inRange = _layouts.Where(l => l.Index >= _rangeBegin && l.Index <= _rangeEnd).ToList();
            var candidates = inRange.Count > 0 ? inRange : _layouts;
            var pick = candidates.FirstOrDefault(l => l.LineCount == lineCount)
                ?? candidates.Where(l => l.LineCount > lineCount).OrderBy(l => l.LineCount).FirstOrDefault()
                ?? candidates.OrderByDescending(l => l.LineCount).First();
            _cache[lineCount] = pick.Index;
            return pick.Index;
        }
    }

    // ------------------------------------------------------------ 背景素材

    /// <summary>ニコカラメーカー3 のヘルプにある、背景の動画の形式（WebM は VP9 ビデオ拡張機能を入れれば使える、とヘルプにある）。</summary>
    private static readonly string[] MovieExts = { ".mp4", ".avi", ".wmv", ".webm" };

    /// <summary>ニコカラメーカー3 のヘルプにある、音声の形式。</summary>
    private static readonly string[] SoundExts = { ".m4a", ".mp3", ".wav", ".wma" };

    /// <summary>音声として扱う拡張子（ニコカラメーカー3 のヘルプに無いものも含む。これ以外は動画として扱う）。</summary>
    private static readonly string[] AnySoundExts = { ".m4a", ".mp3", ".wav", ".wma", ".aac", ".flac", ".ogg", ".oga", ".opus" };

    private static JsonObject NewSourceInfo(int width, int height, string ver)
    {
        var o = new JsonObject
        {
            ["SourceKind"] = 0,
            ["MoviePath"] = null,
            ["MovieRelativePath"] = "",
            ["MoviePlusSound"] = false,
            ["BackgroundColor"] = ColorBind("000000", ver),
            ["BackgroundWidth"] = width > 0 ? width : 1920,
            ["BackgroundHeight"] = height > 0 ? height : 1080,
            ["ImagePath"] = null,
            ["ImageRelativePath"] = "",
            ["Fps"] = 30,
            ["SoundTrackList"] = new JsonArray(),
            ["SoundPath"] = null,
        };
        AddIdentity(o, ver, NoTime, "");
        return o;
    }

    /// <summary>
    /// 背景素材にメディア再生パネルのファイルを入れる（未設定ならベースのまま）。
    /// 動画なら背景の動画にする。ベースが別の動画なら、ベースの音声（動画＋別の音声・音声トラック）は別の曲のものなので外す。
    /// 音声なら背景色＋音声トラックにし、ベースの動画は外す（ベースがすでにその音声を使っていれば、ベースのまま）。
    /// ニコカラメーカー3 のヘルプに無い形式でも入れ、<paramref name="warnings"/> で知らせる（ベースの別の曲の動画が残るよりよいため）。
    /// </summary>
    private static void ApplyMedia(JsonObject source, string? mediaPath, string projectDir, string ver, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(mediaPath)) return;
        string ext = Path.GetExtension(mediaPath).ToLowerInvariant();
        string file = Path.GetFileName(mediaPath);
        if (!AnySoundExts.Contains(ext))
        {
            bool sameMovie = SameMediaPath(source["MoviePath"], mediaPath, projectDir);
            source["SourceKind"] = 0;
            source["MoviePath"] = mediaPath;
            source["MovieRelativePath"] = RelativePath(projectDir, mediaPath);
            if (!sameMovie) ClearSound(source);
            if (!MovieExts.Contains(ext))
            {
                warnings.Add($"背景の動画「{file}」は、ニコカラメーカー3 のヘルプにある形式（MP4・AVI・WMV）ではありません。ニコカラメーカー3 で開けないときは MP4 に変換してください");
            }
            return;
        }

        if (!SoundExts.Contains(ext))
        {
            warnings.Add($"音声「{file}」は、ニコカラメーカー3 のヘルプにある形式（M4A・MP3・WAVE・WMA）ではありません。ニコカラメーカー3 で開けないときは M4A などに変換してください");
        }
        bool sameSound = SameMediaPath(source["SoundPath"], mediaPath, projectDir)
            || (source["SoundTrackList"] is JsonArray list && list.Any(t => SameMediaPath(t?["Path"], mediaPath, projectDir)));
        bool hasMovie = source["MoviePath"] is JsonValue mv && mv.TryGetValue(out string? movie) && !string.IsNullOrEmpty(movie);
        bool plusSound = source["MoviePlusSound"] is JsonValue ps && ps.TryGetValue(out bool plus) && plus;
        if (sameSound && hasMovie && !plusSound)
        {
            sameSound = false; // 音声は残っているが使っていない（動画の音声で鳴らしている）ベース
        }
        if (sameSound) return;

        source["SourceKind"] = 3; // 背景色
        source["MoviePath"] = null;
        source["MovieRelativePath"] = "";
        ClearSound(source);
        var track = new JsonObject
        {
            ["Path"] = mediaPath,
            ["RelativePath"] = RelativePath(projectDir, mediaPath),
            ["AudioStreamIndex"] = 0,
            ["Name"] = null,
        };
        AddIdentity(track, ver, NoTime, "");
        source["SoundTrackList"] = new JsonArray(track);
    }

    /// <summary>背景素材の音声（動画＋別の音声・音声トラック・古い形式の音声のパス）を外す。</summary>
    private static void ClearSound(JsonObject source)
    {
        source["MoviePlusSound"] = false;
        source["SoundTrackList"] = new JsonArray();
        source["SoundPath"] = null;
        if (source.ContainsKey("SoundRelativePath")) source["SoundRelativePath"] = "";
    }

    /// <summary>背景素材のパス（相対パスならプロジェクトのフォルダから）が <paramref name="path"/> と同じファイルか。</summary>
    private static bool SameMediaPath(JsonNode? node, string path, string projectDir)
    {
        if (node is not JsonValue v || !v.TryGetValue(out string? s) || string.IsNullOrWhiteSpace(s)) return false;
        try
        {
            string a = Path.IsPathRooted(s) ? Path.GetFullPath(s) : Path.GetFullPath(Path.Combine(projectDir, s));
            return string.Equals(a, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return false;
        }
    }

    // ------------------------------------------------------------ フォント設定

    private static readonly string[] BrushNames =
    {
        "ワイプ後／文字色", "縁取り色", "縁取り 2 色", "飾り色",
        "ワイプ前／文字色", "縁取り色", "縁取り 2 色", "飾り色",
    };

    /// <summary>新規のフォント設定で単色の色が未指定の箇所に入れる色。</summary>
    private static readonly string[] DefaultBrushColors =
    {
        "FFFFFF", "000000", "FFFFFF", "000000",
        "4DA3FF", "FFFFFF", "000000", "000000",
    };

    /// <summary>文字種別フォント 6 種の設定名と継承元の名前（ニコカラメーカーが保存する値と同じ）。</summary>
    private static readonly (string Name, string Fallback)[] FaceNames =
    {
        ("歌詞／漢字", "デフォルトフォント"), ("かな", "歌詞／漢字"), ("英数", "歌詞／漢字"),
        ("ルビ／漢字", "歌詞／漢字"), ("かな", "ルビ／漢字"), ("英数", "ルビ／漢字"),
    };

    /// <summary>
    /// 同名のフォント設定があれば NicoKaraPrep 側の値で上書きし、無ければ追加する。
    /// 上書きは値が変わる項目だけ書き換え、下位の Guid などはベースの値を残す。
    /// 配色は未指定（<see cref="N3Brush.IsUnset"/>）の箇所を、歌詞／ルビのかな・英数は全項目が継承の行をベースのまま残す。
    /// 歌詞／漢字・ルビ／漢字は全項目を書く。ただし全項目を持たないフォント（<see cref="N3FontSet.HasFullDetail"/> が false）は、
    /// 従来の項目を必ず書き、それ以外の項目は継承ならベースのまま残す（<see cref="MergeFace"/>）。
    /// テンプレート連動は、ベースが連動中で NicoKaraPrep 側でも連動中（編集していない同じ Guid のフォント）のときだけ残す。
    /// </summary>
    private static void MergeFontSet(JsonArray fonts, N3FontSet f, int reference, string ver)
    {
        if (string.IsNullOrWhiteSpace(f.Name)) return;
        var existing = fonts.OfType<JsonObject>().FirstOrDefault(s => s["SettingsName"]?.GetValue<string>() == f.Name);
        if (existing is null)
        {
            fonts.Add(NewFontSet(f, reference, ver, fonts));
            return;
        }

        var d = f.Detail;
        if (existing["FontInfos"] is JsonArray fis)
        {
            for (int i = 0; i < N3FontDetail.FaceCount && i < fis.Count; i++)
            {
                if (fis[i] is not JsonObject face) continue;
                if (i != 0 && i != 3 && d.Faces[i].IsInherited) continue;
                if (MergeFace(face, d.Faces[i], FaceForExport(f, i), i, f.HasFullDetail, reference)) Touch(face, ver);
            }
        }
        if (existing["BrushInfos"] is JsonArray brushes)
        {
            for (int i = 0; i < N3FontDetail.BrushCount && i < brushes.Count; i++)
            {
                if (d.Brushes[i].IsUnset || brushes[i] is not JsonObject b) continue;
                if (MergeBrush(b, d.Brushes[i], DefaultBrushColors[i], ver)) Touch(b, ver);
            }
        }
        SetInt(existing, "DecorKind", d.DecorKind, 0);
        SetSize(existing, "DecorSize", d.DecorSizePx, reference, blankWhenZero: false);
        SetInt(existing, "BlurLevel", d.BlurLevel, 2);
        if (existing.ContainsKey("Synchronize"))
        {
            string baseGuid = N3FontJson.Str(existing["Guid"]) ?? "";
            existing["Synchronize"] = (N3FontJson.Bool(existing["Synchronize"]) ?? false)
                && f.NkmSynchronize
                && string.Equals(f.NkmGuid, baseGuid, StringComparison.OrdinalIgnoreCase);
        }
        Touch(existing, ver);
    }

    /// <summary>
    /// 文字種別フォント 1 行をマージする。変わった項目があれば true。
    /// かな・英数（呼び出し側で全項目が継承の行を飛ばしたもの）と、全項目を持つフォントの歌詞／漢字・ルビ／漢字は全項目を書く。
    /// 全項目を持たないフォント（旧版の設定・フォント設定ダイアログで作ったもの）の歌詞／漢字・ルビ／漢字は、
    /// 従来の N3FontSet が持っていた項目（歌詞: フォント名・フェイス・サイズ・縁・縁 2 の有無・縁 2 の幅、ルビ: サイズ・縁）を必ず書き、
    /// それ以外の項目（歌詞の横倍率、ルビのフォント名・フェイス・横倍率・縁 2 の有無・縁 2 の幅）は継承（空・0・null）ならベースのまま残す。
    /// そのようなフォントの継承は「値を持っていない」だけなので、ニコカラメーカー側で設定したルビのフォントなどを消さないため。
    /// </summary>
    /// <param name="raw">NicoKaraPrep 側の値（継承かどうかの判定に使う）。</param>
    /// <param name="src">書き出す値（<see cref="FaceForExport"/>。ルビ／漢字の 0 を歌詞の半分にしたもの）。</param>
    /// <param name="fullDetail">全項目を持つフォントか（<see cref="N3FontSet.HasFullDetail"/>）。</param>
    private static bool MergeFace(JsonObject face, N3FontFace raw, N3FontFace src, int index, bool fullDetail, int reference)
    {
        bool writeAll = fullDetail || index is not (0 or 3);
        bool lyric = index == 0;
        bool ShouldWrite(bool legacy, bool inherited) => writeAll || legacy || !inherited;

        bool changed = false;
        if (ShouldWrite(lyric, raw.FontName.Length == 0)) changed |= SetString(face, "FontName", src.FontName);
        if (ShouldWrite(lyric, raw.FaceName.Length == 0)) changed |= SetString(face, "FontFaceName", src.FaceName);
        changed |= SetSize(face, "CharSize", src.SizePx, reference, blankWhenZero: true);
        if (ShouldWrite(false, raw.XScale == 0)) changed |= SetInt(face, "XScale", src.XScale, 0);
        changed |= SetSize(face, "EdgeSize", src.EdgePx, reference, blankWhenZero: true);
        if (ShouldWrite(lyric, raw.UseEdge2 is null) && N3FontJson.Bool(face["UseEdge2"]) != src.UseEdge2)
        {
            face["UseEdge2"] = src.UseEdge2;
            changed = true;
        }
        if (ShouldWrite(lyric, raw.Edge2Px <= 0)) changed |= SetSize(face, "EdgeSize2", src.Edge2Px, reference, blankWhenZero: true);
        return changed;
    }

    /// <summary>
    /// 配色 1 箇所をマージする（塗りの種類・単色・マーカー・画像を丸ごと）。変わった項目があれば true。
    /// 未指定の項目（単色の色が空、マーカーが空、塗りの種類が画像でない箇所の画像のパスが空）はベースのまま残す。
    /// 単色の色が空で不透明度が 100% でなければ、ベースの色のまま不透明度だけを書く。
    /// ニコカラメーカーは塗りの種類を戻すと前のマーカー・画像を使うので、見えていないデータも消さない。
    /// </summary>
    /// <param name="defaultColor">ベースに単色が無いときに使う色（新規の既定色）。</param>
    private static bool MergeBrush(JsonObject b, N3Brush src, string defaultColor, string ver)
    {
        bool changed = SetInt(b, "SelectedBrushTypeIndex", src.Type, 0);

        // 単色の色が未指定ならベースの単色を残す（不透明度だけ指定されていれば、それだけ書く）
        string color = N3FontSet.NormalizeWeb16(src.Color);
        int alpha = Math.Clamp(src.AlphaPercent, 0, 100);
        if (color.Length == 0)
        {
            if (alpha != 100) changed |= SetSolidAlpha(b, alpha, defaultColor, ver);
        }
        else
        {
            if (b["SolidColor"] is not JsonObject sc)
            {
                b["SolidColor"] = ColorBind(color, ver, alpha);
                changed = true;
            }
            else if (N3FontJson.SolidColorOf(sc) != (color, alpha))
            {
                N3FontSet.TryParseWeb16(color, out byte r, out byte g, out byte bl);
                sc["DxColor"] = Color4(r / 255f, g / 255f, bl / 255f, alpha / 100f);
                sc["Web16"] = color;
                Touch(sc, ver);
                changed = true;
            }
        }

        // マーカーが空（未指定）ならベースのマーカーを残す（既定 3 点を書くのは新規だけ）
        if (src.Stops.Count > 0 && !SameStops(N3FontJson.ParseStops(b["GradientStops"]), src.Stops))
        {
            b["GradientStops"] = GradientStops(src.Stops);
            changed = true;
        }

        // 画像のパスが空で塗りの種類も画像でなければ、画像の設定（パス・拡大率）はベースのまま残す
        if (src.BitmapPath.Length > 0 || src.Type == N3Brush.TypeBitmap)
        {
            changed |= SetString(b, "BitmapPath", src.BitmapPath);
            changed |= SetInt(b, "BitmapScale", src.BitmapScale, 100);
        }
        return changed;
    }

    /// <summary>単色の不透明度だけを書く（色はベースのまま。ベースに単色が無ければ <paramref name="defaultColor"/>）。書いたら true。</summary>
    private static bool SetSolidAlpha(JsonObject b, int alpha, string defaultColor, string ver)
    {
        if (b["SolidColor"] is not JsonObject sc)
        {
            b["SolidColor"] = ColorBind(defaultColor, ver, alpha);
            return true;
        }
        var (baseColor, baseAlpha) = N3FontJson.SolidColorOf(sc);
        if (baseAlpha == alpha) return false;
        if (sc["DxColor"] is JsonObject dx)
        {
            dx["A"] = alpha / 100f;
        }
        else
        {
            N3FontSet.TryParseWeb16(baseColor.Length > 0 ? baseColor : defaultColor, out byte r, out byte g, out byte bl);
            sc["DxColor"] = Color4(r / 255f, g / 255f, bl / 255f, alpha / 100f);
        }
        Touch(sc, ver);
        return true;
    }

    /// <summary>フォント設定タブ 1 つ分を新規に作る（配色 8 件・フォントフェース 6 件）。</summary>
    /// <param name="fonts">書き出し先のフォント設定（Guid が重なるときは新しい Guid にするため。null なら確かめない）。</param>
    internal static JsonObject NewFontSet(N3FontSet f, int reference, string ver, JsonArray? fonts = null)
    {
        var d = f.Detail;
        var brushes = new JsonArray();
        for (int i = 0; i < N3FontDetail.BrushCount; i++)
        {
            var src = d.Brushes[i];
            string color = N3FontSet.NormalizeWeb16(src.Color);
            var b = new JsonObject
            {
                ["SelectedBrushTypeIndex"] = src.Type,
                ["SolidColor"] = ColorBind(color.Length > 0 ? color : DefaultBrushColors[i], ver, Math.Clamp(src.AlphaPercent, 0, 100)),
                ["GradientStops"] = GradientStops(StopsForExport(src)),
                ["BitmapPath"] = src.BitmapPath,
                ["BitmapScale"] = src.BitmapScale,
            };
            AddSettingsName(b, BrushNames[i], 0);
            AddIdentity(b, ver, NoTime, "");
            brushes.Add(b);
        }

        var fontInfos = new JsonArray();
        for (int i = 0; i < N3FontDetail.FaceCount; i++)
        {
            fontInfos.Add(FontInfo(FaceNames[i].Name, FaceForExport(f, i), FaceNames[i].Fallback, reference, ver));
        }

        var set = new JsonObject
        {
            ["BrushInfos"] = brushes,
            ["FontInfos"] = fontInfos,
            ["DecorKind"] = d.DecorKind,
            ["DecorSize"] = SizeAndRatio(d.DecorSizePx, reference),
            ["BlurLevel"] = d.BlurLevel,
        };
        AddSettingsName(set, f.Name, 0);
        AddIdentity(set, ver, DateTime.UtcNow, "");

        // 取り込んだフォントはニコカラメーカーの Guid を引き継ぐ（テンプレート連動は Guid で行われる）
        if (Guid.TryParse(f.NkmGuid, out var nkmGuid))
        {
            string guid = nkmGuid.ToString();
            bool used = fonts is not null && fonts.OfType<JsonObject>()
                .Any(o => string.Equals(N3FontJson.Str(o["Guid"]), guid, StringComparison.OrdinalIgnoreCase));
            if (!used)
            {
                set["Guid"] = guid;
                set["Synchronize"] = f.NkmSynchronize;
            }
        }
        return set;
    }

    /// <summary>
    /// 書き出す文字種別フォント 1 行。ルビ／漢字のサイズ・縁・縁 2 の 0 は歌詞／漢字（実効値）の半分にする（NicoKaraPrep の従来仕様）。
    /// それ以外の 0・空・null は継承のまま書く。ただし全項目を持たないフォントのマージでは、ルビ／漢字の縁 2 の 0 はベースのまま残す
    /// （<see cref="MergeFace"/>。従来どおり）。
    /// </summary>
    private static N3FontFace FaceForExport(N3FontSet f, int index)
    {
        var face = f.Detail.Faces[index].Clone();
        if (index == 3)
        {
            var lyric = N3FontLibrary.EffectiveFace(f, 0);
            if (face.SizePx <= 0) face.SizePx = lyric.SizePx / 2;
            if (face.EdgePx <= 0) face.EdgePx = lyric.EdgePx / 2;
            if (face.Edge2Px <= 0) face.Edge2Px = lyric.Edge2Px / 2;
        }
        return face;
    }

    private static JsonObject FontInfo(string name, N3FontFace face, string fallback, int reference, string ver)
    {
        var o = new JsonObject
        {
            ["FontName"] = face.FontName,
            ["FontFaceName"] = face.FaceName,
            ["CharSize"] = FaceSize(face.SizePx, reference),
            ["XScale"] = face.XScale,
            ["EdgeSize"] = FaceSize(face.EdgePx, reference),
            ["UseEdge2"] = face.UseEdge2,
            ["EdgeSize2"] = FaceSize(face.Edge2Px, reference),
            ["FallbackName"] = fallback,
        };
        AddSettingsName(o, name, 0);
        AddIdentity(o, ver, NoTime, "");
        return o;
    }

    /// <summary>文字種別フォントのサイズ（0 以下は継承を表す空のサイズ）。</summary>
    private static JsonObject FaceSize(double px, int reference) => px > 0 ? SizeAndRatio(px, reference) : BlankSize();

    /// <summary>書き出すマーカー（未指定ならニコカラメーカーの既定 3 点）。</summary>
    private static List<N3GradientStop> StopsForExport(N3Brush b) => b.Stops.Count > 0 ? b.Stops : N3Brush.DefaultStops();

    private static JsonArray GradientStops(IEnumerable<N3GradientStop> stops)
    {
        var arr = new JsonArray();
        foreach (var s in stops) arr.Add(GradientStop((float)s.Position, s.Color, s.AlphaPercent));
        return arr;
    }

    private static bool SameStops(List<N3GradientStop> a, List<N3GradientStop> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (Math.Abs(a[i].Position - b[i].Position) > 1e-6 ||
                a[i].Color != N3FontSet.NormalizeWeb16(b[i].Color) ||
                a[i].AlphaPercent != Math.Clamp(b[i].AlphaPercent, 0, 100))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>文字列の項目を書く（同じ値なら書かず、ベースに無い項目を空で足すこともしない）。書いたら true。</summary>
    private static bool SetString(JsonObject o, string key, string value)
    {
        string? current = N3FontJson.Str(o[key]);
        if (current == value || (current is null && !o.ContainsKey(key) && value.Length == 0)) return false;
        o[key] = value;
        return true;
    }

    /// <summary>整数の項目を書く（同じ値なら書かず、ベースに無い項目を既定値で足すこともしない）。書いたら true。</summary>
    private static bool SetInt(JsonObject o, string key, int value, int valueWhenMissing)
    {
        if (!o.ContainsKey(key) ? value == valueWhenMissing : N3FontJson.Int(o[key]) == value) return false;
        o[key] = value;
        return true;
    }

    /// <summary>SizeAndRatio の項目を書く（読み取ると同じ px になるなら書かない）。書いたら true。</summary>
    private static bool SetSize(JsonObject o, string key, double px, int reference, bool blankWhenZero)
    {
        px = Math.Max(0, px);
        if (Math.Abs(N3FontJson.SizePx(o[key], reference) - px) < 1e-6) return false;
        o[key] = blankWhenZero ? FaceSize(px, reference) : SizeAndRatio(px, reference);
        return true;
    }

    /// <summary>変更した項目の LastModified / ModifyAppVer を更新する。</summary>
    private static void Touch(JsonObject o, string ver)
    {
        o["ModifyAppVer"] = ver;
        o["LastModified"] = DateTime.UtcNow;
    }

    // ------------------------------------------------------------ レイアウト・タイトル

    /// <summary>
    /// 編集したレイアウト設定 1 件をベースのレイアウト設定（LyricsLayouts）へ合わせる。同じ名前があればその項目を書き換え（Guid などはそのまま）、
    /// 無ければ足す。行ごとの左右配置は、ある行の Guid を残して数と値を合わせる。
    /// </summary>
    private static void MergeLayout(JsonArray layouts, N3Layout l, int reference, string ver)
    {
        if (string.IsNullOrWhiteSpace(l.Name)) return;
        var existing = layouts.OfType<JsonObject>().FirstOrDefault(o => o["SettingsName"]?.GetValue<string>() == l.Name);
        if (existing is null)
        {
            var o = Layout(l.Name, l.VerticalAlignment, l.HorizontalAlignments.ToArray(), reference, ver);
            ApplyLayout(o, l, reference);
            layouts.Add(o);
            return;
        }
        if (ApplyLayout(existing, l, reference)) Touch(existing, ver);
        if (existing["HorizontalAlignments"] is not JsonArray aligns)
        {
            aligns = new JsonArray();
            existing["HorizontalAlignments"] = aligns;
        }
        bool changed = false;
        for (int i = 0; i < l.HorizontalAlignments.Count; i++)
        {
            int value = l.HorizontalAlignments[i];
            if (i < aligns.Count && aligns[i] is JsonObject a)
            {
                if (N3FontJson.Int(a["HorizontalLayoutAlignment"]) == value) continue;
                a["HorizontalLayoutAlignment"] = value;
                Touch(a, ver);
                changed = true;
            }
            else
            {
                var a2 = new JsonObject { ["HorizontalLayoutAlignment"] = value };
                AddIdentity(a2, ver, NoTime, "");
                aligns.Add(a2);
                changed = true;
            }
        }
        while (aligns.Count > l.HorizontalAlignments.Count)
        {
            aligns.RemoveAt(aligns.Count - 1);
            changed = true;
        }
        if (changed) Touch(existing, ver);
    }

    /// <summary>レイアウト設定の項目（行ごとの左右配置以外）を書く。変わった項目があれば true。</summary>
    private static bool ApplyLayout(JsonObject o, N3Layout l, int reference)
    {
        bool changed = SetInt(o, "SelectedVerticalAlignmentIndex", Math.Clamp(l.VerticalAlignment, 0, 2), 2);
        changed |= SetLayoutSize(o, "LineSpace", l.LineSpacePx, reference);
        changed |= SetInt(o, "SmartHorizon", Math.Clamp(l.SmartHorizon, 0, 2), 0);
        changed |= SetLayoutSize(o, "VerticalMargin", l.VerticalMarginPx, reference);
        changed |= SetLayoutSize(o, "HorizontalMargin", l.HorizontalMarginPx, reference);
        changed |= SetLayoutSize(o, "LyricsInterval", l.LyricsIntervalPx, reference);
        if (N3FontJson.Bool(o["AllowBiting"]) != l.AllowBiting)
        {
            o["AllowBiting"] = l.AllowBiting;
            changed = true;
        }
        changed |= SetLayoutSize(o, "RubyInterval", l.RubyIntervalPx, reference);
        changed |= SetInt(o, "RubyAlignment", Math.Clamp(l.RubyAlignment, 0, 2), 0);
        changed |= SetLayoutSize(o, "LyricsAndRubyInterval", l.LyricsAndRubyIntervalPx, reference);
        return changed;
    }

    /// <summary>レイアウト設定の大きさ（マイナスも可）を書く。変わったら true。</summary>
    private static bool SetLayoutSize(JsonObject o, string key, double px, int reference)
    {
        if (!double.IsFinite(px)) px = 0;
        if (o.ContainsKey(key) && Math.Abs(N3FontJson.SizePx(o[key], reference) - px) < 0.05) return false;
        o[key] = new JsonObject
        {
            ["Size"] = (int)Math.Round(px),
            ["Reference"] = reference,
            ["Ratio"] = reference > 0 ? px / reference : 0.0,
        };
        return true;
    }

    internal static JsonArray NewDefaultLayouts(int reference, string ver)
    {
        var arr = new JsonArray
        {
            Layout("下寄せ1行", 2, new[] { 1 }, reference, ver),
            Layout("下寄せ2行", 2, new[] { 0, 2 }, reference, ver),
            Layout("下寄せ3行", 2, new[] { 0, 1, 2 }, reference, ver),
            Layout("上寄せ2行", 0, new[] { 0, 2 }, reference, ver),
            Layout("コーラス", 0, new[] { 1 }, reference, ver),
            Layout("タイトル左上", 0, new[] { 0 }, reference, ver),
            Layout("タイトル中央", 1, new[] { 1 }, reference, ver),
        };
        return arr;
    }

    private static JsonObject Layout(string name, int vertical, int[] horizontals, int reference, string ver)
    {
        var aligns = new JsonArray();
        foreach (int h in horizontals)
        {
            var a = new JsonObject { ["HorizontalLayoutAlignment"] = h };
            AddIdentity(a, ver, NoTime, "");
            aligns.Add(a);
        }
        var o = new JsonObject
        {
            ["SelectedVerticalAlignmentIndex"] = vertical,
            ["LineSpace"] = SizeAndRatio(60, reference),
            ["SmartHorizon"] = 2,
            ["VerticalMargin"] = SizeAndRatio(50, reference),
            ["HorizontalMargin"] = SizeAndRatio(50, reference),
            ["HorizontalAlignments"] = aligns,
            ["LyricsInterval"] = SizeAndRatio(0, reference),
            ["AllowBiting"] = false,
            ["RubyInterval"] = SizeAndRatio(0, reference),
            ["RubyAlignment"] = 0,
            ["LyricsAndRubyInterval"] = SizeAndRatio(0, reference),
        };
        AddSettingsName(o, name, 0);
        AddIdentity(o, ver, NoTime, "");
        return o;
    }

    private static JsonArray NewDefaultTitles(List<N3ProjLayoutInfo> layouts, string ver)
    {
        int titleLayout = layouts.FirstOrDefault(l => l.Name.Contains("タイトル"))?.Index ?? 0;
        var arr = new JsonArray();
        for (int i = 0; i < 3; i++)
        {
            var show = new JsonObject
            {
                ["Kind"] = 0,
                ["HeadOffset"] = 0,
                ["HeadEnd"] = TimeMax,
                ["Interval"] = 10000,
                ["TailOffset"] = 0,
                ["BeginTime"] = 0,
                ["EndTime"] = TimeMax,
                ["CreateAppVer"] = ver,
                ["ModifyAppVer"] = "",
            };
            var t = new JsonObject
            {
                ["ShowTime"] = show,
                ["LayoutIndex"] = titleLayout,
                ["LineInfos"] = new JsonArray(),
            };
            AddSettingsName(t, $"タイトル{i + 1}", i);
            AddIdentity(t, ver, NoTime, "");
            arr.Add(t);
        }
        return arr;
    }

    // ------------------------------------------------------------ 共通部品

    private static JsonObject NewRoot(string ver) => new()
    {
        ["SourceInfo"] = null,
        ["SourceLyricsInfos"] = new JsonArray(),
        ["TitleInfos"] = new JsonArray(),
        ["LyricsFonts"] = new JsonArray(),
        ["LyricsLayouts"] = new JsonArray(),
        ["DestPath"] = null,
        ["DestFormat"] = 1,
        ["Mp4SettingsIndex"] = 0,
        ["DoubleFrame"] = false,
        ["SettingsName"] = "",
        ["Index"] = 0,
        ["Synchronize"] = false,
        ["SynchronizedTime"] = NoTime,
        ["Guid"] = Guid.NewGuid().ToString(),
        ["LastModified"] = DateTime.UtcNow,
        ["CreateAppVer"] = ver,
        ["ModifyAppVer"] = ver,
    };

    /// <summary>SettingsName / Index / Synchronize / SynchronizedTime（SettingsNameModel 相当）。</summary>
    private static void AddSettingsName(JsonObject o, string name, int index)
    {
        o["SettingsName"] = name;
        o["Index"] = index;
        o["Synchronize"] = false;
        o["SynchronizedTime"] = NoTime;
    }

    /// <summary>Guid / LastModified / CreateAppVer / ModifyAppVer（UndoNotificationObject 相当）。</summary>
    private static void AddIdentity(JsonObject o, string createVer, DateTime lastModified, string modifyVer)
    {
        o["Guid"] = Guid.NewGuid().ToString();
        o["LastModified"] = lastModified;
        o["CreateAppVer"] = createVer;
        o["ModifyAppVer"] = modifyVer;
    }

    private static void RenumberSettings(JsonArray arr)
    {
        for (int i = 0; i < arr.Count; i++)
        {
            if (arr[i] is JsonObject o) o["Index"] = i;
        }
    }

    /// <summary>SizeAndRatio（px 値と画面高さに対する比率）。</summary>
    internal static JsonObject SizeAndRatio(double px, int reference)
    {
        if (px < 0) px = 0;
        return new JsonObject
        {
            ["Size"] = (int)Math.Round(px),
            ["Reference"] = reference,
            ["Ratio"] = reference > 0 ? px / reference : 0.0,
        };
    }

    /// <summary>未指定（継承）を表す SizeAndRatio。</summary>
    private static JsonObject BlankSize() => new() { ["Size"] = 0, ["Reference"] = 0, ["Ratio"] = 0 };

    /// <summary>
    /// ページの文字の大きさの増減のための、文字の大きさだけを変えたフォント設定（<see cref="N3PageFontSize"/>）。
    /// 書き出すフォント設定（LyricsFonts）の 1 件を複製して文字サイズだけを変え、「（麻衣）+4」のような名前で後ろへ足す。
    /// 同じ名前が既にあれば（前の書き出しをベースにしたとき）、その位置に作り直して置く。テンプレート連動は外す。
    /// </summary>
    internal sealed class FontSizeVariants
    {
        private readonly JsonArray _fonts;
        private readonly int _reference;
        private readonly string _ver;
        private readonly Dictionary<(int Index, int Delta), int> _made = new();

        public FontSizeVariants(JsonArray fonts, int reference, string ver)
        {
            _fonts = fonts;
            _reference = reference;
            _ver = ver;
        }

        /// <summary>足した（置き直した）フォント設定の名前（作った順）。</summary>
        public List<string> Names { get; } = new();

        /// <summary>フォント設定 <paramref name="index"/> の文字の大きさを <paramref name="delta"/> px 変えたフォント設定の番号（作っていなければ作る）。</summary>
        public int Get(int index, int delta)
        {
            if (delta == 0 || index < 0 || index >= _fonts.Count || _fonts[index] is not JsonObject source) return index;
            if (_made.TryGetValue((index, delta), out int made)) return made;

            string name = N3PageFontSize.DerivedName(N3FontJson.Str(source["SettingsName"]) ?? "", delta);
            var sizes = N3PageFontSize.OffsetFaceSizes(N3FontJson.ParseFontSet(source, _reference), delta);
            var derived = (JsonObject)source.DeepClone();
            if (derived["FontInfos"] is JsonArray faces)
            {
                for (int i = 0; i < faces.Count && i < sizes.Length; i++)
                {
                    if (sizes[i] > 0 && faces[i] is JsonObject face) face["CharSize"] = SizeAndRatio(sizes[i], _reference);
                }
            }
            NewGuids(derived);
            derived["SettingsName"] = name;
            derived["Synchronize"] = false;
            derived["SynchronizedTime"] = NoTime;
            derived["LastModified"] = DateTime.UtcNow;
            derived["ModifyAppVer"] = _ver;

            int existing = -1;
            for (int i = 0; i < _fonts.Count; i++)
            {
                if (i != index && _fonts[i] is JsonObject o && N3FontJson.Str(o["SettingsName"]) == name)
                {
                    existing = i;
                    break;
                }
            }
            int result = existing >= 0 ? existing : _fonts.Count;
            derived["Index"] = result;
            if (existing >= 0)
            {
                _fonts[existing] = derived;
            }
            else
            {
                _fonts.Add(derived);
            }
            _made[(index, delta)] = result;
            Names.Add(name);
            return result;
        }

        /// <summary>複製の中の Guid をすべて新しくする（元のフォント設定と同じ Guid を持たせない）。</summary>
        private static void NewGuids(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject o:
                    foreach (var key in o.Select(p => p.Key).ToList())
                    {
                        if (key == "Guid" && o[key] is JsonValue)
                        {
                            o[key] = Guid.NewGuid().ToString();
                        }
                        else
                        {
                            NewGuids(o[key]);
                        }
                    }
                    break;
                case JsonArray a:
                    foreach (var item in a) NewGuids(item);
                    break;
            }
        }
    }

    /// <summary>ColorBindModel（DxColor + Web16）。R/G/B は byte/255、A は不透明度 % / 100。</summary>
    internal static JsonObject ColorBind(string web16, string ver, int alphaPercent = 100)
    {
        if (!N3FontSet.TryParseWeb16(web16, out byte r, out byte g, out byte b))
        {
            r = g = b = 0;
        }
        var o = new JsonObject
        {
            ["DxColor"] = Color4(r / 255f, g / 255f, b / 255f, Math.Clamp(alphaPercent, 0, 100) / 100f),
            ["Web16"] = $"{r:X2}{g:X2}{b:X2}",
        };
        AddIdentity(o, ver, NoTime, "");
        return o;
    }

    private static JsonObject Color4(float r, float g, float b, float a)
    {
        float sum = r + g + b;
        return new JsonObject
        {
            ["R"] = r,
            ["G"] = g,
            ["B"] = b,
            ["A"] = a,
            ["SumRGB"] = sum,
            ["Average"] = sum / 3f,
            ["Luma"] = 0.299f * r + 0.587f * g + 0.114f * b,
        };
    }

    private static JsonObject GradientStop(float position, string web16, int alphaPercent)
    {
        if (!N3FontSet.TryParseWeb16(web16, out byte r, out byte g, out byte b))
        {
            r = g = b = 0;
        }
        return new JsonObject
        {
            ["Position"] = position,
            ["Color"] = Color4(r / 255f, g / 255f, b / 255f, Math.Clamp(alphaPercent, 0, 100) / 100f),
        };
    }

    private static string RelativePath(string baseDir, string path)
    {
        try
        {
            if (string.IsNullOrEmpty(baseDir) || string.IsNullOrEmpty(path)) return path;
            return Path.GetRelativePath(baseDir, path);
        }
        catch (Exception)
        {
            return path;
        }
    }
}
