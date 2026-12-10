namespace NicoKaraPrep.Core.Project;

/// <summary>
/// ニコカラメーカー3 で保存された n3proj から自動で取り込む項目（<see cref="AppSettings.N3AutoImport"/>）。
/// 各項目は、n3proj の読み込み確認画面で最初からチェックが入るときだけ取り込む（書き出しのベースは今のベースが無いか同じプロジェクトのとき、
/// 動画は今の動画が無いときなど。表示時刻はニコカラメーカー3 で変わった行だけ）。
/// 既定は確認画面の既定と同じ（表示時刻の設定値とフォント設定は取り込まない）。
/// </summary>
public sealed class N3AutoImportItems
{
    /// <summary>字幕フォントと画面サイズ（確認画面の「字幕フォントと画面サイズを、既定にする」）。</summary>
    public bool CheckFont { get; set; } = true;

    /// <summary>実際の表示区間（ページ衝突チェックに使う）。</summary>
    public bool LineTimes { get; set; } = true;

    /// <summary>行の表示時刻（ニコカラメーカー3 で変わった行だけ、読み込んだ値として持たせる）。</summary>
    public bool LineShowTimes { get; set; } = true;

    /// <summary>ページのレイアウト（自動で選ぶものと違うページを、ページごとの手動指定に）。</summary>
    public bool PageLayouts { get; set; } = true;

    /// <summary>字幕アクション（曲の既定と行ごとの指定）。</summary>
    public bool LineActions { get; set; } = true;

    /// <summary>書き出しのベースにする（今のベースが無いか、同じプロジェクトのとき）。</summary>
    public bool ExportBase { get; set; } = true;

    /// <summary>アイコン（@Emoji。追加・置き換えになるもので、画像があるもの）。</summary>
    public bool Icons { get; set; } = true;

    /// <summary>背景素材の動画（今の動画が無いときだけ）。</summary>
    public bool Media { get; set; } = true;

    /// <summary>表示時刻の設定値（推定したワイプ前・ワイプ後・表示間隔。アプリ全体の設定が変わる）。</summary>
    public bool Timing { get; set; }

    /// <summary>フォント設定（アプリ共通のフォント設定へ。ページの文字の大きさのために書き出しで作ったものは除く）。</summary>
    public bool FontSets { get; set; }
}
