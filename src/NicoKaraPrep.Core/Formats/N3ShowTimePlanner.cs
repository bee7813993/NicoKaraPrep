using NicoKaraPrep.Core.Model;
using NicoKaraPrep.Core.Validation;

namespace NicoKaraPrep.Core.Formats;

/// <summary>ニコカラメーカー3 向けの行表示時刻計算の設定（時刻はすべて ms）。</summary>
public sealed class N3ShowTimeSettings
{
    public PageSplitMode PageMode { get; set; } = PageSplitMode.EmptyLine;

    public int FixedLineCount { get; set; } = 2;

    /// <summary>表示開始 = ページ先頭タグの何 ms 前か（ニコカラメーカーの「ワイプ前の表示時間」）。</summary>
    public int LeadMs { get; set; } = 1500;

    /// <summary>表示終了 = 最終タグの何 ms 後か（「ワイプ後の表示時間」）。</summary>
    public int TailMs { get; set; } = 800;

    /// <summary>ページ区切りと段落区切りを分ける表示間隔（「歌詞の表示間隔」）。</summary>
    public int IntervalMs { get; set; } = 300;

    /// <summary>
    /// 隣接ページの行と詰めるとき、ワイプ前・ワイプ後の表示として最低限残す時間
    /// （ニコカラメーカーの ProtectTime。null = 自動: min(Lead, Tail) / 2）。
    /// </summary>
    public int? ProtectMs { get; set; }

    /// <summary>
    /// 前後のページの同じ段の行を重ねてよい時間（ms。0 = 重ねない = ニコカラメーカー3 と同じ計算。NicoKaraPrep の機能）。
    /// 字幕アクションが「文字単位フェード」のときなど、前の行が消えきる前に次の行が出ても見づらくない場合に使う。
    /// 詰めるときは、前の行のワイプ後・次の行のワイプ前を削るより先に、この時間まで重ねる（<see cref="N3ShowTimePlanner.ResolvePair"/>）。
    /// </summary>
    public int OverlapMs { get; set; }

    /// <summary>上段の行をページの最終行が消えるまで表示する（TopLong）。false は各行が自分の最終タグ後に消える（TopShort）。</summary>
    public bool TopLong { get; set; }

    /// <summary>ページ間の行対応付けを上からにする（false = 下から。ニコカラメーカーの既定）。</summary>
    public bool AlignFromTop { get; set; }

    /// <summary>
    /// 行の画面上の場所（行の添字 → 描画範囲・文字の枠・ページのレイアウト。字幕のプレビューと同じ並べ方）。
    /// 前後のページの行は、場所で組にして詰める（<see cref="N3RowPlacement.Paired"/>: レイアウトが同じページの間は同じ段で描画範囲が
    /// 少しでも重なれば組、レイアウトが違うページの間は段に関係なく文字の枠が重なるときだけ組。ニコカラメーカー3 には無い NicoKaraPrep の機能）。
    /// すぐ前のページに同じ場所の行が無い行は、さらに前のページの同じ場所の行と組にする（<see cref="N3RowPlacement.PairsWithEarlier"/>）。
    /// null = ニコカラメーカー3 と同じく、すぐ前のページの同じ段だけで組にする。場所の無い行も段だけで決める（<see cref="N3RowPlacement.Pairs"/>）。
    /// 1 行だけのページの行は、<see cref="SingleLineAreas"/> があればそちらを使う。
    /// </summary>
    public IReadOnlyDictionary<int, N3LineArea>? LineAreas { get; set; }

    /// <summary>
    /// 1 行だけのページの行の、下の段と上の段の場所（<see cref="LineAreas"/> を使うときだけ使う。上から対応付けでは使わない）。
    /// ある行は、上の段に上げる・下の段のままの両方で表示時刻を計算し、ニコカラメーカー3 の段の決め方（前のページの下の段の行が
    /// まだ出ているあいだに出るときだけ上げる）と合うほうを選ぶ（両方合えば表示開始の早いほう）。
    /// </summary>
    public IReadOnlyDictionary<int, N3SingleLineAreas>? SingleLineAreas { get; set; }

    /// <summary>行が段 <paramref name="row"/> に出るときの場所（分からなければ null。<see cref="LineAreas"/> が null なら null）。</summary>
    public N3LineArea? PlacedArea(int line, int row)
    {
        if (LineAreas is null) return null;
        if (!AlignFromTop && SingleLineAreas?.TryGetValue(line, out var single) == true) return row >= 2 ? single.Raised : single.Lower;
        return LineAreas.TryGetValue(line, out var a) ? a : null;
    }

