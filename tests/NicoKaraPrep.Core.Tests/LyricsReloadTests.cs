using NicoKaraPrep.Core.Formats;
using NicoKaraPrep.Core.Model;

namespace NicoKaraPrep.Core.Tests;

/// <summary>ほかのアプリで更新された歌詞ファイルを読み直すとき、行の設定とタブ分けを引き継ぐ（LyricsReload）。</summary>
public class LyricsReloadTests
{
    private static LyricsDocument Doc(params string[] lines) => LrcFormat.Parse(string.Join("\r\n", lines) + "\r\n");

    /// <summary>開いたときと同じく、行の番号を元の位置の順として振った文書。</summary>
    private static LyricsDocument Opened(params string[] lines)
    {
        var doc = Doc(lines);
        doc.AssignSplitOrderKeys();
        return doc;
    }

    /// <summary>行を分離タブへ分ける（画面の「選択行を新しいタブへ分離」と同じく、元の位置の順を保ったまま）。</summary>
    private static (LyricsDocument Main, LyricsDocument Tab) Split(LyricsDocument doc, params int[] tabLines)
    {
        var tab = LineOperations.ExtractLines(doc, tabLines);
        foreach (int i in tabLines.OrderByDescending(i => i)) doc.Lines.RemoveAt(i);
        return (doc, tab);
    }

    private static string Texts(LyricsDocument doc) => string.Join("/", doc.Lines.Select(l => l.GetDisplayText()));

    [Fact]
    public void タイムタグだけ直した行は同じ行として設定を引き継ぎ_計算し直す表示時刻だけ外す()
    {
        var doc = Opened(
            "[00:01:00]あいう[00:02:00]",
            "[00:03:00]かきく[00:04:00]");
        doc.Lines[0].FontSetName = "（麻衣）";
        doc.Lines[0].ShowBeginCs = 50;
        doc.Lines[0].ShowBeginOrigin = ShowTimeOrigin.Loaded; // n3proj から読み込んだ値（タイミングが変わったら外す）
        doc.Lines[0].ShowEndCs = 260;
        doc.Lines[0].ShowEndOrigin = ShowTimeOrigin.Manual; // 手で指定した値は残す
        doc.Lines[1].LayoutName = "下2行";
        doc.Lines[1].ShowBeginCs = 240;
        doc.Lines[1].ShowBeginOrigin = ShowTimeOrigin.Loaded; // タイミングが同じ行の値は残す
        doc.Lines[1].Exported = true;

        var fresh = Doc(
            "[00:01:20]あいう[00:02:00]",
            "[00:03:00]かきく[00:04:00]");
        var r = LyricsReload.Apply(new[] { doc }, fresh);

        var main = Assert.Single(r.Documents);
        Assert.Equal("あいう/かきく", Texts(main));
        Assert.Equal(120, main.Lines[0].Chars[0].TimeCs); // 新しいタイミング
        Assert.Equal("（麻衣）", main.Lines[0].FontSetName);
        Assert.Null(main.Lines[0].ShowBeginCs);
        Assert.Equal(260, main.Lines[0].ShowEndCs);
        Assert.Equal("下2行", main.Lines[1].LayoutName);
        Assert.Equal(240, main.Lines[1].ShowBeginCs);
        Assert.True(main.Lines[1].Exported);
        Assert.Equal(1, r.Retimed);
        Assert.Equal(1, r.Same);
        Assert.Equal(0, r.Added + r.Removed + r.Edited);
        Assert.True(r.LinesChanged);
    }

