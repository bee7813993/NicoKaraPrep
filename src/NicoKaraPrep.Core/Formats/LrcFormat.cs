using System.Text;
using NicoKaraPrep.Core.Model;

namespace NicoKaraPrep.Core.Formats;

/// <summary>lrc 書き出しオプション。</summary>
public sealed class LrcWriteOptions
{
    /// <summary>改行コード。デフォルトは CRLF。</summary>
    public string NewLine { get; set; } = "\r\n";

    /// <summary>@Emoji タグを出力するか。</summary>
    public bool EmitEmojiTags { get; set; } = true;

    /// <summary>true なら歌詞中で使われている置き換え文字列の @Emoji だけを出力する。デフォルトは全件出力。</summary>
    public bool EmitOnlyUsedEmoji { get; set; }

    /// <summary>
    /// @Emoji の出力元リスト。null ならドキュメント内の定義（doc.EmojiEntries）を使う。
    /// アプリからはグローバル分も含む実効リストを渡す。
    /// </summary>
    public IReadOnlyList<EmojiEntry>? EmojiEntriesOverride { get; set; }

    /// <summary>
    /// lrc の保存先フォルダ。指定すると、このフォルダと同じかその配下にある画像は
    /// 相対パスで出力する（フォルダごと移動・共有できるように）。配下にない画像は絶対パスのまま。
    /// </summary>
    public string? BaseFolder { get; set; }

    /// <summary>@Ruby タグを出力するか。</summary>
    public bool EmitRubyTags { get; set; } = true;
}

/// <summary>
/// タイムタグ付き lrc（ルビ拡張規格・@Emoji 対応）のパーサ / ライタ。
/// </summary>
public static class LrcFormat
{
    // ---------------------------------------------------------------- Parse

    /// <summary>lrc テキストを解析して <see cref="LyricsDocument"/> を返す。</summary>
    public static LyricsDocument Parse(string text) =>
        TaggedTextCommon.ParseDocument(text, ParseLyricLine);

    /// <summary>歌詞 1 行（タイムタグ＋文字）を解析する。</summary>
    public static LyricsLine ParseLyricLine(string line)
    {
        var result = new LyricsLine();
        int? pendingTag = null;
        int pos = 0;

        while (pos < line.Length)
        {
            if (line[pos] == '[' && TimeTag.TryParseAt(line, pos, out int cs, out int tagLen))
            {
                if (pendingTag is int prev)
                {
                    // 連続タイムタグ → 前のタグはスペーサー文字として保持（2連タグ）
                    result.Chars.Add(new CharUnit { Text = CharUnit.Spacer, TimeCs = prev });
                }
                pendingTag = cs;
                pos += tagLen;
                continue;
            }

            // 1 コードポイント消費
            int len = char.IsHighSurrogate(line[pos]) && pos + 1 < line.Length && char.IsLowSurrogate(line[pos + 1]) ? 2 : 1;
            result.Chars.Add(new CharUnit
            {
                Text = line.Substring(pos, len),
                TimeCs = pendingTag,
                CheckCount = pendingTag is null ? 0 : 1, // lrc にはチェック数情報がないためタグ有り=1で補完
            });
            pendingTag = null;
            pos += len;
        }

        if (pendingTag is int end) result.EndTimeCs = end;
        return result;
    }

    // ---------------------------------------------------------------- Write

    /// <summary>ドキュメントを lrc テキストへ書き出す。</summary>
    public static string Write(LyricsDocument doc, LrcWriteOptions? options = null)
    {
        options ??= new LrcWriteOptions();
        var sb = new StringBuilder();
        string nl = options.NewLine;

        foreach (var m in doc.Metadata)
        {
            sb.Append(m.ToLine()).Append(nl);
        }

        if (options.EmitEmojiTags)
        {
            foreach (var e in SelectEmojiEntries(doc, options))
            {
                sb.Append("@Emoji=").Append(WithRelativeImagePaths(e, options.BaseFolder).ToTagValue()).Append(nl);
            }
        }

        if (options.EmitRubyTags)
        {
            int no = 1;
            foreach (var r in BuildRubyEntries(doc))
            {
                sb.Append("@Ruby").Append(no++).Append('=').Append(r.ToTagValue()).Append(nl);
            }
        }

        foreach (var line in doc.Lines)
        {
            sb.Append(WriteLyricLine(line)).Append(nl);
        }

        return sb.ToString();
    }

    private static IEnumerable<EmojiEntry> SelectEmojiEntries(LyricsDocument doc, LrcWriteOptions options)
    {
        IEnumerable<EmojiEntry> source =
            (options.EmojiEntriesOverride ?? (IReadOnlyList<EmojiEntry>)doc.EmojiEntries)
            .Where(e => e.ReplaceChar.Length > 0);
        if (!options.EmitOnlyUsedEmoji) return source;

        // 置き換え文字列は複数文字のことがあるため、1 文字単位ではなく出現検索で判定する
        var matcher = new EmojiMatcher(source.Select(e => e.ReplaceChar));
        var used = new HashSet<string>();
        foreach (var line in doc.Lines)
        {
            foreach (var occ in matcher.FindOccurrences(line.Chars))
            {
                used.Add(occ.Value);
            }
        }
        return source.Where(e => used.Contains(e.ReplaceChar));
    }

