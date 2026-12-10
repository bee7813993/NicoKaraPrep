namespace NicoKaraPrep.Core.Model;

/// <summary>ページ分割の方式。</summary>
public enum PageSplitMode
{
    /// <summary>空行がページ区切り（ニコカラメーカー3 の基本動作）。</summary>
    EmptyLine,

    /// <summary>固定行数でページ化（ニコカラメーカー側の設定行数ページ化に対応）。</summary>
    FixedLineCount,
}

/// <summary>
/// タイムタグ付き歌詞ドキュメント全体。
/// </summary>
public sealed class LyricsDocument
{
    /// <summary>@タグメタデータ（@Ruby / @Emoji 以外。原文順）。</summary>
    public List<MetadataTag> Metadata { get; } = new();

    /// <summary>曲内の @Emoji 定義。</summary>
    public List<EmojiEntry> EmojiEntries { get; } = new();

    /// <summary>lrc 読込時に歌詞へ投影できなかった @Ruby エントリ（書き出し時にそのまま再出力）。</summary>
    public List<RubyEntry> UnappliedRubyEntries { get; } = new();

    /// <summary>歌詞行（空行含む）。</summary>
    public List<LyricsLine> Lines { get; } = new();

    /// <summary>rlf 由来の付随データ（ラウンドトリップ用）。rlf 以外から読んだ場合は null。</summary>
    public RlfExtras? RlfExtras { get; set; }

    /// <summary>指定名の @タグ値を取得（大文字小文字無視）。無ければ null。</summary>
    public string? GetTag(string name) =>
        Metadata.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;

    /// <summary>指定名の @タグを設定。value=null で削除。</summary>
    public void SetTag(string name, string? value)
    {
        int i = Metadata.FindIndex(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (value is null)
        {
            if (i >= 0) Metadata.RemoveAt(i);
        }
        else if (i >= 0)
        {
            Metadata[i].Value = value;
        }
        else
        {
            Metadata.Add(new MetadataTag(name, value));
        }
    }

    /// <summary>
    /// ページ分割ビューを返す。各ページは元の行インデックスのリスト。
    /// EmptyLine モードでは空行はどのページにも属さない。
    /// </summary>
    public List<List<int>> GetPages(PageSplitMode mode, int fixedLineCount = 2)
    {
        var pages = new List<List<int>>();
        var current = new List<int>();

        if (mode == PageSplitMode.EmptyLine)
        {
            for (int i = 0; i < Lines.Count; i++)
            {
                if (Lines[i].IsEmpty)
                {
                    if (current.Count > 0) { pages.Add(current); current = new List<int>(); }
                }
                else
                {
                    current.Add(i);
                }
            }
            if (current.Count > 0) pages.Add(current);
        }
        else
        {
            if (fixedLineCount < 1) fixedLineCount = 1;
            for (int i = 0; i < Lines.Count; i++)
            {
                if (Lines[i].IsEmpty) continue; // 固定行数モードでは空行は無視
                current.Add(i);
                if (current.Count >= fixedLineCount)
                {
                    pages.Add(current);
                    current = new List<int>();
                }
            }
            if (current.Count > 0) pages.Add(current);
        }

        return pages;
    }

    /// <summary>
    /// 現在の行順で全行に SplitOrderKey（元の行位置キー）を振る。
    /// タブ分離の前に呼んでおくと、分離解除・全行マージで元の位置へ戻せる。
    /// </summary>
    public void AssignSplitOrderKeys()
    {
        for (int i = 0; i < Lines.Count; i++)
        {
            Lines[i].SplitOrderKey = i;
        }
    }

    /// <summary>
    /// <paramref name="other"/> と、行のページのレイアウトの指定（<see cref="LyricsLine.LayoutName"/>）のほかは同じか（行の数・歌詞とタイムタグ・
    /// 文字ごとのフォント・ほかの行の設定・メタデータと絵文字・ルビの数）。ページへのレイアウトの指定だけを戻す・やり直すときに、
    /// 行を作り直さずに指定だけを書き戻してよいかを見る（<see cref="CopyLayoutNamesFrom"/>）。
    /// </summary>
    public bool SameExceptLayoutNames(LyricsDocument other)
    {
        if (Lines.Count != other.Lines.Count || Metadata.Count != other.Metadata.Count || EmojiEntries.Count != other.EmojiEntries.Count ||
            UnappliedRubyEntries.Count != other.UnappliedRubyEntries.Count)
        {
            return false;
        }
        for (int i = 0; i < Lines.Count; i++)
        {
            if (LineSignatureWithoutLayout(Lines[i]) != LineSignatureWithoutLayout(other.Lines[i])) return false;
        }
        return true;
    }

    /// <summary>行のページのレイアウトの指定だけを <paramref name="other"/>（<see cref="SameExceptLayoutNames"/> が true のもの）に合わせる。</summary>
    public void CopyLayoutNamesFrom(LyricsDocument other)
    {
        for (int i = 0; i < Lines.Count && i < other.Lines.Count; i++) Lines[i].LayoutName = other.Lines[i].LayoutName;
    }

    /// <summary>行の、レイアウトの指定のほかの中身（歌詞とタイムタグ・行の設定・文字ごとのフォント）を比べるための文字列。</summary>
    private static string LineSignatureWithoutLayout(LyricsLine l) => string.Join("\u0001",
        Formats.TextEditModeFormat.WriteLyricLine(l), l.EndTimeCs, l.Exported, l.SplitOrderKey, l.ShowBeginCs, l.ShowEndCs, l.ShowBeginOrigin, l.ShowEndOrigin,
        l.FontSetName, l.FontSizeDelta, l.SubtitleAction?.Id, l.SubtitleAction?.Settings.ToJsonString(),
        string.Join(",", l.Chars.Select(c => c.FontSetName)));

    public LyricsDocument Clone()
    {
        var d = new LyricsDocument();
        foreach (var m in Metadata) d.Metadata.Add(new MetadataTag(m.Name, m.Value));
        foreach (var e in EmojiEntries) d.EmojiEntries.Add(e.Clone());
        d.UnappliedRubyEntries.AddRange(UnappliedRubyEntries);
        foreach (var l in Lines) d.Lines.Add(l.Clone());
        d.RlfExtras = RlfExtras?.Clone();
        return d;
    }
}