    [Fact]
    public void 分離タブの行は読み直してもそのタブに入り_元の位置の順は新しい行の番号になる()
    {
        var doc = Opened(
            "[00:01:00]メイン1[00:02:00]",
            "[00:03:00]コーラス1[00:04:00]",
            "",
            "[00:05:00]メイン2[00:06:00]",
            "[00:07:00]コーラス2[00:08:00]");
        var (main, chorus) = Split(doc, 1, 4);
        chorus.Lines[1].FontSetName = "（コーラス）";

        var fresh = Doc(
            "[00:01:00]メイン1[00:02:00]",
            "[00:03:10]コーラス1[00:04:00]",
            "",
            "[00:05:00]メイン2[00:06:00]",
            "[00:07:10]コーラス2[00:08:00]");
        var r = LyricsReload.Apply(new[] { main, chorus }, fresh);

        Assert.Equal("メイン1//メイン2", Texts(r.Documents[0]));
        Assert.Equal("コーラス1/コーラス2", Texts(r.Documents[1]));
        Assert.Equal(310, r.Documents[1].Lines[0].Chars[0].TimeCs);
        Assert.Equal("（コーラス）", r.Documents[1].Lines[1].FontSetName);
        Assert.Equal((1, 1), r.Find(1, 1)); // コーラスの 2 行目はコーラスの 2 行目のまま
        Assert.Equal((0, 2), r.Find(0, 2)); // メイン2

        // タブを閉じる・上書き保存（全行をまとめる）と、読み直した歌詞の順に戻る
        var merged = r.Documents[0].Clone();
        LineOperations.MergeLines(merged, r.Documents[1].Clone());
        Assert.Equal("メイン1/コーラス1//メイン2/コーラス2", Texts(merged));
    }

    [Fact]
    public void 増えた行は前後の行が同じタブならそのタブへ_そうでなければメインへ入る()
    {
        var doc = Opened(
            "[00:01:00]メイン1[00:02:00]",
            "[00:03:00]コーラス1[00:04:00]",
            "[00:05:00]コーラス2[00:06:00]",
            "[00:07:00]メイン2[00:08:00]");
        var (main, chorus) = Split(doc, 1, 2);

        var fresh = Doc(
            "[00:00:10]前奏[00:00:50]",
            "[00:01:00]メイン1[00:02:00]",
            "[00:03:00]コーラス1[00:04:00]",
            "[00:04:10]コーラス追加[00:04:50]",
            "[00:05:00]コーラス2[00:06:00]",
            "[00:06:50]境目[00:06:90]",
            "[00:07:00]メイン2[00:08:00]");
        var r = LyricsReload.Apply(new[] { main, chorus }, fresh);

        Assert.Equal("前奏/メイン1/境目/メイン2", Texts(r.Documents[0]));
        Assert.Equal("コーラス1/コーラス追加/コーラス2", Texts(r.Documents[1]));
        Assert.Equal(3, r.Added);
        Assert.Equal(0, r.Removed);
    }

    [Fact]
    public void 歌詞を書き換えた行は前後から対応を決めて設定を引き継ぐ()
    {
        var doc = Opened(
            "[00:01:00]あいう[00:02:00]",
            "[00:03:00]かきく[00:04:00]",
            "[00:05:00]さしす[00:06:00]");
        doc.Lines[1].FontSetName = "（麻衣）";
        doc.Lines[1].SubtitleAction = new N3SubtitleAction("x", null);

        var fresh = Doc(
            "[00:01:00]あいう[00:02:00]",
            "[00:03:00]かきこ[00:04:00]",
            "[00:05:00]さしす[00:06:00]");
        var r = LyricsReload.Apply(new[] { doc }, fresh);

        var line = r.Documents[0].Lines[1];
        Assert.Equal("かきこ", line.GetDisplayText());
        Assert.Equal("（麻衣）", line.FontSetName);
        Assert.Equal("x", line.SubtitleAction?.Id);
        Assert.Equal(1, r.Edited);
        Assert.Equal(2, r.Same);
    }