    /// <summary>1 行だけのページが上段へ昇格するのに必要な余裕（ms）。</summary>
    public int SingleLinePromoteGapMs { get; set; }

    /// <summary>
    /// 前のページの同じ段の行と重なるときは、次の行のワイプ前を絵文字・＿の先行タグではなく本当の歌い出しから測り、
    /// 必要な分だけ次の行の表示を遅らせる（ニコカラメーカー3 には無い NicoKaraPrep の機能。既定はオフ = ニコカラメーカー3 と同じ計算）。
    /// 遅らせた行の絵文字の開始は、書き出しで表示開始まで寄せる（<see cref="N3EmojiLead"/>）。
    /// 絵文字はワイプ前の表示時間（表示秒数がそれより短い絵文字はその秒数）を残し、それでも重なるときは前の行のワイプ後を削る
    /// （前の行のワイプ終了から歌い出しまでがそれより短い組だけ、前の行をワイプの最後まで見せるため、さらに縮める）。
    /// </summary>
    public bool EmojiLeadYield { get; set; }

    /// <summary><see cref="EmojiLeadYield"/> で先行タグを除く絵文字（＿などのプレースホルダを含む）。null・空なら規則は働かない。</summary>
    public EmojiMatcher? LeadMatcher { get; set; }

    /// <summary><see cref="EmojiLeadYield"/> の規則が働くか（オンで、対象の絵文字がある）。</summary>
    public bool YieldsEmojiLead => EmojiLeadYield && LeadMatcher is { IsEmpty: false };

    public int EffectiveProtectMs => ProtectMs is int p && p >= 0 ? p : Math.Min(LeadMs, TailMs) / 2;

    /// <summary>前後の歌詞ブロックの間隔が段落区切り（間奏など）とみなせるか。</summary>
    public bool IsParagraphGap(int prevLastMs, int nextFirstMs) =>
        (nextFirstMs - LeadMs) - (prevLastMs + TailMs) >= IntervalMs;
}

/// <summary>行 1 つ分の表示時刻の計算結果（ms）。</summary>
/// <param name="LineIndex">行インデックス。</param>
/// <param name="BeginMs">表示開始。</param>
/// <param name="EndMs">表示終了。</param>
/// <param name="BeginIsManual">表示開始が手動指定か。</param>
/// <param name="EndIsManual">表示終了が手動指定か。</param>
/// <param name="PageIndex">ページ番号（0 始まり）。</param>
/// <param name="Row">画面位置（下から／上から k 行目、1 始まり）。</param>
/// <param name="Adjusted">前後ページとの衝突回避で自動値から動かされたか。</param>
/// <param name="EmojiYieldMs">
/// 絵文字の先行を譲る規則（<see cref="N3ShowTimeSettings.EmojiLeadYield"/>）で表示開始が遅れた量
/// （規則なしで計算したときの開始との差。0 = 遅れていない）。
/// </param>
public sealed record N3LinePlan(int LineIndex, int BeginMs, int EndMs, bool BeginIsManual, bool EndIsManual, int PageIndex, int Row, bool Adjusted, int EmojiYieldMs = 0);

