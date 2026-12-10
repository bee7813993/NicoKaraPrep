using NicoKaraPrep.Core.Model;

namespace NicoKaraPrep.Core.Tests;

/// <summary>行リストの行の入れ物を使い回すための、新旧の行の対応（RowReuse.Map）。</summary>
public class RowReuseTests
{
    private static string[] Keys(string s) => s.Length == 0 ? Array.Empty<string>() : s.Split(',');

    private static string Map(string oldKeys, string newKeys) => string.Join(",", RowReuse.Map(Keys(oldKeys), Keys(newKeys)));

    [Theory]
    // 同じ
    [InlineData("a,b,c", "a,b,c", "0,1,2")]
    // 空行を挿入（新しい行は -1）
    [InlineData("a,b,c", "a,b,,c", "0,1,-1,2")]
    // 離れた 2 行を削除
    [InlineData("a,b,c,d,e,f", "a,c,d,f", "0,2,3,5")]
    // 書き換え（同じ位置の行を使い回す）
    [InlineData("a,b,c", "a,B,c", "0,1,2")]
    // 行の分割（前半に元の行、後半は新しい行）
    [InlineData("a,XY,c", "a,X,Y,c", "0,1,-1,2")]
    // 次の行との結合（結合した行に前の行、後ろの行は捨てる）
    [InlineData("a,X,Y,c", "a,XY,c", "0,1,3")]
    // 空行がいくつもあるとき（同じ文字の行）も、順を保って対応させる
    [InlineData("a,,b,,c,,d", "a,,b,,d", "0,1,2,3,6")]
    // 先頭・末尾の変更
    [InlineData("a,b,c", "z,a,b,c", "-1,0,1,2")]
    [InlineData("a,b,c", "a,b", "0,1")]
    // 空から・空へ
    [InlineData("", "a,b", "-1,-1")]
    [InlineData("a,b", "", "")]
    public void 新しい行に使い回す古い行(string oldKeys, string newKeys, string expected)
    {
        Assert.Equal(expected, Map(oldKeys, newKeys));
    }

    [Fact]
    public void 対応は古い行の順を保ち_同じ古い行を2回使わない()
    {
        var rnd = new Random(1);
        for (int round = 0; round < 200; round++)
        {
            var oldKeys = Enumerable.Range(0, rnd.Next(0, 30)).Select(_ => ((char)('a' + rnd.Next(5))).ToString()).ToList();
            var newKeys = Enumerable.Range(0, rnd.Next(0, 30)).Select(_ => ((char)('a' + rnd.Next(5))).ToString()).ToList();
            var map = RowReuse.Map(oldKeys, newKeys);
            Assert.Equal(newKeys.Count, map.Length);
            int last = -1;
            foreach (int o in map.Where(o => o >= 0))
            {
                Assert.True(o > last, $"順が崩れた: {string.Join(",", map)}");
                Assert.True(o < oldKeys.Count);
                last = o;
            }
        }
    }
}