    [Fact]
    public void 減った行は数えて_引き継ぎ先は無い()
    {
        var doc = Opened(
            "[00:01:00]あいう[00:02:00]",
            "[00:03:00]かきく[00:04:00]",
            "",
            "[00:05:00]さしす[00:06:00]",
            "[00:07:00]たちつ[00:08:00]");
        var fresh = Doc(
            "[00:01:00]あいう[00:02:00]",
            "",
            "[00:05:00]さしす[00:06:00]");
        var r = LyricsReload.Apply(new[] { doc }, fresh);

        Assert.Equal("あいう//さしす", Texts(r.Documents[0]));
        Assert.Equal(2, r.Removed);
        Assert.Null(r.Find(0, 1));
        Assert.Equal((0, 2), r.Find(0, 3));
        Assert.False(r.Find(0, 4).HasValue);
    }

    [Fact]
    public void 空行を足して行の数がずれても_歌詞の行どうしを対応させる()
    {
        var doc = Opened(
            "[00:01:00]あいう[00:02:00]",
            "[00:03:00]かきく[00:04:00]");
        doc.Lines[1].FontSetName = "（麻衣）";
        var fresh = Doc(
            "[00:01:00]あいう[00:02:00]",
            "",
            "[00:03:00]かきこ[00:04:00]");
        var r = LyricsReload.Apply(new[] { doc }, fresh);

        Assert.Equal("（麻衣）", r.Documents[0].Lines[2].FontSetName);
        Assert.Equal(1, r.Edited);
        Assert.Equal(0, r.Added); // 空行は数えない
    }

    [Fact]
    public void 文字ごとのフォントと0秒より前の時刻を引き継ぐ()
    {
        var doc = Opened(
            "[00:00:00]（花火）あいう[00:02:00]",
            "[00:03:00]かきく[00:04:00]");
        doc.Lines[0].Chars[0].TimeCs = -50; // アイコンの開始が 0 秒より前（ファイルには 0 秒で書いた）
        CharFontOperations.SetRange(doc.Lines[1], 1, 2, "（麻衣）");

        var fresh = Doc(
            "[00:00:00]（花火）あいう[00:02:00]",
            "[00:03:20]かきく[00:04:00]");
        var r = LyricsReload.Apply(new[] { doc }, fresh);

        Assert.Equal(-50, r.Documents[0].Lines[0].Chars[0].TimeCs);
        var fonts = CharFontOperations.DisplayUnits(r.Documents[0].Lines[1]).Select(c => c.FontSetName ?? "-");
        Assert.Equal("-|（麻衣）|（麻衣）", string.Join("|", fonts));
    }

    [Fact]
    public void ほかのアプリで直した0秒のタグは0秒より前に戻さない()
    {
        var doc = Opened("[00:00:00]あいう[00:02:00]");
        doc.Lines[0].Chars[0].TimeCs = -50;
        var fresh = Doc("[00:00:30]あいう[00:02:00]");
        var r = LyricsReload.Apply(new[] { doc }, fresh);
        Assert.Equal(30, r.Documents[0].Lines[0].Chars[0].TimeCs);
    }

    [Fact]
    public void 絵文字の定義は新しいものにし_パレットの位置は今のものを保つ()
    {
        var doc = Opened("[00:01:00]あいう[00:02:00]");
        doc.EmojiEntries.Add(new EmojiEntry { ReplaceChar = "（花火）", ImageBefore = "a.png", Slot = 7 });
        var fresh = Doc("@Emoji=（花火）,b.png", "@Emoji=（麻衣）,c.png", "[00:01:00]あいう[00:02:00]");
        var r = LyricsReload.Apply(new[] { doc }, fresh);

        var entries = r.Documents[0].EmojiEntries;
        Assert.Equal(2, entries.Count);
        Assert.Equal("b.png", entries.Single(e => e.ReplaceChar == "（花火）").ImageBefore);
        Assert.Equal(7, entries.Single(e => e.ReplaceChar == "（花火）").Slot);
        Assert.Null(entries.Single(e => e.ReplaceChar == "（麻衣）").Slot);
        Assert.False(r.LinesChanged);
    }
}