    /// <summary>保存先フォルダ配下にある画像パスを相対パスへ変換したエントリを返す（対象外はそのまま）。</summary>
    private static EmojiEntry WithRelativeImagePaths(EmojiEntry e, string? baseFolder)
    {
        if (string.IsNullOrEmpty(baseFolder)) return e;

        string before = TryMakeRelative(e.ImageBefore, baseFolder);
        string? after = string.IsNullOrEmpty(e.ImageAfter) ? e.ImageAfter : TryMakeRelative(e.ImageAfter!, baseFolder);
        if (before == e.ImageBefore && after == e.ImageAfter) return e;

        var clone = e.Clone();
        clone.ImageBefore = before;
        clone.ImageAfter = after;
        return clone;
    }

    private static string TryMakeRelative(string path, string baseFolder)
    {
        try
        {
            if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path)) return path;
            string rel = Path.GetRelativePath(baseFolder, path);
            // 「..」で上へ出る・別ドライブになる場合は配下ではないので絶対パスのまま
            if (rel.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(rel)) return path;
            return rel;
        }
        catch (Exception)
        {
            return path;
        }
    }

    /// <summary>歌詞 1 行をタイムタグ付きテキストにする。</summary>
    public static string WriteLyricLine(LyricsLine line)
    {
        var sb = new StringBuilder();
        foreach (var c in line.Chars)
        {
            if (c.TimeCs is int t) sb.Append(TimeTag.Format(t));
            if (!c.IsSpacer) sb.Append(c.Text);
        }
        if (line.EndTimeCs is int end) sb.Append(TimeTag.Format(end));
        return sb.ToString();
    }

    /// <summary>
    /// ルビ文字列に文字ごとワイプのタイムタグ（グループ先頭文字の時刻からの相対値）を埋め込む。
    /// 例: "カ[00:00:15]ル[00:00:35]テッ[00:02:12]ト"。
    /// 文字内の分割数はチェック数（= 1 + 口パク補助タグ数）、区切り時刻は補助タグの絶対時刻から求める。
    /// </summary>
    private static string BuildRubyWithWipeTags(List<CharUnit> groupChars, int groupTimeCs)
    {
        var sb = new StringBuilder();
        bool firstUnit = true;
        foreach (var c in groupChars)
        {
            if (string.IsNullOrEmpty(c.Ruby)) continue;

            var units = RubyEntry.SplitIntoWipeUnits(c.Ruby, 1 + c.AuxTimeTagsCs.Count);
            for (int u = 0; u < units.Count; u++)
            {
                int? abs = u == 0 ? c.TimeCs : (u - 1 < c.AuxTimeTagsCs.Count ? c.AuxTimeTagsCs[u - 1] : null);
                if (!firstUnit && abs is int a && a > groupTimeCs)
                {
                    sb.Append(TimeTag.Format(a - groupTimeCs));
                }
                sb.Append(units[u]);
                firstUnit = false;
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// 文字単位のルビ情報から @Ruby エントリを生成する。
    /// 同じ親文字がすべて同じ内容（読み＋ワイプタイミング）なら時刻なしの 1 件に集約し、
    /// 内容が異なる場合は適用開始・終了時刻で区間を区切ったエントリを出力する。
    /// @Ruby は歌詞の中の親文字すべてに当たるので、同じ親文字でルビの無い箇所があれば、
    /// そこもルビの切り替わりとして区間の外に出す（例: 1 行目の「空」だけにルビがあり、ほかの「空」には無い）。
    /// </summary>
    public static List<RubyEntry> BuildRubyEntries(LyricsDocument doc)
    {
        // グループ（親文字, ワイプタグ入りルビ, 時刻, ワイプの終わり, 行, 位置, 文字数）を文書順に収集
        var groups = new List<(string Parent, string Ruby, int TimeCs, int WipeEndCs, int Line, int Start, int Length)>();
        // 行ごとの文字（スペーサーを除く）と、各文字の位置で有効な時刻（その文字までで最後のタグ）
        var lines = new List<(List<CharUnit> Chars, int[] Prevailing)>();
        int prevailingCs = 0;

        foreach (var line in doc.Lines)
        {
            var realChars = new List<CharUnit>();
            var charIndex = new List<int>(); // realChars[k] の line.Chars での位置
            for (int k = 0; k < line.Chars.Count; k++)
            {
                if (line.Chars[k].IsSpacer) continue;
                realChars.Add(line.Chars[k]);
                charIndex.Add(k);
            }
            var prevailing = new int[realChars.Count];
            for (int k = 0; k < realChars.Count; k++)
            {
                if (realChars[k].TimeCs is int t) prevailingCs = t;
                prevailing[k] = prevailingCs;
            }
            int lineIndex = lines.Count;
            lines.Add((realChars, prevailing));

            int i = 0;
            while (i < realChars.Count)
            {
                if (!realChars[i].HasRubyInfo)
                {
                    i++;
                    continue;
                }

                var groupChars = new List<CharUnit>();
                int? groupTime = null;
                int j = i;
                while (j < realChars.Count)
                {
                    var c = realChars[j];
                    groupChars.Add(c);
                    groupTime ??= c.TimeCs;
                    j++;
                    if (!realChars[j - 1].RubyJoinsNext) break;
                }

                int groupCs = groupTime ?? prevailing[i];
                string ruby = BuildRubyWithWipeTags(groupChars, groupCs);
                if (ruby.Length > 0)
                {
                    int wipeEndCs = WipeEndAfter(line, charIndex[j - 1]) ?? groupCs;
                    groups.Add((string.Concat(groupChars.Select(c => c.Text)), ruby, groupCs, wipeEndCs, lineIndex, i, j - i));
                }
                i = j;
            }
        }

        var result = new List<RubyEntry>();
        foreach (var byParent in groups.GroupBy(g => g.Parent))
        {
            string parent = byParent.Key;

            // 親文字が出てくる箇所すべて: ルビのまとまりはその読み、それ以外（ルビが無い・別の親文字のまとまりの一部）は null
            var spans = byParent.Select(g => (g.Line, g.Start, g.Length)).ToHashSet();
            var occurrences = byParent.Select(g => (g.TimeCs, Ruby: (string?)g.Ruby, g.WipeEndCs, g.Line, g.Start)).ToList();
            for (int l = 0; l < lines.Count; l++)
            {
                var (chars, prevailing) = lines[l];
                for (int i = 0; i < chars.Count; i++)
                {
                    if (!TaggedTextCommon.MatchesAt(chars, i, parent, out int len)) continue;
                    if (spans.Contains((l, i, len))) continue;
                    int cs = TaggedTextCommon.FirstTimeInRange(chars, i, len) ?? prevailing[i];
                    occurrences.Add((cs, null, cs, l, i));
                }
            }

            // 時刻の順に、読みが変わる位置を拾う。同じ時刻は区間で分けられないので、ルビのある箇所（文書順で先）を採る。
            // 同じ読みが続くあいだの、いちばん遅いワイプの終わりも覚えておく
            var changes = new List<(string? Ruby, int TimeCs, int WipeEndCs)>();
            foreach (var atTime in occurrences
                .OrderBy(o => o.TimeCs).ThenBy(o => o.Line).ThenBy(o => o.Start)
                .GroupBy(o => o.TimeCs))
            {
                string? ruby = atTime.FirstOrDefault(o => o.Ruby is not null).Ruby;
                int wipeEndCs = atTime.Where(o => o.Ruby is not null && o.Ruby == ruby)
                    .Select(o => o.WipeEndCs).DefaultIfEmpty(atTime.Key).Max();
                if (changes.Count > 0 && changes[^1].Ruby == ruby)
                {
                    changes[^1] = (ruby, changes[^1].TimeCs, Math.Max(changes[^1].WipeEndCs, wipeEndCs));
                    continue;
                }
                changes.Add((ruby, atTime.Key, wipeEndCs));
            }

            if (changes.Count == 1)
            {
                result.Add(new RubyEntry(parent, changes[0].Ruby!));
                continue;
            }

            // 読みが変わる位置ごとにエントリ化し、適用区間で区切る:
            // 各エントリの適用終了 = 次の切り替わりの時刻（最初は開始なし、最後は終了なし）。ルビの無い区間にはエントリを出さない。
            // 区間を閉じずに複数エントリを出すと、ニコカラメーカーが
            // 「ルビ情報が複数存在するため、適切なルビを選択できていない場合があります」と警告する。
            // ただし同時ワイプで次の切り替わりがワイプの途中に来るときは、適用終了をワイプの終わりまで延ばす
            // （ワイプの途中で区間が終わるとルビが付かない。重なった区間は、当たるもののうち開始の遅いものが使われる。
            //   RhythmicaLyrics の「ルビ拡張規格でタイムタグ出力」ver.5 と同じ）。
            for (int k = 0; k < changes.Count; k++)
            {
                if (changes[k].Ruby is not string ruby) continue;
                int? start = k == 0 ? null : changes[k].TimeCs;
                int? end = k + 1 < changes.Count ? Math.Max(changes[k + 1].TimeCs, changes[k].WipeEndCs) : null;
                result.Add(new RubyEntry(parent, ruby, start, end));
            }
        }

        result.AddRange(doc.UnappliedRubyEntries);
        return result;
    }

    /// <summary>行の <paramref name="lastCharIndex"/> 番目の文字の後で最初のタグの時刻（ワイプの終わり）。無ければ行末のタグ。</summary>
    private static int? WipeEndAfter(LyricsLine line, int lastCharIndex)
    {
        for (int k = lastCharIndex + 1; k < line.Chars.Count; k++)
        {
            if (line.Chars[k].TimeCs is int t) return t;
        }
        return line.EndTimeCs;
    }
}
