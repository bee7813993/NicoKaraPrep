using CommunityToolkit.Mvvm.ComponentModel;
using NicoKaraPrep.Core.Formats;
using NicoKaraPrep.Core.Model;
using NicoKaraPrep.Core.Validation;

namespace NicoKaraPrep.App.ViewModels;

/// <summary>行リストの 1 行分。</summary>
public partial class LineViewModel : ObservableObject
{
    public LineViewModel(LyricsLine model, int index)
    {
        Model = model;
        Index = index;
    }

    public LyricsLine Model { get; private set; }

    [ObservableProperty]
    private int index;

    /// <summary>行リストで選択中かどうか（チェックボックス表示用。ListView の選択と同期）。</summary>
    [ObservableProperty]
    private bool isSelected;

    public string IndexText => (Index + 1).ToString();

    /// <summary>行頭タイムタグ表示。</summary>
    public string TimeText
    {
        get
        {
            int? t = Model.GetFirstTimeCs();
            return t is int cs ? TimeTag.FormatSigned(cs).Trim('[', ']') : "";
        }
    }

    /// <summary>行末（終了）タイムタグ表示。</summary>
    public string EndTimeText
    {
        get
        {
            int? t = Model.GetLastTimeCs();
            return t is int cs ? TimeTag.FormatSigned(cs).Trim('[', ']') : "";
        }
    }

    /// <summary>歌い出しの文字の大きさ（0 秒より前の「-00:01:00」は 1 文字長いので、欄の幅に収まるよう小さくする）。</summary>
    public double TimeFontSize => Model.GetFirstTimeCs() < 0 ? 12 : 14;

    /// <summary>歌い終わりの文字の大きさ（<see cref="TimeFontSize"/> と同じ）。</summary>
    public double EndTimeFontSize => Model.GetLastTimeCs() < 0 ? 12 : 14;

    // ------------------------------------------------ 表示時刻（行リストの時刻の下の段）

    private int? _showBeginMs;
    private int? _showEndMs;

    /// <summary>最後に出した表示時刻と、行に持たせた値・出どころ（変わらなければ表示を作り直さない）。</summary>
    private (int? Begin, int? End, int? BeginCs, ShowTimeOrigin BeginOrigin, int? EndCs, ShowTimeOrigin EndOrigin)? _shownShowTimes;

    /// <summary>
    /// 表示時刻（ms。ニコカラメーカーで行を出す・消す時刻。書き出し・字幕のプレビュー・行設定の説明と同じ計算）を入れる。
    /// <see cref="MainViewModel.UpdateLineFonts"/> が入れる（決まらない行は null）。
    /// </summary>
    public void SetShowTimes(int? beginMs, int? endMs)
    {
        var now = (beginMs, endMs, Model.ShowBeginCs, Model.ShowBeginOrigin, Model.ShowEndCs, Model.ShowEndOrigin);
        if (_shownShowTimes is { } shown && shown.Equals(now)) return;
        _shownShowTimes = now;
        _showBeginMs = beginMs;
        _showEndMs = endMs;
        OnPropertyChanged(nameof(ShowBeginText));
        OnPropertyChanged(nameof(ShowEndText));
        RaiseShowTimeLooks();
    }

    /// <summary>表示開始（行リストの歌い出しの下の段。10ms 単位に四捨五入。行設定の薄字・説明と同じ）。</summary>
    public string ShowBeginText => _showBeginMs is int ms ? FormatShowTime(ms) : "";

    /// <summary>表示終了（行リストの歌い終わりの下の段）。</summary>
    public string ShowEndText => _showEndMs is int ms ? FormatShowTime(ms) : "";

    /// <summary>表示開始の文字色（チェックで表示開始の側に問題があればその色、手で指定した値は ✎ と同じ色、ほかは薄く）。</summary>
    public Microsoft.UI.Xaml.Media.Brush? ShowBeginBrush => ShowTimeBrush(_startTimeSeverity, Model.HasManualShowBegin);

    /// <summary>表示終了の文字色。</summary>
    public Microsoft.UI.Xaml.Media.Brush? ShowEndBrush => ShowTimeBrush(_endTimeSeverity, Model.HasManualShowEnd);

