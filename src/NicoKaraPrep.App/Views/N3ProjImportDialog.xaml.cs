using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using NicoKaraPrep.App.Services;
using NicoKaraPrep.App.ViewModels;
using NicoKaraPrep.Core.Formats;
using NicoKaraPrep.Core.Model;

namespace NicoKaraPrep.App.Views;

/// <summary>読み込み確認画面の初期選択。</summary>
public enum N3ProjImportFocus
{
    /// <summary>チェック用の設定と書き出しのベース（従来の「設定を読み込み」と同じ）。</summary>
    Default,

    /// <summary>フォント設定だけ（フォント設定ビューの「取り込み > n3proj から...」から）。</summary>
    FontSets,
}

/// <summary>読み込み確認画面のフォント設定 1 行分。</summary>
public partial class N3ImportFontRow : ObservableObject
{
    public string Name { get; set; } = "";

    public string FontText { get; set; } = "";

    public string SizeText { get; set; } = "";

    public Brush AfterBrush { get; set; } = new SolidColorBrush(Colors.Transparent);

    public Brush BeforeBrush { get; set; } = new SolidColorBrush(Colors.Transparent);

    public string AfterTip { get; set; } = "";

    public string BeforeTip { get; set; } = "";

    /// <summary>取り込んだときの動作（追加 / 置き換え）。</summary>
    public string ActionText { get; set; } = "";

    [ObservableProperty]
    private bool isSelected = true;

    public static N3ImportFontRow From(N3FontSet f, bool exists) => new()
    {
        Name = f.Name,
        FontText = f.FontFamily.Length > 0 ? $"{f.FontFamily}{(f.FontFace.Length > 0 ? $"（{f.FontFace}）" : "")}" : "（フォント指定なし）",
        SizeText = f.SizePx > 0 ? $"{f.SizePx:0.#}px" : "",
        AfterBrush = N3BrushPreview.Create(f.Detail.Brushes[0]),
        BeforeBrush = N3BrushPreview.Create(f.Detail.Brushes[N3FontDetail.BeforeOffset]),
        AfterTip = N3BrushPreview.Describe("ワイプ後の文字", f.Detail.Brushes[0]),
        BeforeTip = N3BrushPreview.Describe("ワイプ前の文字", f.Detail.Brushes[N3FontDetail.BeforeOffset]),
        ActionText = exists ? "置き換え" : "追加",
    };

}

/// <summary>読み込み確認画面のアイコン 1 行分。</summary>
public partial class N3ImportIconRow : ObservableObject
{
    /// <summary>置き換える文字列。</summary>
    public string Name { get; set; } = "";

    public string FileText { get; set; } = "";

    public string PathTip { get; set; } = "";

    public string OptionsText { get; set; } = "";

    public ImageSource? Thumb { get; set; }

    public bool ImageExists { get; set; }

    public EmojiEntry Entry { get; set; } = new();

    [ObservableProperty]
    private string statusText = "";

    [ObservableProperty]
    private bool isSelected;

    public static N3ImportIconRow From(N3ProjIcon icon)
    {
        var e = icon.Entry;
        string before = Path.GetFileName(e.ImageBefore);
        string after = string.IsNullOrEmpty(e.ImageAfter) ? "" : Path.GetFileName(e.ImageAfter);
        ImageSource? thumb = null;
        if (icon.ImageExists)
        {
            try { thumb = new BitmapImage(new Uri(e.ImageBefore)) { DecodePixelHeight = 56 }; }
            catch (Exception) { thumb = null; }
        }
        return new N3ImportIconRow
        {
            Name = e.ReplaceChar,
            FileText = icon.ImageExists
                ? (after.Length > 0 ? $"{before} ／ {after}" : before)
                : $"⚠ 画像が見つかりません: {before}",
            PathTip = string.IsNullOrEmpty(e.ImageAfter) ? e.ImageBefore : $"{e.ImageBefore}\n{e.ImageAfter}",
            OptionsText = e.Options ?? "",
            Thumb = thumb,
            ImageExists = icon.ImageExists,
            Entry = e,
        };
    }
}


/// <summary>
/// ニコカラメーカー3 プロジェクトの読み込み確認画面。項目は「この曲に読み込む」（ほかの曲に影響しない）と
/// 「アプリ全体に取り込む」（ファイル > 設定・アプリ共通のパレットとフォント設定。ほかの曲にも効く）の 2 つの組に分け、
/// 1 項目 1 行（名前と取り込む中身の短い説明。長い説明は行のツールチップ）で出す。取り込むものが無い項目は行を出さず、
/// いちばん下にまとめて理由を出す。アイコンとフォント設定の一覧は「選ぶ」で開く。
/// </summary>
public sealed partial class N3ProjImportDialog : ContentDialog
{
    private readonly MainViewModel _vm;
    private readonly N3ProjImportPreview _preview;