/// <summary>
/// ニコカラメーカー3 の「自動で表示開始時刻・表示終了時刻を設定（上段歌詞を短めに／長めに表示）」に
/// 相当する計算。ページ内の行は同時に表示を開始し（ページ先頭タグ − ワイプ前）、各行は最終タグ＋ワイプ後で消える
/// （上段を長めに表示する場合はページの最終タグ＋ワイプ後）。隣接ページの同じ画面位置の行とは
/// <see cref="ResolvePair"/> の規則で間隔を空ける。手動指定の値は動かさない。
/// <see cref="N3ShowTimeSettings.EmojiLeadYield"/> がオンなら、同じ段の次の行のワイプ前だけを絵文字の先行を除いた歌い出しから測る
/// （<see cref="ResolvePairYieldingLead"/>。ページの表示開始・段の対応付けはニコカラメーカー3 と同じく絵文字の先行を含めて決める）。
/// 詰めるときも絵文字の表示秒数の下限（ワイプ前の表示時間と元の表示秒数の短い方）は残し、足りない分は前の行のワイプ後を削る
/// （前の行のワイプを最後まで見せることは下限より優先する。前の行のワイプ終了から歌い出しまでが下限より短い組だけ、絵文字を下限より短くする）。
/// </summary>
public static class N3ShowTimePlanner
{
    public static Dictionary<int, N3LinePlan> Plan(LyricsDocument doc, N3ShowTimeSettings s)
    {
        var pages = doc.GetPages(s.PageMode, s.FixedLineCount);
        var state = new PairState();
        var begins = state.Begins;
        var ends = state.Ends;
        var shortEnds = new Dictionary<int, int>();   // 上段を長めに表示しない場合の表示終了（自分の歌唱終了＋ワイプ後）
        var firstMs = new Dictionary<int, int>();     // 行の歌唱開始（行内のタグの最小。絵文字の先行タグを含む）
        var lastMs = new Dictionary<int, int>();      // 行の歌唱終了（行内のタグの最大）
        var manualBegin = new HashSet<int>();
        var manualEnd = new HashSet<int>();
        var pageOf = new Dictionary<int, int>();

        // 1) 希望表示区間
        for (int pi = 0; pi < pages.Count; pi++)
        {
            var page = pages[pi];
            int? pageFirst = null, pageLast = null;
            foreach (int i in page)
            {
                var line = doc.Lines[i];
                if (SingStartMs(line) is int f)
                {
                    firstMs[i] = f;
                    pageFirst = pageFirst is int pf ? Math.Min(pf, f) : f;
                }
                if (SingEndMs(line) is int l)
                {
                    lastMs[i] = l;
                    pageLast = pageLast is int pl ? Math.Max(pl, l) : l;
                }
            }

            foreach (int i in page)
            {
                var line = doc.Lines[i];
                pageOf[i] = pi;
                if (!firstMs.ContainsKey(i) && !lastMs.ContainsKey(i) && line.ShowBeginCs is null && line.ShowEndCs is null)
                {
                    continue; // タグの無い行は表示時刻を決められない
                }

                int begin = (pageFirst ?? firstMs.GetValueOrDefault(i, lastMs.GetValueOrDefault(i))) - s.LeadMs;
                int ownLast = lastMs.GetValueOrDefault(i, firstMs.GetValueOrDefault(i));
                int end = (s.TopLong ? (pageLast ?? ownLast) : ownLast) + s.TailMs;
                int shortEnd = ownLast + s.TailMs;

                if (line.ShowBeginCs is int mb) { begin = mb * 10; manualBegin.Add(i); }
                if (line.ShowEndCs is int me) { end = me * 10; shortEnd = end; manualEnd.Add(i); }
                if (begin < 0) begin = 0;
                if (end < begin) end = begin;
                begins[i] = begin;
                ends[i] = end;
                shortEnds[i] = Math.Min(shortEnd, end);
            }
        }

        // 2) 画面位置の対応付けと、隣接ページ間の衝突回避
        int? DisplayEnd(int i) => ends.TryGetValue(i, out int e) ? e : null;
        int? DisplayStart(int i) => begins.TryGetValue(i, out int b) ? b : null;

        // 行の段（下から／上から k 行目）。1 行だけのページは、描画範囲を使うときは下の段から始めて、前のページとの組で決め直す
        var rowOf = new Dictionary<int, int>();
        for (int pi = 0; pi < pages.Count; pi++)
        {
            var map = PageRowMap.Build(pages, pi, s.AlignFromTop, DisplayEnd, DisplayStart, s.SingleLinePromoteGapMs);
            foreach (var (row, line) in map) rowOf[line] = row;
            if (SingleLineOptions(pages[pi], s) is int single) rowOf[single] = 1;
        }

        // 前のページの行と次のページの行の組を詰める（trial があれば、その行をその段に置いたものとして組を決める）。
        // 場所で組にするときは、すぐ前のページに同じ場所の行が無い次の行は、さらに前のページの同じ場所の行と組にする
        // （表示時刻を決められない行は組にしない。<see cref="Pairs(IReadOnlyDictionary{int, N3LinePlan}, N3ShowTimeSettings)"/> と同じ）
        void ResolvePage(PairState st, int p, (int Line, int Row)? trial = null)
        {
            int RowOf(int i) => trial is { } t && t.Line == i ? t.Row : rowOf[i];
            Func<int, int, N3LineArea?>? areaAt = s.LineAreas is null ? null : s.PlacedArea;
            var pairs = N3RowPlacement.PairsWithEarlier(
                q => pages[q].Where(st.Begins.ContainsKey).Select(i => (i, RowOf(i))), p + 1, areaAt);
            // 次の行ごとに、前の行は表示終了の遅いものから詰める（遅い行に合わせて次の行を遅らせれば、ほかの前の行は削らずに済む）
            foreach (var group in pairs.GroupBy(x => x.Next))
            {
                var prevs = group.Select(x => x.Prev)
                    .OrderByDescending(prev => st.Ends.TryGetValue(prev, out int e) ? e : int.MinValue)
                    .ThenBy(RowOf)
                    .ToList();
                foreach (int prev in prevs) ResolveOne(st, prev, group.Key);
            }
        }

        void ResolveOne(PairState st, int prev, int next)
        {
            if (!st.Ends.TryGetValue(prev, out int prevEnd) || !st.Begins.TryGetValue(next, out int nextBegin)) return;
            if (!lastMs.TryGetValue(prev, out int prevLast) || !firstMs.TryGetValue(next, out int nextFirst)) return;

            int prevEndShort = shortEnds.GetValueOrDefault(prev, prevEnd);
            bool prevEndManual = manualEnd.Contains(prev);
            bool nextBeginManual = manualBegin.Contains(next);
            var (newEnd, newBegin) = ResolvePair(
                prevEnd, prevEndShort, prevLast, prevEndManual,
                nextBegin, nextFirst, nextBeginManual, s);
            if (YieldingFirstMs(doc.Lines[next], nextFirst, nextBeginManual, s) is int realFirst)
            {
                // 絵文字の先行を譲る（規則なしの開始との差を、遅れた量として残す。前の行が複数あれば大きいほう）
                int plainBegin = newBegin;
                int minPre = EmojiMinPreMs(doc.Lines[next], realFirst, s);
                (newEnd, newBegin) = ResolvePairYieldingLead(prevEnd, prevEndShort, prevLast, prevEndManual, nextBegin, realFirst, minPre, s);
                if (newBegin > plainBegin) st.EmojiYields[next] = Math.Max(st.EmojiYields.GetValueOrDefault(next), newBegin - plainBegin);
            }
            if (newEnd != prevEnd)
            {
                st.Ends[prev] = newEnd;
                st.Adjusted.Add(prev);
            }
            if (newBegin != nextBegin)
            {
                st.Begins[next] = newBegin;
                st.Adjusted.Add(next);
            }
        }

        for (int p = 0; p + 1 < pages.Count; p++)
        {
            if (SingleLineOptions(pages[p + 1], s) is not int single)
            {
                ResolvePage(state, p);
                continue;
            }

            // 1 行だけのページ: 下の段のまま・上の段に上げる の両方で詰めてみて、ニコカラメーカー3 の段の決め方と合うほうを選ぶ
            // （前のページの下の段の行がまだ出ているあいだに出るときだけ上の段に上がる。両方合えば表示開始の早いほう。
            // 　どちらも合わなければ、下の段で詰めた時刻のまま、その時刻で実際に出る上の段にする）
            int? lower = pages[p].Where(i => rowOf[i] == 1).Select(i => (int?)i).FirstOrDefault();
            bool StillShown(PairState st) =>
                lower is int lw && st.Begins.TryGetValue(single, out int b) && st.Ends.TryGetValue(lw, out int e) && b < e;
            var down = state.Clone();
            ResolvePage(down, p, (single, 1));
            var up = state.Clone();
            ResolvePage(up, p, (single, 2));
            bool downOk = !StillShown(down);
            bool upOk = StillShown(up);
            bool raise = downOk && upOk
                ? up.Begins.GetValueOrDefault(single) < down.Begins.GetValueOrDefault(single)
                : !downOk;
            state = raise && upOk ? up : down;
            rowOf[single] = raise ? 2 : 1;
        }

        // 3) 結果
        return BuildPlans(state, manualBegin, manualEnd, pageOf, rowOf);
    }