    /// <summary>表示開始の説明（値の出どころを添える）。表示時刻が決まらない行は null（説明を出さない）。</summary>
    public string? ShowBeginToolTip => _showBeginMs is int ms
        ? $"表示開始 {FormatShowTime(ms)}（{MainViewModel.ShowTimeOriginName(Model.ShowBeginCs, Model.ShowBeginOrigin)}）: ニコカラメーカーで行が出る時刻です（書き出し・字幕のプレビューと同じ）。" +
          "手で指定した値は ✎ と同じ色、チェックで問題があれば警告・エラーの色になります。ダブルクリックで、下の行設定の表示開始を直せます"
        : null;

    /// <summary>表示終了の説明。</summary>
    public string? ShowEndToolTip => _showEndMs is int ms
        ? $"表示終了 {FormatShowTime(ms)}（{MainViewModel.ShowTimeOriginName(Model.ShowEndCs, Model.ShowEndOrigin)}）: ニコカラメーカーで行が消える時刻です（書き出し・字幕のプレビューと同じ）。" +
          "手で指定した値は ✎ と同じ色、チェックで問題があれば警告・エラーの色になります。ダブルクリックで、下の行設定の表示終了を直せます"
        : null;

    private static string FormatShowTime(int ms) => TimeTag.FormatSigned(N3ShowTimeAdjuster.ToCs(ms)).Trim('[', ']');

    private static Microsoft.UI.Xaml.Media.Brush? ShowTimeBrush(IssueSeverity? severity, bool manual) => severity switch
    {
        IssueSeverity.Error => ErrorTimeBrush,
        IssueSeverity.Warning => WarningTimeBrush,
        _ => (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources[manual ? "AccentTextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush"],
    };

    /// <summary>表示時刻の色と説明を出し直す（チェックの結果・手で指定した値が変わったとき）。</summary>
    private void RaiseShowTimeLooks()
    {
        OnPropertyChanged(nameof(ShowBeginBrush));
        OnPropertyChanged(nameof(ShowEndBrush));
        OnPropertyChanged(nameof(ShowBeginToolTip));
        OnPropertyChanged(nameof(ShowEndToolTip));
    }

    // 横幅の判定（横幅の欄のツールチップに画面の横幅・左右余白を出す）
    private LineWidthResult? _widthResult;

    /// <summary>横幅の判定（チェックのたびに更新する。空行・測れない行は null。MCP の行の一覧に出す）。</summary>
    public LineWidthResult? WidthResult => _widthResult;

    /// <summary>横幅の欄のツールチップ。</summary>
    public string WidthToolTip =>
        "横幅 px（字幕のプレビューと同じ並べ方で、この行に当たるフォント設定で測った幅）と、" +
        "ページのレイアウト設定の左右余白を除いた幅に対する使用率。90% 超はオレンジで予告"
        + (_widthResult is { } r ? $"\n画面 {r.ScreenWidthPx}px・左右余白 {r.SideMarginPx:F0}px（余白を除いた幅 {r.UsableWidthPx:F0}px）" : "");

    /// <summary>この行に当たるフォント設定（n3proj の書き出しと同じ決め方。チェックのたびに更新する）。</summary>
    [ObservableProperty]
    private LineFontDisplay appliedFont = LineFontDisplay.None;

    /// <summary>この行のページのレイアウト設定名（手動指定なら先頭に ✎。チェックのたびに更新する）。表示時刻が決まらない行は空。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLayoutText))]
    private string layoutText = "";

    /// <summary>レイアウトの決まり方の説明（ツールチップ）。</summary>
    [ObservableProperty]
    private string layoutToolTip = "";

    public bool HasLayoutText => LayoutText.Length > 0;

    /// <summary>
    /// この行の字幕アクション（行リストの「字幕アクション」の列。手で指定した行は先頭に ✎、指定の無い行は曲の既定の名前）。空行は空。
    /// <see cref="MainViewModel.UpdateLineActions"/> で作り直す。
    /// </summary>
    [ObservableProperty]
    private string actionText = "";

    /// <summary>字幕アクションの中身と決まり方の説明（ツールチップ）。</summary>
    [ObservableProperty]
    private string actionToolTip = "";

    /// <summary>この行に字幕アクションを手で指定しているか（強調の色で出す）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionBrush))]
    private bool isManualAction;

    /// <summary>字幕アクションの列の文字の色（手で指定した行は強調の色、曲の既定のままの行は薄い色。表示時刻の手動指定と同じ）。</summary>
    public Microsoft.UI.Xaml.Media.Brush ActionBrush =>
        (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources[IsManualAction ? "AccentTextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush"];

    /// <summary>歌詞を字幕の見た目で描く材料（null なら文字のまま表示する）。チェックのたびに更新する。</summary>
    public Services.Subtitles.LineRenderSource? RenderSource { get; private set; }

    /// <summary>歌詞を字幕の見た目で描くか。</summary>
    public bool ShowStyledText => RenderSource is not null;

    /// <summary>歌詞を文字のまま表示するか。</summary>
    public bool ShowPlainText => RenderSource is null;

    /// <summary>字幕の見た目で描く材料を設定する（描く内容が同じなら何もしない）。</summary>
    public void SetRenderSource(Services.Subtitles.LineRenderSource? source)
    {
        if (source is null ? RenderSource is null : RenderSource is not null && RenderSource.Key == source.Key && ReferenceEquals(RenderSource.Line, source.Line)) return;
        bool styledChanged = (source is null) != (RenderSource is null);
        RenderSource = source;
        OnPropertyChanged(nameof(RenderSource));
        if (styledChanged)
        {
            OnPropertyChanged(nameof(ShowStyledText));
            OnPropertyChanged(nameof(ShowPlainText));
        }
    }

    /// <summary>行リストで選んでいる文字（<see cref="LyricsLine.Chars"/> の添字の範囲、両端を含む）。無ければ null。</summary>
    [ObservableProperty]
    private (int Start, int End)? charSelection;

    /// <summary>表示テキスト（空行は視認用の記号。タグだけが残った行は注意書きを出す）。</summary>
    public string DisplayText
    {
        get
        {
            if (Model.IsEmpty) return "── ページ区切り ──";
            string text = Model.GetDisplayText();
            return text.Length == 0 ? "（タグのみの行 ─ ページ区切りにはなりません）" : text;
        }
    }

    public bool Exported
    {
        get => Model.Exported;
        set
        {
            if (Model.Exported == value) return;
            Model.Exported = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Opacity));
            OnPropertyChanged(nameof(ExportedMark));
        }
    }