    /// <summary>取り込むものが無い項目（「名前（理由）」）。いちばん下にまとめて出す。</summary>
    private readonly List<string> _nothing = new();

    /// <summary>画面を作り終えたか（作っている間の一覧の変更では、まとめのチェックを動かさない）。</summary>
    private bool _ready;

    /// <summary>一覧の選択をまとめて変えている間（1 件ごとに、まとめのチェックを合わせない）。</summary>
    private bool _bulk;

    public ObservableCollection<N3ImportFontRow> FontRows { get; } = new();

    public ObservableCollection<N3ImportIconRow> IconRows { get; } = new();

    /// <summary>「読み込む」で確定した取り込み項目。</summary>
    public N3ProjImportChoices Result { get; private set; } = new();

    public N3ProjImportDialog(MainViewModel vm, N3ProjImportPreview preview, N3ProjImportFocus focus)
    {
        _vm = vm;
        _preview = preview;

        var existing = new HashSet<string>(vm.Settings.N3FontSets.Select(f => f.Name));
        var projectNames = new HashSet<string>(preview.FontSets.Select(f => f.Name));
        foreach (var f in preview.FontSets.Where(f => f.Name.Length > 0))
        {
            var row = N3ImportFontRow.From(f, existing.Contains(f.Name));
            // ページの文字の大きさのために書き出しで作ったフォント設定（「（麻衣）+4」など）は、最初は選ばない（書き出すたびに作り直すため）
            if (N3PageFontSize.IsDerivedName(f.Name, projectNames)) row.IsSelected = false;
            row.PropertyChanged += OnFontRowChanged;
            FontRows.Add(row);
        }

        foreach (var icon in preview.Icons)
        {
            var row = N3ImportIconRow.From(icon);
            row.PropertyChanged += OnIconRowChanged;
            IconRows.Add(row);
        }

        InitializeComponent();
        Resources["ContentDialogMaxWidth"] = 980d;
        Resources["ContentDialogMaxHeight"] = 980d;

        var s = preview.Settings;
        var settings = vm.Settings;

        // ---- プロジェクトの概要 ----
        FileNameText.Text = Path.GetFileName(preview.Path);
        ToolTipService.SetToolTip(FileNameText, preview.Path);
        var summary = new List<string> { $"画面 {s.ScreenWidth}×{s.ScreenHeight}" };
        if (preview.Tabs.Count > 0) summary.Add("歌詞設定: " + string.Join("・", preview.Tabs.Select(t => $"{t.Name} {t.LyricLineCount} 行")));
        summary.Add($"フォント設定 {s.Fonts.Count} 件");
        summary.Add($"レイアウト {s.Layouts.Count} 件");
        summary.Add($"保存したバージョン {s.AppVersion ?? "不明"}");
        SummaryText.Text = string.Join(" ・ ", summary);
        var (matched, total) = vm.CountMatchedLyricLines(preview);
        LyricsMatchText.Text = total == 0
            ? "歌詞を開いていないため、行ごとの表示時刻・ページのレイアウトは取り込めません"
            : $"開いている歌詞 {total} 行のうち {matched} 行が、このプロジェクトの歌詞行と一致しました";

        // ======== この曲に読み込む ========

        // ---- 行の表示時刻（ニコカラメーカーが計算した実際の表示区間も、ページ衝突チェックに一緒に使う） ----
        if (matched > 0)
        {
            LineShowValue.Text = $"{matched} 行（ニコカラメーカーの値のまま）";
            SetInfo(LineShowRow, LineShowBox,
                $"歌詞が同じ {matched} 行の表示開始・終了を、ニコカラメーカーの値のまま行に持たせます。字幕のプレビュー・ページ衝突チェック・書き出しはその値を使います。" +
                "自動調整は、行設定の「自動調整...」で実行します（手で直した行はそのまま）");
        }
        else
        {
            HideItem(LineShowRow, LineShowBox, total == 0 ? "歌詞を開いていません" : "開いている歌詞と一致する行がありません");
        }

        // ---- ページのレイアウト ----
        int layoutPages = matched > 0 ? vm.CountPageLayoutImports(preview) : 0;
        if (layoutPages > 0)
        {
            PageLayoutValue.Text = $"自動で選ぶものと違う {layoutPages} ページ";
            SetInfo(PageLayoutRow, PageLayoutBox,
                $"NicoKaraPrep が自動で選ぶレイアウトと違う {layoutPages} ページを、ページごとの手動指定にします（歌詞が同じ行のページだけ）。" +
                "行リストのレイアウトの欄に ✎ が付き、字幕のプレビュー・n3proj 書き出しもそのレイアウトになります" +
                "（ニコカラメーカー3 の「適用対象レイアウト」の範囲が、このプロジェクトを作ったときと今とで違うと、自動で選ぶレイアウトが変わります）");
        }
        else
        {
            HideItem(PageLayoutRow, PageLayoutBox, matched == 0 ? "開いている歌詞と一致する行がありません" : "自動で選ぶものと同じです");
        }

        // ---- 字幕アクション ----
        var (projectAction, actionLines) = vm.CountLineActionImports(preview);
        if (projectAction is null)
        {
            HideItem(LineActionsRow, LineActionsBox, "設定されていません");
        }
        else
        {
            var currentAction = vm.ResolveCurrentDefaultSubtitleAction(out var currentSource);
            LineActionsValue.Text = $"曲の既定: {vm.DescribeSubtitleAction(projectAction)} ・ 行ごとの指定 {actionLines} 行";
            SetInfo(LineActionsRow, LineActionsBox,
                "このプロジェクトの歌詞行でいちばん多い字幕アクションを曲の既定にし、" +
                (matched == 0
                    ? "開いている歌詞と一致する行が無いため、行ごとの指定は取り込みません。"
                    : $"それと違うアクションの {actionLines} 行を行ごとの指定にします（歌詞が同じ行だけ。同じアクションの行は指定を外して曲の既定に従わせます）。") +
                "字幕アクションは、行リストの右のパネル「字幕アクション」で変えられます。\n" +
                $"今の曲の既定: {vm.DescribeSubtitleAction(currentAction)}（{MainViewModel.DefaultSubtitleActionSourceLabel(currentSource)}）");
        }

        // ---- 背景素材の動画 ----
        string? currentMedia = vm.MediaPath;
        bool sameMedia = currentMedia is { Length: > 0 } && preview.MediaPath is { Length: > 0 } &&
            string.Equals(Path.GetFullPath(currentMedia), Path.GetFullPath(preview.MediaPath), StringComparison.OrdinalIgnoreCase);
        if (preview.MediaPath is not { Length: > 0 } media)
        {
            HideItem(MediaRow, MediaBox, "設定されていません");
        }
        else if (!preview.MediaExists)
        {
            HideItem(MediaRow, MediaBox, $"⚠ ファイルが見つかりません: {Path.GetFileName(media)}");
        }
        else
        {
            MediaValue.Text = Path.GetFileName(media) + (sameMedia ? "（今も同じファイル）"
                : currentMedia is { Length: > 0 } ? $"（今: {Path.GetFileName(currentMedia)}）" : "（今: なし）");
            SetInfo(MediaRow, MediaBox, $"背景素材の動画（なければ音声）をメディア再生に使います。\n{media}");
        }

        // ---- 書き出しのベース ----
        string? currentBase = vm.N3ProjSettings.BasePath;
        bool sameBase = currentBase is { Length: > 0 } && string.Equals(Path.GetFullPath(currentBase), Path.GetFullPath(preview.Path), StringComparison.OrdinalIgnoreCase);
        BaseValue.Text = sameBase ? "このプロジェクト（今もこのプロジェクト）"
            : currentBase is { Length: > 0 } ? $"このプロジェクトにする（今: {Path.GetFileName(currentBase)}）"
            : "このプロジェクトにする（今: なし）";
        SetInfo(BaseRow, BaseBox, "このプロジェクトのフォント設定・レイアウト・タイトル・出力設定を、n3proj 書き出しで引き継ぎます");

        // ======== アプリ全体に取り込む ========

        // ---- 字幕フォントと画面サイズ（ファイル > 設定 の値） ----
        CheckFontValue.Text = s.MainFont is { } font
            ? $"{font.FontName}{(string.IsNullOrEmpty(font.FaceName) ? "" : $"（{font.FaceName}）")} {font.SizePx:0.#}px ・ 縁取り {font.EdgeSizePx:0.#}px ・ 横 {s.ScreenWidth}px"
            : $"横 {s.ScreenWidth}px（歌詞で使われているフォントが見つかりません）";
        SetInfo(CheckFontRow, CheckFontBox,
            "ファイル > 設定 の字幕フォント・縁取り・画面の横幅を置き換えます（ニコカラメーカー3 のフォント設定が当たらない行の見た目・横幅と、" +
            "書き出しのベースが無いときの画面の横幅に使います）。\n" +
            $"今: {settings.FontFamily} {settings.FontSizePx:0.#}px ・ 縁取り {settings.EdgeSizePx:0.#}px ・ 横 {settings.ScreenWidthPx}px");

        // ---- アイコン（@Emoji） ----
        if (IconRows.Count == 0)
        {
            HideItem(IconsRow, IconsBox, "ありません");
        }
        else
        {
            IconTargetBox.SelectedIndex = settings.N3ImportIconsGlobal ? 1 : 0; // 前回選んだ取り込み先（既定はアプリ共通。フォント設定と同じ）
            UpdateIconStatuses();
            foreach (var row in IconRows)
            {
                // 取り込むと何かが変わるもの（追加・置き換え）で、画像があるものを初期選択
                row.IsSelected = row.ImageExists && row.StatusText is "追加" or "置き換え";
            }
            SetInfo(IconsRow, IconsBox,
                "プロジェクトに保存されているアイコンの定義（ワイプ前・後の画像と Zoom などのオプション）をパレットに取り込みます。" +
                "同じ文字列のアイコンは置き換え、パレットの位置はそのままです。「選ぶ」で 1 件ずつ選べ、取り込み先（アプリ共通／この曲専用）も変えられます");
        }

        // ---- フォント設定 ----
        if (FontRows.Count == 0)
        {
            HideItem(FontSetsRow, FontSetsBox, "ありません");
        }
        else
        {
            SetInfo(FontSetsRow, FontSetsBox,
                "アプリ共通のフォント設定に取り込みます（同じ名前の設定は置き換え、それ以外は追加）。配色（単色・グラデーション・ミルフィーユ・画像と不透明度）・" +
                "6 種類の文字のフォント・縁取り・文字飾り・テンプレートとの連動をすべて取り込みます。取り込んだあとはフォント設定ビュー（F3）で編集できます");
        }

        // ---- 表示時刻の設定値（ファイル > 設定 の値） ----
        if (preview.Timing is { } t)
        {
            TimingValue.Text = $"ワイプ前 {t.LeadMs / 1000.0:0.###} ・ 後 {t.TailMs / 1000.0:0.###} ・ 間隔 {t.IntervalMs / 1000.0:0.###} 秒 ・ 上段を{(preview.MainTopLong ? "長め" : "短め")}に";
            SetInfo(TimingRow, TimingBox,
                $"このプロジェクトの表示時刻から推定した値（{t.Total} 行中 {t.Matched} 行が自動計算と一致）で、ファイル > 設定 の" +
                "ワイプ前・ワイプ後・表示間隔・上段の表示を置き換えます。\n" +
                $"今: ワイプ前 {settings.DisplayLeadSeconds:0.###} ・ 後 {settings.DisplayTailSeconds:0.###} ・ 間隔 {settings.N3IntervalSeconds:0.###} 秒 ・ 上段を{(settings.N3TopLong ? "長め" : "短め")}に");
        }
        else
        {
            HideItem(TimingRow, TimingBox, "表示時刻が設定された行がありません");
        }

        // ---- 初期選択 ----
        // （ニコカラメーカー3 で保存されたときの自動の取り込み MainViewModel.DefaultN3ProjImportChoices も同じ決め方。変えたら両方を直す）
        if (focus == N3ProjImportFocus.FontSets)
        {
            // フォント設定ビューの「取り込み > n3proj から...」: フォント設定の一覧だけを出す
            SongGroup.Visibility = Visibility.Collapsed;
            LyricsMatchText.Visibility = Visibility.Collapsed;
            CheckFontRow.Visibility = Visibility.Collapsed;
            IconsRow.Visibility = Visibility.Collapsed;
            TimingRow.Visibility = Visibility.Collapsed;
            AppGroupTitle.Text = "フォント設定を取り込む";
            AppGroupNote.Text = "アプリ共通のフォント設定へ（同じ名前の設定は置き換え、それ以外は追加）";
            PrimaryButtonText = "取り込む";
            if (FontRows.Count > 0)
            {
                FontSetsBox.IsChecked = true;
                SetFontListOpen(true);
                NothingText.Visibility = Visibility.Collapsed;
            }
            else
            {
                NothingText.Text = "このプロジェクトにはフォント設定がありません";
                IsPrimaryButtonEnabled = false;
            }
        }
        else
        {
            if (LineShowRow.Visibility == Visibility.Visible) LineShowBox.IsChecked = true; // 読み込んだプロジェクトの表示時刻のまま見る・直す・書き出す
            if (PageLayoutRow.Visibility == Visibility.Visible) PageLayoutBox.IsChecked = true; // 違うページがあれば、ニコカラメーカーと同じレイアウトにする
            if (LineActionsRow.Visibility == Visibility.Visible) LineActionsBox.IsChecked = true; // アクションがあれば、ニコカラメーカーと同じアクションにする
            MediaBox.IsChecked = MediaRow.Visibility == Visibility.Visible && !sameMedia && (currentMedia is not { Length: > 0 } || !File.Exists(currentMedia));
            BaseBox.IsChecked = currentBase is not { Length: > 0 } || sameBase;
            CheckFontBox.IsChecked = true;
            IconsBox.IsChecked = IconRows.Any(r => r.IsSelected);
            if (_nothing.Count > 0) NothingText.Text = "取り込むものが無い項目: " + string.Join("・", _nothing);
            else NothingText.Visibility = Visibility.Collapsed;
        }

        UpdateFontSetsState();
        UpdateIconsState();
        _ready = true;
        PrimaryButtonClick += (_, _) => Apply();
    }