    /// <summary>
    /// 1 行だけのページで、段を表示時刻の計算で決める行（描画範囲を使い、下から対応付けで、下の段・上の段の描画範囲が分かる行）。
    /// それ以外は null（段は <see cref="PageRowMap"/> で決める。ニコカラメーカー3 と同じ）。
    /// </summary>
    private static int? SingleLineOptions(List<int> page, N3ShowTimeSettings s) =>
        page.Count == 1 && s.LineAreas is not null && !s.AlignFromTop && s.SingleLineAreas?.ContainsKey(page[0]) == true
            ? page[0]
            : null;

    /// <summary>
    /// 計算した表示時刻（<see cref="Plan"/> の結果のページと段）での、前後のページの行の組（前の行, 次の行）。
    /// 表示時刻の計算で詰めた組と同じ（チェック・行設定の説明で使う）。場所で組にするときは、すぐ前のページに同じ場所の行が無い行を
    /// さらに前のページの行と組にする（<see cref="N3RowPlacement.PairsWithEarlier"/>）。
    /// </summary>
    public static List<(int Prev, int Next)> Pairs(IReadOnlyDictionary<int, N3LinePlan> plans, N3ShowTimeSettings s)
    {
        var byPage = plans.Values
            .Where(p => p.Row > 0)
            .GroupBy(p => p.PageIndex)
            .ToDictionary(g => g.Key, g => g.Select(p => (p.LineIndex, p.Row)).ToList());
        Func<int, int, N3LineArea?>? areaAt = s.LineAreas is null ? null : s.PlacedArea;
        var none = new List<(int, int)>();
        var pairs = new List<(int, int)>();
        foreach (int page in byPage.Keys.OrderBy(k => k))
        {
            pairs.AddRange(N3RowPlacement.PairsWithEarlier(q => byPage.GetValueOrDefault(q, none), page, areaAt));
        }
        return pairs;
    }