    public string ExportedMark => Model.Exported ? "✓" : "";

    /// <summary>ニコカラメーカー用の手動指定（表示時刻・フォント・レイアウト・文字の大きさ・字幕アクション）がある行の印。</summary>
    public string OverrideMark => Model.HasManualN3Overrides ? "✎" : ""; // 手で指定したものだけ（読み込んだ表示時刻・自動調整の値は付けない）

    public void RaiseOverrideMark()
    {
        OnPropertyChanged(nameof(OverrideMark));
        RaiseShowTimeLooks(); // 手で指定した表示時刻の色・説明
    }

    public double Opacity => Model.Exported ? 0.45 : 1.0;

    /// <summary>テキスト編集モード形式の生テキスト（行エディタ用）。</summary>
    public string RawText => TextEditModeFormat.WriteLyricLine(Model);

    // ------------------------------------------------------------ 検証結果

    [ObservableProperty]
    private string widthText = "";

    /// <summary>横幅チェックの結果記号（"" / ⚠ / ⛔）。</summary>
    [ObservableProperty]
    private string widthGlyph = "";

    /// <summary>同時歌唱などの重なり情報（正常ケースの目印）。</summary>
    [ObservableProperty]
    private string overlapGlyph = "";

    /// <summary>横幅チェックの重要度（挿入ビューの行情報欄の色分け用）。</summary>
    public IssueSeverity? WidthSeverity { get; private set; }

    /// <summary>有効幅（マージン除き）に対する使用率 %（挿入ビューの行情報欄の色分け用）。</summary>
    public double WidthUsagePercent { get; private set; }

