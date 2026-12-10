namespace NicoKaraPrep.Core.Model;

/// <summary><see cref="LyricsReload.Apply"/> の結果。</summary>
public sealed class LyricsReloadResult
{
    /// <summary>入力と同じ並びのタブの、読み直した歌詞の文書。</summary>
    public List<LyricsDocument> Documents { get; } = new();

    /// <summary>歌詞もタイムタグも同じ行の数（空行は数えない）。</summary>
    public int Same { get; internal set; }

    /// <summary>歌詞が同じで、タイムタグが変わった行の数。</summary>
    public int Retimed { get; internal set; }

    /// <summary>歌詞が書き換わった行の数（前後の行から、元のどの行かを決めた行）。</summary>
    public int Edited { get; internal set; }

    /// <summary>増えた行の数（元の行と対応しない行。空行は数えない）。</summary>
    public int Added { get; internal set; }

    /// <summary>減った行の数（読み直した歌詞に対応する行が無い元の行。空行は数えない）。</summary>
    public int Removed { get; internal set; }

    /// <summary>行が変わったか（タイミング・歌詞・行の数のどれか）。</summary>
    public bool LinesChanged => Retimed + Edited + Added + Removed > 0;

    private readonly Dictionary<(int Tab, int Line), (int Tab, int Line)> _moves = new();

    /// <summary>元の行（タブの番号と行の番号）が、読み直した歌詞のどこにあるか（無くなった行は null）。</summary>
    public (int Tab, int Line)? Find(int tab, int line) => _moves.TryGetValue((tab, line), out var to) ? to : null;

    internal void AddMove((int Tab, int Line) from, (int Tab, int Line) to) => _moves[from] = to;
}

/// <summary>
/// 歌詞ファイルがほかのアプリ（RhythmicaLyrics など）で更新されたとき、読み直した歌詞へ今の行の設定とタブ分けを引き継ぐ。
/// 歌詞ファイルには、分離タブの行も含めた全行が入っている（上書き保存はタブ含む全行を書く）ので、
/// 今のメインと分離タブの行を元の位置の順に並べ（上書き保存と同じ <see cref="LineOperations.MergeLines"/>）、読み直した歌詞の行と照らし合わせる。
/// <list type="bullet">
/// <item>歌詞（表示文字列）が同じ行は、最長共通部分列で対応させる（タイムタグだけ直した行・前後に行を足し引きした場合）。</item>
/// <item>対応した行のあいだに残った行は、元と新しいほうの行の数（空行を除く）が同じなら、並びの順に対応させる（歌詞を書き換えた行）。</item>
/// <item>対応した行は元の行のタブへ入れ、行の設定（<see cref="LyricsLine.CopyLineSettingsFrom"/>。タイムタグが変わった行は、
/// 手で指定していない表示時刻を外す）・文字ごとのフォント・済マーク・0 秒より前の時刻（ファイルには 0 秒で書いた値）を写す。</item>
/// <item>対応しない（増えた）行は、前後の対応した行が同じタブならそのタブへ、そうでなければメインへ入れる。</item>
/// </list>
/// 元の位置の順（<see cref="LyricsLine.SplitOrderKey"/>）は、読み直した歌詞の行の番号に振り直す（タブを閉じる・上書き保存で、読み直した歌詞の順に戻る）。
/// </summary>
public static class LyricsReload
{
    /// <param name="tabs">今の文書。先頭がメイン、そのあとが分離タブ（メインの歌詞ファイルの行を分けたもの）。自分のファイルを持つタブは 1 つだけで渡す。</param>
    /// <param name="fresh">読み直した歌詞（ファイルから読んだもの。行のオブジェクトはそのまま結果に使う）。</param>
    /// <param name="renumber">
    /// 元の位置の順を、読み直した歌詞の行の番号に振り直すか。false は対応した行の元の順を保ち、増えた行は持たない（時刻の順に並ぶ）
    /// （分離タブを別ファイルへ保存した写しを読み直すときなど、メインの行と元の順を合わせたまま差し替える場合）。
    /// </param>
    public static LyricsReloadResult Apply(IReadOnlyList<LyricsDocument> tabs, LyricsDocument fresh, bool renumber = true)
    {
        if (tabs.Count == 0) throw new ArgumentException("タブがありません", nameof(tabs));
        var result = new LyricsReloadResult();

        // 1) 今の行を、上書き保存で書く順（元の位置の順）に並べる。行 → 元のタブ・行番号
        var origin = new Dictionary<LyricsLine, (int Tab, int Line)>();
        var merged = new LyricsDocument();
        for (int i = 0; i < tabs[0].Lines.Count; i++)
        {
            merged.Lines.Add(tabs[0].Lines[i]);
            origin[tabs[0].Lines[i]] = (0, i);
        }
        for (int t = 1; t < tabs.Count; t++)
        {
            var carrier = new LyricsDocument();
            for (int i = 0; i < tabs[t].Lines.Count; i++)
            {
                carrier.Lines.Add(tabs[t].Lines[i]);
                origin[tabs[t].Lines[i]] = (t, i);
            }
            LineOperations.MergeLines(merged, carrier);
        }
        var olds = merged.Lines;
        var news = fresh.Lines;

        // 2) 対応付け（新しい行の番号 → 元の行）
        var pair = MatchLines(olds, news);

        // 3) 新しい行の入るタブ
        var tabOf = new int[news.Count];
        for (int j = 0; j < news.Count; j++)
        {
            if (pair[j] is LyricsLine o)
            {
                tabOf[j] = origin[o].Tab;
                continue;
            }
            int? before = null, after = null;
            for (int k = j - 1; k >= 0 && before is null; k--)
            {
                if (pair[k] is LyricsLine p) before = origin[p].Tab;
            }
            for (int k = j + 1; k < news.Count && after is null; k++)
            {
                if (pair[k] is LyricsLine p) after = origin[p].Tab;
            }
            tabOf[j] = before is int b && after is int a && a == b ? b : 0;
        }

        // 4) 行の設定を写し、数える
        var paired = new HashSet<LyricsLine>();
        var lineInTab = new int[news.Count];
        var counts = new int[tabs.Count];
        for (int j = 0; j < news.Count; j++)
        {
            var line = news[j];
            lineInTab[j] = counts[tabOf[j]]++;
            if (pair[j] is LyricsLine old)
            {
                paired.Add(old);
                bool sameText = Key(old) == Key(line);
                bool sameTags = line.HasSameTimeTags(old);
                line.CopyLineSettingsFrom(old);
                CharFontOperations.CopyCharFonts(old, line);
                line.Exported = old.Exported;
                if (NegativeTimes.Collect(old) is { Count: > 0 } negatives)
                {
                    NegativeTimes.Restore(line, negatives, NegativeTimes.TagValues(old).Count);
                }
                result.AddMove(origin[old], (tabOf[j], lineInTab[j]));
                if (!line.IsEmpty)
                {
                    if (!sameText) result.Edited++;
                    else if (sameTags) result.Same++;
                    else result.Retimed++;
                }
            }
            else if (!line.IsEmpty)
            {
                result.Added++;
            }
            if (renumber) line.SplitOrderKey = j;
            else if (pair[j] is null) line.SplitOrderKey = null;
        }
        result.Removed = olds.Count(l => !l.IsEmpty && !paired.Contains(l));

        // 5) タブごとの文書（メインはファイルの文書の情報、分離タブは今のタブの絵文字の定義を新しいものに置き換えて保つ）
        for (int t = 0; t < tabs.Count; t++)
        {
            var doc = new LyricsDocument { RlfExtras = t == 0 ? fresh.RlfExtras : tabs[t].RlfExtras };
            foreach (var m in fresh.Metadata) doc.Metadata.Add(new MetadataTag(m.Name, m.Value));
            doc.UnappliedRubyEntries.AddRange(fresh.UnappliedRubyEntries);
            if (t == 0)
            {
                foreach (var e in fresh.EmojiEntries) doc.EmojiEntries.Add(e);
            }
            else
            {
                foreach (var e in tabs[t].EmojiEntries) doc.EmojiEntries.Add(e.Clone());
                foreach (var e in fresh.EmojiEntries)
                {
                    int i = doc.EmojiEntries.FindIndex(x => x.ReplaceChar == e.ReplaceChar);
                    if (i >= 0) doc.EmojiEntries[i] = e.Clone();
                    else doc.EmojiEntries.Add(e.Clone());
                }
            }
            // パレットの位置（スロット）は今のものを保つ
            foreach (var e in doc.EmojiEntries)
            {
                if (tabs[t].EmojiEntries.FirstOrDefault(x => x.ReplaceChar == e.ReplaceChar) is { Slot: int slot }) e.Slot = slot;
            }
            for (int j = 0; j < news.Count; j++)
            {
                if (tabOf[j] == t) doc.Lines.Add(news[j]);
            }
            result.Documents.Add(doc);
        }
        return result;
    }