    /// <summary>表示時刻を詰めている途中の値（1 行だけのページの段を決めるとき、写しで両方を試す）。</summary>
    private sealed class PairState
    {
        public Dictionary<int, int> Begins { get; private init; } = new();
        public Dictionary<int, int> Ends { get; private init; } = new();
        public HashSet<int> Adjusted { get; private init; } = new();

        /// <summary>絵文字の先行を譲る規則で表示開始が遅れた量。</summary>
        public Dictionary<int, int> EmojiYields { get; private init; } = new();

        public PairState Clone() => new()
        {
            Begins = new(Begins),
            Ends = new(Ends),
            Adjusted = new(Adjusted),
            EmojiYields = new(EmojiYields),
        };
    }

    /// <summary>
    /// 絵文字の先行を譲る規則が次の行に働くか（規則の判定はここだけで行う）。働くなら、次の行のワイプ前を測る本当の歌い出し（ms）を返す。
    /// 規則がオンで対象の絵文字があり、次の行の表示開始が手動指定でなく、絵文字・＿の先行タグを除いた歌い出しが行内の最小のタグより遅い行だけ。
    /// </summary>
    /// <param name="next">次のページの同じ段の行。</param>
    /// <param name="nextFirst">次の行の行内の最小のタグ（ms。絵文字の先行タグを含む）。</param>
    private static int? YieldingFirstMs(LyricsLine next, int nextFirst, bool nextBeginManual, N3ShowTimeSettings s)
    {
        if (!s.YieldsEmojiLead || nextBeginManual) return null;
        return N3EmojiLead.RealStartMs(next, s.LeadMatcher) is int real && real > nextFirst ? real : null;
    }

    /// <summary>
    /// 絵文字の先行を譲る組で、次の行のワイプ前（本当の歌い出し − 表示開始）として残す下限（ms。0 〜 ワイプ前の表示時間）。
    /// どの絵文字・＿も表示秒数の下限（ワイプ前の表示時間と元の表示秒数の短い方）を割らない最も遅い表示開始
    /// （<see cref="N3EmojiLead.LatestBeginMs"/>）を、本当の歌い出しから測った長さにしたもの。行頭の絵文字なら下限そのもの。
    /// </summary>
    private static int EmojiMinPreMs(LyricsLine next, int realFirst, N3ShowTimeSettings s) =>
        N3EmojiLead.LatestBeginMs(next, s.LeadMatcher, s.LeadMs) is int latest
            ? Math.Clamp(realFirst - latest, 0, Math.Max(0, s.LeadMs))
            : 0;