    /// <summary>項目の長い説明を、行のツールチップと、チェックの読み上げ用の説明に入れる。</summary>
    private static void SetInfo(FrameworkElement row, CheckBox box, string text)
    {
        ToolTipService.SetToolTip(row, text);
        AutomationProperties.SetHelpText(box, text);
    }

    /// <summary>取り込むものが無い項目の行を隠し、いちばん下にまとめて出す理由を覚える。</summary>
    private void HideItem(FrameworkElement row, CheckBox box, string reason)
    {
        row.Visibility = Visibility.Collapsed;
        box.IsChecked = false;
        _nothing.Add($"{box.Content}（{reason}）");
    }

    private static bool Shown(FrameworkElement row) => row.Visibility == Visibility.Visible;

    // ---------------------------------------------------------------- アイコン

    private void UpdateIconStatuses()
    {
        bool global = IconTargetBox.SelectedIndex == 1;
        foreach (var row in IconRows)
        {
            row.StatusText = _vm.DescribeIconImport(row.Entry, global);
        }
    }

    private void UpdateIconsState()
    {
        if (IconRows.Count == 0) return;
        int selected = IconRows.Count(r => r.IsSelected);
        IconsValue.Text = $"{selected} / {IconRows.Count} 件 ・ {(IconTargetBox.SelectedIndex == 1 ? "アプリ共通へ" : "この曲専用へ（ほかの曲には影響しません）")}";
    }