    /// <summary>行の照合のキー（表示文字列。空行は空文字列）。</summary>
    private static string Key(LyricsLine line) => line.GetDisplayText();

    /// <summary>新しい行ごとに、対応する元の行（無ければ null）。</summary>
    private static LyricsLine?[] MatchLines(List<LyricsLine> olds, List<LyricsLine> news)
    {
        int n = olds.Count, m = news.Count;
        var oldKeys = olds.Select(Key).ToArray();
        var newKeys = news.Select(Key).ToArray();
        var lcs = new int[n + 1, m + 1];
        for (int i = n - 1; i >= 0; i--)
        {
            for (int j = m - 1; j >= 0; j--)
            {
                lcs[i, j] = oldKeys[i] == newKeys[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            }
        }

        var pair = new LyricsLine?[m];
        var anchors = new List<(int Old, int New)>();
        int a = 0, c = 0;
        while (a < n && c < m)
        {
            if (oldKeys[a] == newKeys[c])
            {
                anchors.Add((a, c));
                a++;
                c++;
            }
            else if (lcs[a + 1, c] >= lcs[a, c + 1])
            {
                a++;
            }
            else
            {
                c++;
            }
        }
        foreach (var (o, nw) in anchors) pair[nw] = olds[o];

        // 対応した行のあいだ（と前後）に残った行: 空行を除いた数が同じなら、並びの順に対応させる（歌詞を書き換えた行）
        int prevOld = -1, prevNew = -1;
        foreach (var (o, nw) in anchors.Append((n, m)))
        {
            var gapOld = Enumerable.Range(prevOld + 1, o - prevOld - 1).ToList();
            var gapNew = Enumerable.Range(prevNew + 1, nw - prevNew - 1).ToList();
            if (gapOld.Count > 0 && gapNew.Count > 0)
            {
                if (gapOld.Count == gapNew.Count)
                {
                    for (int k = 0; k < gapOld.Count; k++) pair[gapNew[k]] = olds[gapOld[k]];
                }
                else
                {
                    var lyricOld = gapOld.Where(i => !olds[i].IsEmpty).ToList();
                    var lyricNew = gapNew.Where(j => !news[j].IsEmpty).ToList();
                    if (lyricOld.Count == lyricNew.Count)
                    {
                        for (int k = 0; k < lyricOld.Count; k++) pair[lyricNew[k]] = olds[lyricOld[k]];
                    }
                }
            }
            prevOld = o;
            prevNew = nw;
        }
        return pair;
    }
}