    /// <summary>
    /// 絵文字の先行を譲る規則（<see cref="N3ShowTimeSettings.EmojiLeadYield"/>。ニコカラメーカー3 には無い）で、
    /// 同じ段の前後の行の表示終了・開始を決める。次の行のワイプ前を絵文字・＿の先行タグではなく本当の歌い出しから測り、
    /// 必要な分だけ次の行を遅らせる（足りなければ <see cref="ResolvePair"/> の手順どおりに詰める）。
    /// 詰めるときも次の行のワイプ前は <paramref name="minPreMs"/> を残す（絵文字の表示秒数の下限を守る。足りない分は前の行のワイプ後を削る。
    /// 前の行のワイプ終了から歌い出しまでが下限より短い組だけは、前の行をワイプの最後まで見せるため下限を割る）。
    /// 上段を長めに表示する場合の延長分も、絵文字の先行を譲り切る（表示開始 = 本当の歌い出し − ワイプ前）までは削らない。
    /// 次の行の表示開始が手動指定の組には使わない（<see cref="YieldingFirstMs"/>）。
    /// </summary>
    /// <param name="realFirst">次の行の本当の歌い出し（絵文字・＿の先行タグを除いた行内の最小。<see cref="N3EmojiLead.RealStartMs"/>）。</param>
    /// <param name="minPreMs">次の行のワイプ前の下限（<see cref="EmojiMinPreMs"/>。<see cref="ResolvePair"/> の nextMinPreMs）。</param>
    internal static (int PrevEnd, int NextBegin) ResolvePairYieldingLead(
        int prevEnd, int prevEndShort, int prevLast, bool prevEndManual,
        int nextBegin, int realFirst, int minPreMs,
        N3ShowTimeSettings s)
    {
        int interval = Math.Max(0, s.IntervalMs);
        int yieldBegin = Math.Max(nextBegin, realFirst - s.LeadMs); // 絵文字の先行を譲り切ったときの表示開始
        if (s.TopLong && !prevEndManual && prevEnd > prevEndShort)
        {
            prevEnd = Math.Max(prevEndShort, Math.Min(prevEnd, yieldBegin - interval));
            prevEndShort = prevEnd; // 延長分はここで決めた（ResolvePair では削らない）
        }
        return ResolvePair(prevEnd, prevEndShort, prevLast, prevEndManual, nextBegin, realFirst, false, s, minPreMs);
    }

