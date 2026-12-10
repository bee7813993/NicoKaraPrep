using System.Text.Json.Nodes;
using NicoKaraPrep.Core.Formats;
using NicoKaraPrep.Core.Model;

namespace NicoKaraPrep.Core.Tests;

/// <summary>
/// ページへのレイアウトの指定だけを戻す・やり直すときに、行を作り直さずに済むかの判定（LyricsDocument.SameExceptLayoutNames）と、
/// 指定だけの書き戻し（CopyLayoutNamesFrom）。
/// </summary>
public class LyricsDocumentLayoutNamesTests
{
    private static LyricsDocument Doc() => LrcFormat.Parse(string.Join("\r\n",
        "[00:01:00]あ[00:01:50]い[00:02:00]",
        "[00:03:00]う[00:03:50]え[00:04:00]",
        "",
        "[00:05:00]お[00:05:50]か[00:06:00]"));

    [Fact]
    public void レイアウトの指定だけ違えば同じとみなし_書き戻せる()
    {
        var before = Doc();
        var after = before.Clone();
        after.Lines[0].LayoutName = "下寄せ2行 2";
        after.Lines[1].LayoutName = "下寄せ2行 2";

        Assert.True(after.SameExceptLayoutNames(before));
        Assert.True(before.SameExceptLayoutNames(after));

        after.CopyLayoutNamesFrom(before);
        Assert.All(after.Lines, l => Assert.Null(l.LayoutName));
        before.CopyLayoutNamesFrom(Doc());
        Assert.True(after.SameExceptLayoutNames(before));
    }

    [Fact]
    public void 歌詞_タグ_行の設定_文字のフォント_行の数が違えば同じとみなさない()
    {
        var baseDoc = Doc();

        var text = baseDoc.Clone();
        text.Lines[0].Chars[0].Text = "か";
        Assert.False(text.SameExceptLayoutNames(baseDoc));

        var tag = baseDoc.Clone();
        tag.Lines[1].Chars[1].TimeCs = 360;
        Assert.False(tag.SameExceptLayoutNames(baseDoc));

        var show = baseDoc.Clone();
        show.Lines[3].ShowBeginCs = 450;
        Assert.False(show.SameExceptLayoutNames(baseDoc));

        var font = baseDoc.Clone();
        font.Lines[0].FontSetName = "（ゆかり）";
        Assert.False(font.SameExceptLayoutNames(baseDoc));

        var charFont = baseDoc.Clone();
        charFont.Lines[0].Chars[1].FontSetName = "（あかり）";
        Assert.False(charFont.SameExceptLayoutNames(baseDoc));

        var action = baseDoc.Clone();
        action.Lines[0].SubtitleAction = new N3SubtitleAction("SHINTA.LineFadeIn", new JsonObject());
        Assert.False(action.SameExceptLayoutNames(baseDoc));

        var size = baseDoc.Clone();
        size.Lines[0].FontSizeDelta = 4;
        Assert.False(size.SameExceptLayoutNames(baseDoc));

        var lines = baseDoc.Clone();
        lines.Lines.RemoveAt(2);
        Assert.False(lines.SameExceptLayoutNames(baseDoc));
    }
}