    public void SetWidthResult(LineWidthResult? result)
    {
        if (result is null || Model.IsEmpty) result = null;
        if (!Equals(_widthResult, result))
        {
            _widthResult = result;
            OnPropertyChanged(nameof(WidthToolTip));
        }
        if (result is null)
        {
            WidthText = "";
            WidthGlyph = "";
            WidthSeverity = null;
            WidthUsagePercent = 0;
            OnPropertyChanged(nameof(WidthBrush));
            return;
        }
        WidthText = $"{result.WidthPx:F0}px {result.UsagePercent:F0}%";
        WidthSeverity = result.Severity;
        WidthUsagePercent = result.UsagePercent;
        WidthGlyph = result.Severity switch
        {
            IssueSeverity.Error => "⛔",
            IssueSeverity.Warning => "⚠",
            _ => "",
        };
        OnPropertyChanged(nameof(WidthBrush));
    }

    /// <summary>
    /// 横幅セルの文字色。マージン不足・はみ出しは重要度の色、
    /// それ以外でも使用率 90% 超は警告色で予告（挿入ビューの行情報欄と同じ規則）。
    /// </summary>
    public Microsoft.UI.Xaml.Media.Brush WidthBrush =>
        WidthSeverity switch
        {
            IssueSeverity.Error => ErrorTimeBrush,
            IssueSeverity.Warning => WarningTimeBrush,
            _ => WidthUsagePercent > 90
                ? WarningTimeBrush
                : (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources["TextFillColorSecondaryBrush"],
        };

    public void SetOverlapInfo(bool overlapped) => OverlapGlyph = overlapped ? "♪" : "";

    // ------------------------------------------------ 行の強調表示（再生追従・チェック結果）

    private static readonly Microsoft.UI.Xaml.Media.Brush TransparentBrush =
        new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);