    /// <summary>
    /// 同じ画面位置に続けて表示される 2 行（前ページの行 → 次ページの行）の表示終了・開始を決める。
    /// ニコカラメーカー3 が自動設定した実プロジェクトの値の解析で確認した規則:
    /// 次の行は「前の行の表示終了＋表示間隔」より前には出さない。それでは次の行のワイプ前表示
    /// （歌い出し − 表示開始）が足りない場合は、次の順に詰める。
    ///   (1) 歌詞の表示間隔（1/4 は残す）　(2) 前の行のワイプ後表示（保護時間は残す）
    ///   (3) 次の行のワイプ前表示（保護時間は残す）　(3') 残りの表示間隔
    ///   (4) 前の行のワイプ後表示（保護時間も残さない）　(5) 次の行のワイプ前表示（保護時間も残さない）
    ///   (6) 次の行の歌い出しで前の行の表示を終える
    /// （ニコカラメーカー3 のヘルプ「自動で表示開始時刻・表示終了時刻を設定」に記載の順序。
    /// 　表示間隔の 1/4 を手順 3 まで残すのは実プロジェクトの値から確認した挙動）
    /// 手動指定された側は動かさず、もう一方だけで調整する。
    /// <paramref name="nextMinPreMs"/>（絵文字の先行を譲る規則だけが使う。ニコカラメーカー3 には無い）があれば、次の行のワイプ前を詰める
    /// 手順 (3)〜(4) でも保護時間とこの下限の長い方を残す（足りない分は前の行のワイプ後を削る）。
    /// (5)(6) は今までと同じ（前の行のワイプを最後まで見せることを下限より優先する。(5) では次の行のワイプ前を
    /// 前の行のワイプ終了から歌い出しまでに縮め、(6) では歌い出しで前の行を消す）。
    /// 前の行の終了が手動指定のときは手動の値を守る（このときも下限を割りうる）。0 なら今までの計算と同じ。
    /// <see cref="N3ShowTimeSettings.OverlapMs"/>（重ねてよい時間 X。ニコカラメーカー3 には無い）があれば、手順 (1) 以降の
    /// 「前の行の表示終了と次の行の表示開始の間隔」をすべて X だけ減らす（間隔がマイナス = 同じ段で重なって表示される）。
    /// (1) で間隔の 1/4 を残す代わりに X − 1/4 まで重ね、前の行のワイプ後・次の行のワイプ前を削るのはそれでも足りないときだけになる。
    /// (5) では次の行を前の行のワイプ終了の X 前から出し、(6) では前の行を歌い出しの X 後まで残す。
    /// 重ならずに済む組（(0) まで）と上段を長めにの延長分は今までと同じ（必要のない重なりは作らない）。X = 0 なら今までの計算と同じ。
    /// </summary>
    /// <param name="prevEnd">前の行の表示終了（希望値。上段を長めに表示する場合はページの最後まで延長した値）。</param>
    /// <param name="prevEndShort">前の行の延長しない表示終了（自分の歌唱終了＋ワイプ後）。延長分は表示間隔を保ったまま最初に削る。</param>
    /// <param name="prevLast">前の行の歌唱終了（ワイプ終了）。</param>
    /// <param name="nextBegin">次の行の表示開始（希望値 = ページ先頭 − ワイプ前）。</param>
    /// <param name="nextFirst">次の行の先頭タグ（ワイプ開始。絵文字の先行タグを含む）。</param>
    /// <param name="nextMinPreMs">
    /// 次の行のワイプ前（<paramref name="nextFirst"/> − 表示開始）として手順 (3)〜(4) で残す下限（ms。0 = 下限なし = ニコカラメーカー3 と同じ）。
    /// 絵文字の先行を譲る規則で、絵文字の表示秒数の下限を守るために渡す（<see cref="ResolvePairYieldingLead"/>）。
    /// </param>
    internal static (int PrevEnd, int NextBegin) ResolvePair(
        int prevEnd, int prevEndShort, int prevLast, bool prevEndManual,
        int nextBegin, int nextFirst, bool nextBeginManual,
        N3ShowTimeSettings s, int nextMinPreMs = 0)
    {
        int interval = Math.Max(0, s.IntervalMs);
        int minGap = interval / 4;
        int protect = s.EffectiveProtectMs;
        int lead = s.LeadMs;
        // 次の行のワイプ前を詰める手順 (3)〜(4) で残す時間（保護時間と下限の長い方。下限が無ければ保護時間そのもの）
        int keepPre = nextMinPreMs > 0 ? Math.Max(protect, nextMinPreMs) : protect;
        // 同じ段の行を重ねてよい時間（手順 (1) 以降の間隔をこの分だけ減らす。0 = ニコカラメーカー3 と同じ）
        int overlap = Math.Max(0, s.OverlapMs);

        if (prevEnd + interval <= nextBegin) return (prevEnd, nextBegin); // 間隔が十分
        if (prevEndManual && nextBeginManual) return (prevEnd, nextBegin);

        // 上段を長めに表示する場合の延長分は、表示間隔を保ったまま最初に削る
        if (!prevEndManual && prevEnd > prevEndShort)
        {
            prevEnd = Math.Max(prevEndShort, Math.Min(prevEnd, nextBegin - interval));
            if (prevEnd + interval <= nextBegin) return (prevEnd, nextBegin);
        }

        if (nextBeginManual)
        {
            // 次の行の開始は動かせない: 前の行の終了だけで間隔を空ける（ワイプ後表示は保護時間まで。重ねてよい分は重ねる）
            int pe = prevEnd;
            if (pe + minGap - overlap > nextBegin) pe = Math.Max(nextBegin - minGap + overlap, prevLast + protect);
            if (pe > nextBegin + overlap) pe = Math.Max(nextBegin + overlap, prevLast);
            return (Math.Min(pe, prevEnd), nextBegin);
        }

        if (prevEndManual)
        {
            // 前の行の終了は動かせない: 次の行の開始だけで調整する（ワイプ前表示は保護時間（と下限の長い方）まで。
            // それでも重なるときは前の行の終了まで遅らせる＝手動の終了を守り、下限は割りうる）
            int nb = prevEnd + interval;
            if (nb > nextFirst - lead) nb = Math.Max(nextFirst - lead, prevEnd + minGap - overlap);
            if (nb > nextFirst - keepPre) nb = Math.Max(nextFirst - keepPre, prevEnd - overlap);
            return (prevEnd, Math.Max(nb, nextBegin));
        }

        // (0) 次の行を「前の行の終了＋表示間隔」まで遅らせるだけで足りる
        int desired = prevEnd + interval;
        if (desired <= nextFirst - lead) return (prevEnd, desired);

        // (1) 表示間隔を詰める（1/4 まで。重ねてよいなら、その分まで重ねる）。次の行はワイプ前表示を確保した位置から
        int begin = nextFirst - lead;
        if (prevEnd + minGap - overlap <= begin) return (prevEnd, Math.Max(begin, nextBegin));

        // (2) 前の行のワイプ後表示を保護時間まで縮める
        int end = begin - minGap + overlap;
        if (end >= prevLast + protect) return (Math.Min(end, prevEnd), Math.Max(begin, nextBegin));

        // (3) 次の行のワイプ前表示を保護時間（と下限の長い方）まで縮める
        end = prevLast + protect;
        begin = end + minGap - overlap;
        if (nextFirst - begin >= keepPre) return (Math.Min(end, prevEnd), Math.Max(begin, nextBegin));

        int window = nextFirst - prevLast;

        // (3') 残りの表示間隔を 0 まで詰める（重ねてよいなら、その分まで重ねる。ワイプ後は保護時間、ワイプ前は保護時間と下限の長い方を残す）
        if (window + overlap >= protect + keepPre)
        {
            return (Math.Min(prevLast + protect, prevEnd), Math.Max(nextFirst - keepPre, nextBegin));
        }

        // (4) 前の行のワイプ後表示を 0 まで（次の行のワイプ前表示は保護時間と下限の長い方を残す。前の行は重ねてよい分だけ残す）
        if (window + overlap >= keepPre)
        {
            int meet = nextFirst - keepPre;
            return (Math.Min(meet + overlap, prevEnd), Math.Max(meet, nextBegin));
        }

        // (5) 次の行のワイプ前表示も 0 まで（前の行のワイプ終了と同時に切り替える。
        //     絵文字の下限があっても、前の行をワイプの最後まで見せることを優先して下限を割る。
        //     重ねてよいなら、次の行は前の行のワイプ終了のその分前から出す）
        if (window + overlap >= 0)
        {
            return (Math.Min(prevLast, prevEnd), Math.Max(prevLast - overlap, nextBegin));
        }

        // (6) 次の行の歌い出しで前の行の表示を終える（前の行はワイプ途中で消える。ニコカラメーカーでも警告になる。
        //     歌い出しが前の行のワイプ終了より前なので、どう詰めても前の行は途中で消える。絵文字は 0 秒になる。
        //     重ねてよいなら、前の行は歌い出しのその分後まで残す）
        return (Math.Min(nextFirst + overlap, prevEnd), Math.Max(nextFirst, nextBegin));
    }