    private void SetIconListOpen(bool open)
    {
        IconPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        IconsPickText.Text = open ? "閉じる" : "選ぶ";
        IconsPickGlyph.Glyph = open ? "" : "";
    }

    private void OnIconsPickClick(object sender, RoutedEventArgs e) => SetIconListOpen(IconPanel.Visibility != Visibility.Visible);

    /// <summary>まとめのチェックを入れたのに 1 件も選んでいなければ、画像のあるものを選ぶ（無ければ全部）。</summary>
    private void OnIconsClick(object sender, RoutedEventArgs e)
    {
        if (IconsBox.IsChecked == true && !IconRows.Any(r => r.IsSelected))
        {
            bool anyImage = IconRows.Any(r => r.ImageExists);
            SelectIcons(r => !anyImage || r.ImageExists);
        }
        UpdateIconsState();
    }

    private void OnIconTargetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || IconRows.Count == 0) return;
        UpdateIconStatuses();
        UpdateIconsState();
    }

    /// <summary>一覧で選んだら、まとめのチェックも合わせる（1 件でも選べば取り込む、全部外せば取り込まない）。</summary>
    private void OnIconRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(N3ImportIconRow.IsSelected) || !_ready || _bulk) return;
        IconsBox.IsChecked = IconRows.Any(r => r.IsSelected);
        UpdateIconsState();
    }

    private void SelectIcons(Func<N3ImportIconRow, bool> select)
    {
        _bulk = true;
        try
        {
            foreach (var r in IconRows) r.IsSelected = select(r);
        }
        finally
        {
            _bulk = false;
        }
        IconsBox.IsChecked = IconRows.Any(r => r.IsSelected);
        UpdateIconsState();
    }

    private void OnSelectAllIconsClick(object sender, RoutedEventArgs e) => SelectIcons(_ => true);

    private void OnSelectNoIconsClick(object sender, RoutedEventArgs e) => SelectIcons(_ => false);

    // ---------------------------------------------------------------- フォント設定

    private void UpdateFontSetsState()
    {
        if (FontRows.Count == 0) return;
        int selected = FontRows.Count(r => r.IsSelected);
        int replace = FontRows.Count(r => r.IsSelected && r.ActionText == "置き換え");
        FontSetsValue.Text = $"{selected} / {FontRows.Count} 件" + (selected > 0 ? $"（追加 {selected - replace}・置き換え {replace}）" : "");
    }

    private void SetFontListOpen(bool open)
    {
        FontSetPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        FontSetsPickText.Text = open ? "閉じる" : "選ぶ";
        FontSetsPickGlyph.Glyph = open ? "" : "";
    }

    private void OnFontSetsPickClick(object sender, RoutedEventArgs e) => SetFontListOpen(FontSetPanel.Visibility != Visibility.Visible);

    /// <summary>まとめのチェックを入れたのに 1 件も選んでいなければ、書き出しで作ったもの以外を選ぶ（無ければ全部）。</summary>
    private void OnFontSetsClick(object sender, RoutedEventArgs e)
    {
        if (FontSetsBox.IsChecked == true && !FontRows.Any(r => r.IsSelected))
        {
            var names = new HashSet<string>(FontRows.Select(r => r.Name));
            bool anyPlain = FontRows.Any(r => !N3PageFontSize.IsDerivedName(r.Name, names));
            SelectFonts(r => !anyPlain || !N3PageFontSize.IsDerivedName(r.Name, names));
        }
        UpdateFontSetsState();
    }

    private void OnFontRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(N3ImportFontRow.IsSelected) || !_ready || _bulk) return;
        FontSetsBox.IsChecked = FontRows.Any(r => r.IsSelected);
        UpdateFontSetsState();
    }

    private void SelectFonts(Func<N3ImportFontRow, bool> select)
    {
        _bulk = true;
        try
        {
            foreach (var r in FontRows) r.IsSelected = select(r);
        }
        finally
        {
            _bulk = false;
        }
        FontSetsBox.IsChecked = FontRows.Any(r => r.IsSelected);
        UpdateFontSetsState();
    }

    private void OnSelectAllFontsClick(object sender, RoutedEventArgs e) => SelectFonts(_ => true);

    private void OnSelectNoFontsClick(object sender, RoutedEventArgs e) => SelectFonts(_ => false);

    // ---------------------------------------------------------------- 確定

    private void Apply()
    {
        bool lineShow = LineShowBox.IsChecked == true && Shown(LineShowRow);
        bool icons = IconsBox.IsChecked == true && Shown(IconsRow);
        Result = new N3ProjImportChoices
        {
            CheckFont = CheckFontBox.IsChecked == true && Shown(CheckFontRow),
            // ニコカラメーカーが計算した実際の表示区間は、行の表示時刻と一緒に取り込む（ページ衝突チェック用。行に持たせた表示時刻のほうが優先）
            LineTimes = lineShow && _preview.Settings.LineTimes.Count > 0,
            Timing = TimingBox.IsChecked == true && Shown(TimingRow),
            LineShowTimes = lineShow,
            PageLayouts = PageLayoutBox.IsChecked == true && Shown(PageLayoutRow),
            LineActions = LineActionsBox.IsChecked == true && Shown(LineActionsRow),
            ExportBase = BaseBox.IsChecked == true && Shown(SongGroup),
            FontSetNames = FontSetsBox.IsChecked == true && Shown(FontSetsRow)
                ? FontRows.Where(r => r.IsSelected).Select(r => r.Name).ToList()
                : new List<string>(),
            IconNames = icons
                ? IconRows.Where(r => r.IsSelected).Select(r => r.Name).ToList()
                : new List<string>(),
            IconsGlobal = IconTargetBox.SelectedIndex == 1,
            Media = MediaBox.IsChecked == true && Shown(MediaRow),
        };
        if (icons)
        {
            _vm.Settings.N3ImportIconsGlobal = IconTargetBox.SelectedIndex == 1; // 次に開いたときの取り込み先
            _vm.Settings.Save();
        }
    }
}
