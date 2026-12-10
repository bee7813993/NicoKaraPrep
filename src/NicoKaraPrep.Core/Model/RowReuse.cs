namespace NicoKaraPrep.Core.Model;

/// <summary>
/// 行リストの行の入れ物を、編集・元に戻すのあとも使い回すための、新旧の行の対応（行の文字で突き合わせる）。
/// 入れ物を使い回すと、行リストの表示位置と選択が保たれる（全部作り直すと先頭へ戻り、選択も外れる）。
/// </summary>
public static class RowReuse
{
    /// <summary>突き合わせの表の大きさの上限（前後の同じ行を除いた残りの行の数の積。超えたら、あいだの行は前から順に対応させるだけにする）。</summary>
    private const long MaxTable = 4_000_000;

    /// <summary>
    /// 新しい並び <paramref name="newKeys"/> の各行に、使い回す古い行の番号（<paramref name="oldKeys"/> の添字。無ければ -1）を返す。
    /// 同じ文字の行を、前後の順を保って最も多く対応させ（前後の同じ行を除いた残りで最長共通部分列）、対応しなかった古い行と新しい行は、
    /// 対応した行のあいだごとに前から順に対応させる（書き換えた行も、同じあいだにあれば使い回す）。対応は古い行の順を保つ。
    /// </summary>
    public static int[] Map(IReadOnlyList<string> oldKeys, IReadOnlyList<string> newKeys)
    {
        int n = oldKeys.Count, m = newKeys.Count;
        var map = new int[m];
        Array.Fill(map, -1);

        int pre = 0;
        while (pre < n && pre < m && oldKeys[pre] == newKeys[pre])
        {
            map[pre] = pre;
            pre++;
        }
        int suf = 0;
        while (suf < n - pre && suf < m - pre && oldKeys[n - 1 - suf] == newKeys[m - 1 - suf])
        {
            map[m - 1 - suf] = n - 1 - suf;
            suf++;
        }

        // あいだの行: 同じ文字の行を最長共通部分列で対応させる
        int on = n - pre - suf, nn = m - pre - suf;
        var anchors = new List<(int Old, int New)> { (pre - 1, pre - 1) };
        if (on > 0 && nn > 0 && (long)(on + 1) * (nn + 1) <= MaxTable)
        {
            var dp = new int[on + 1, nn + 1];
            for (int i = on - 1; i >= 0; i--)
            {
                for (int j = nn - 1; j >= 0; j--)
                {
                    dp[i, j] = oldKeys[pre + i] == newKeys[pre + j] ? dp[i + 1, j + 1] + 1 : Math.Max(dp[i + 1, j], dp[i, j + 1]);
                }
            }
            int a = 0, b = 0;
            while (a < on && b < nn)
            {
                if (oldKeys[pre + a] == newKeys[pre + b])
                {
                    anchors.Add((pre + a, pre + b));
                    map[pre + b] = pre + a;
                    a++;
                    b++;
                }
                else if (dp[a + 1, b] >= dp[a, b + 1])
                {
                    a++;
                }
                else
                {
                    b++;
                }
            }
        }
        anchors.Add((n - suf, m - suf));

        // 対応した行のあいだに残った古い行と新しい行を、前から順に対応させる（書き換えた行など）
        for (int k = 0; k + 1 < anchors.Count; k++)
        {
            var (o1, n1) = anchors[k];
            var (o2, n2) = anchors[k + 1];
            int count = Math.Min(o2 - o1 - 1, n2 - n1 - 1);
            for (int t = 0; t < count; t++) map[n1 + 1 + t] = o1 + 1 + t;
        }
        return map;
    }
}