    private static readonly Microsoft.UI.Xaml.Media.Brush CurrentLineBrush =
        new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0x30, 0x00, 0x99, 0xFF));

    private static readonly Microsoft.UI.Xaml.Media.Brush ErrorRowBrush =
        new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0x2C, 0xE8, 0x11, 0x23));

    private static readonly Microsoft.UI.Xaml.Media.Brush WarningRowBrush =
        new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0x26, 0xFF, 0xB9, 0x00));

    internal static readonly Microsoft.UI.Xaml.Media.Brush ErrorTimeBrush =
        new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0xE8, 0x11, 0x23));

    internal static readonly Microsoft.UI.Xaml.Media.Brush WarningTimeBrush =
        new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0xC8, 0x7A, 0x00));

    private bool _isCurrent;
    private IssueSeverity? _rowSeverity;
    private IssueSeverity? _startTimeSeverity;
    private IssueSeverity? _endTimeSeverity;

    /// <summary>行全体のチェックの重要度（背景色の元。ページ衝突・表示時刻・横幅のいちばん高いもの。MCP の行の一覧に出す）。</summary>
    public IssueSeverity? RowSeverity => _rowSeverity;

    /// <summary>ページ衝突・表示時刻のチェックの重要度（開始時間側。挿入ビューの行情報欄の色分け用）。</summary>
    public IssueSeverity? StartTimeSeverity => _startTimeSeverity;

    /// <summary>ページ衝突・表示時刻のチェックの重要度（終了時間側。挿入ビューの行情報欄の色分け用）。</summary>
    public IssueSeverity? EndTimeSeverity => _endTimeSeverity;

    /// <summary>再生位置がこの行にあるとき true。</summary>
    public bool IsCurrent
    {
        get => _isCurrent;
        set
        {
            if (_isCurrent == value) return;
            _isCurrent = value;
            OnPropertyChanged(nameof(RowBrush));
        }
    }

    /// <summary>行の背景色（再生中 > エラー > 警告 > 透明）。</summary>
    public Microsoft.UI.Xaml.Media.Brush RowBrush =>
        _isCurrent ? CurrentLineBrush
        : _rowSeverity switch
        {
            IssueSeverity.Error => ErrorRowBrush,
            IssueSeverity.Warning => WarningRowBrush,
            _ => TransparentBrush,
        };

    /// <summary>開始時間セルの文字色（ページ衝突の対象なら強調）。</summary>
    public Microsoft.UI.Xaml.Media.Brush? StartTimeBrush => _startTimeSeverity switch
    {
        IssueSeverity.Error => ErrorTimeBrush,
        IssueSeverity.Warning => WarningTimeBrush,
        _ => (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources["TextFillColorPrimaryBrush"],
    };

    /// <summary>終了時間セルの文字色（ページ衝突の対象なら強調）。</summary>
    public Microsoft.UI.Xaml.Media.Brush? EndTimeBrush => _endTimeSeverity switch
    {
        IssueSeverity.Error => ErrorTimeBrush,
        IssueSeverity.Warning => WarningTimeBrush,
        _ => (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources["TextFillColorSecondaryBrush"],
    };

    /// <summary>チェック結果の強調をすべて解除する（再チェックの前に呼ぶ）。</summary>
    public void ResetIssueMarks()
    {
        _rowSeverity = null;
        _startTimeSeverity = null;
        _endTimeSeverity = null;
        RaiseIssueMarks();
    }

    /// <summary>行全体の背景色に反映する重要度を設定（高い方を維持）。</summary>
    public void SetRowIssue(IssueSeverity severity)
    {
        if (_rowSeverity is null || severity > _rowSeverity)
        {
            _rowSeverity = severity;
            OnPropertyChanged(nameof(RowBrush));
        }
    }

    /// <summary>開始時間セルを強調（ページ衝突・表示時刻のチェックで「次行の表示開始」側）。</summary>
    public void MarkStartTimeIssue(IssueSeverity severity)
    {
        if (_startTimeSeverity is null || severity > _startTimeSeverity)
        {
            _startTimeSeverity = severity;
            OnPropertyChanged(nameof(StartTimeBrush));
            OnPropertyChanged(nameof(ShowBeginBrush));
        }
    }

    /// <summary>終了時間セルを強調（ページ衝突・表示時刻のチェックで「前行の表示終了」側）。</summary>
    public void MarkEndTimeIssue(IssueSeverity severity)
    {
        if (_endTimeSeverity is null || severity > _endTimeSeverity)
        {
            _endTimeSeverity = severity;
            OnPropertyChanged(nameof(EndTimeBrush));
            OnPropertyChanged(nameof(ShowEndBrush));
        }
    }

    private void RaiseIssueMarks()
    {
        OnPropertyChanged(nameof(RowBrush));
        OnPropertyChanged(nameof(StartTimeBrush));
        OnPropertyChanged(nameof(EndTimeBrush));
        OnPropertyChanged(nameof(ShowBeginBrush));
        OnPropertyChanged(nameof(ShowEndBrush));
    }

    /// <summary>モデル差し替え（行エディタからの適用時）。エクスポート済みの印と行の設定（<see cref="LyricsLine.CopyLineSettingsFrom"/>）は元の行から引き継ぐ。</summary>
    public void ReplaceModel(LyricsLine newModel)
    {
        newModel.Exported = Model.Exported;
        newModel.CopyLineSettingsFrom(Model);
        Model = newModel;
        RaiseAllChanged();
    }

    /// <summary>
    /// 元に戻す・やり直しで、この行の入れ物を使い回して中身の行を <paramref name="model"/> に差し替える（行リストの表示位置・選択を保つため。
    /// <see cref="MainViewModel"/> の RebuildLines）。歌詞が変わった行は、字幕の見た目の描画を次のチェックで作り直すまで文字のまま出す
    /// （古い歌詞の絵を出さないように）。表示時刻・フォント・レイアウトの表示は、次のチェック（UpdateLineFonts）で出し直す。
    /// </summary>
    public void Rebind(LyricsLine model, int index)
    {
        if (ReferenceEquals(Model, model) && Index == index) return;
        bool textChanged = RawText != TextEditModeFormat.WriteLyricLine(model);
        Model = model;
        Index = index;
        _shownShowTimes = null;
        if (textChanged) SetRenderSource(null);
        RaiseAllChanged();
        RaiseShowTimeLooks();
    }

    public void RaiseAllChanged()
    {
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(EndTimeText));
        OnPropertyChanged(nameof(TimeFontSize));
        OnPropertyChanged(nameof(EndTimeFontSize));
        OnPropertyChanged(nameof(DisplayText));
        OnPropertyChanged(nameof(RawText));
        OnPropertyChanged(nameof(Exported));
        OnPropertyChanged(nameof(ExportedMark));
        OnPropertyChanged(nameof(OverrideMark));
        OnPropertyChanged(nameof(Opacity));
        OnPropertyChanged(nameof(IndexText));
    }
}