    /// <summary>
    /// 行の歌唱開始（ms）。行内のタイムタグの最小値（同時歌唱などでタグが巻き戻る行にも対応）。
    /// ニコカラメーカーの自動表示時刻設定は行内で最も早い／遅い時刻を基準にする。
    /// </summary>
    public static int? SingStartMs(LyricsLine line)
    {
        int? min = null;
        foreach (var c in line.Chars)
        {
            if (c.TimeCs is int t) min = min is int m ? Math.Min(m, t) : t;
        }
        if (line.EndTimeCs is int e) min = min is int m2 ? Math.Min(m2, e) : e;
        return min * 10;
    }

    /// <summary>行の歌唱終了（ms）。行内のタイムタグの最大値（行末より行途中の文字の方が遅い場合はそちら）。</summary>
    public static int? SingEndMs(LyricsLine line)
    {
        int? max = null;
        foreach (var c in line.Chars)
        {
            if (c.TimeCs is int t) max = max is int m ? Math.Max(m, t) : t;
        }
        if (line.EndTimeCs is int e) max = max is int m2 ? Math.Max(m2, e) : e;
        return max * 10;
    }

    /// <summary>解析用（実プロジェクトとの照合）に <see cref="ResolvePair"/> を公開する。</summary>
    public static (int PrevEnd, int NextBegin) ResolvePairForAnalysis(
        int prevEnd, int prevEndShort, int prevLast, bool prevEndManual, int nextBegin, int nextFirst, bool nextBeginManual, N3ShowTimeSettings s) =>
        ResolvePair(prevEnd, prevEndShort, prevLast, prevEndManual, nextBegin, nextFirst, nextBeginManual, s);

    private static Dictionary<int, N3LinePlan> BuildPlans(
        PairState state,
        HashSet<int> manualBegin,
        HashSet<int> manualEnd,
        Dictionary<int, int> pageOf,
        Dictionary<int, int> rowOf)
    {
        var plans = new Dictionary<int, N3LinePlan>();
        foreach (var (i, begin) in state.Begins)
        {
            plans[i] = new N3LinePlan(i, begin, state.Ends[i], manualBegin.Contains(i), manualEnd.Contains(i),
                pageOf.GetValueOrDefault(i), rowOf.GetValueOrDefault(i), state.Adjusted.Contains(i), state.EmojiYields.GetValueOrDefault(i));
        }
        return plans;
    }
}
