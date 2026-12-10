using NicoKaraPrep.Core.Model;

namespace NicoKaraPrep.App.ViewModels;

/// <summary>
/// レイアウト設定の操作と一緒に書いた、ページへのレイアウトの指定（字幕のプレビュー・見本の Ctrl＋ドラッグで作った新しいレイアウトを
/// ページに指定したもの）。書いたタブごとに、そのとき積んだ歌詞の 元に戻す の記録を覚え、レイアウト設定の操作を戻す・やり直すときに、
/// そのタブの歌詞も一緒に戻す・やり直す（そのあとにそのタブの歌詞を変えていて、覚えた記録がいちばん上でなければ、そのタブは戻さない）。
/// </summary>
public sealed class LinkedPageWrites
{
    /// <summary>書いたタブと、次に戻す（やり直す）ときにいちばん上にあるはずの記録。</summary>
    private readonly List<(TabState Tab, LyricsDocument Top)> _tabs = new();

    /// <summary>書いたタブが無いか。</summary>
    public bool IsEmpty => _tabs.Count == 0;

    /// <summary>書いたタブの数。</summary>
    public int Count => _tabs.Count;

    /// <summary>ページへ書いた直後に呼ぶ（そのタブの 元に戻す の履歴のいちばん上を覚える）。</summary>
    public void Add(TabState tab)
    {
        if (tab.UndoStack.Count > 0) _tabs.Add((tab, tab.UndoStack[^1]));
    }

    /// <summary>どのタブも、書いたときの記録が 元に戻す の履歴のいちばん上のままか（そのあとに歌詞を変えていないか）。</summary>
    public bool CanUndo => _tabs.All(t => t.Tab.UndoStack.Count > 0 && ReferenceEquals(t.Tab.UndoStack[^1], t.Top));

    /// <summary>どのタブも、戻したときの記録がやり直しの履歴のいちばん上のままか。</summary>
    public bool CanRedo => _tabs.All(t => t.Tab.RedoStack.Count > 0 && ReferenceEquals(t.Tab.RedoStack[^1], t.Top));

    /// <summary>書いたタブの歌詞を戻す（戻せたタブの数を返す）。戻したタブは、次はやり直しの履歴のいちばん上を覚える。</summary>
    public int Undo(MainViewModel main)
    {
        int count = 0;
        for (int i = 0; i < _tabs.Count; i++)
        {
            var (tab, top) = _tabs[i];
            if (!main.UndoTabIf(tab, top)) continue;
            _tabs[i] = (tab, tab.RedoStack[^1]);
            count++;
        }
        return count;
    }

    /// <summary>戻したタブの歌詞をやり直す（やり直せたタブの数を返す）。やり直したタブは、次は 元に戻す の履歴のいちばん上を覚える。</summary>
    public int Redo(MainViewModel main)
    {
        int count = 0;
        for (int i = 0; i < _tabs.Count; i++)
        {
            var (tab, top) = _tabs[i];
            if (!main.RedoTabIf(tab, top)) continue;
            _tabs[i] = (tab, tab.UndoStack[^1]);
            count++;
        }
        return count;
    }
}
