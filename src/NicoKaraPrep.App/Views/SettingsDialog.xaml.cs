using Microsoft.UI.Xaml.Controls;
using NicoKaraPrep.App.Services;
using NicoKaraPrep.Core.Model;
using NicoKaraPrep.Core.Project;

namespace NicoKaraPrep.App.Views;

public sealed partial class SettingsDialog : ContentDialog
{
    private readonly AppSettings _settings;

    public SettingsDialog(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;

        foreach (string family in SystemFontList.GetFamilies().OrderBy(f => f))
        {
            FontFamilyBox.Items.Add(family);
        }

        PageModeBox.SelectedIndex = settings.PageMode == PageSplitMode.EmptyLine ? 0 : 1;
        FixedLineCountBox.Value = settings.FixedLineCount;
        LeadBox.Value = settings.DisplayLeadSeconds;
        TailBox.Value = settings.DisplayTailSeconds;
        AlignBox.SelectedIndex = settings.CollisionAlignFromTop ? 0 : 1;
        ThresholdBox.Value = settings.CollisionErrorThresholdSeconds;
        ScreenWidthBox.Value = settings.ScreenWidthPx;
        FontFamilyBox.Text = settings.FontFamily;
        FontSizeBox.Value = settings.FontSizePx;
        EdgeSizeBox.Value = settings.EdgeSizePx;
        BoldBox.IsChecked = settings.FontBold;
        EmojiLeadBox.Value = settings.EmojiLeadSeconds;
        EmojiModeBox.SelectedIndex = settings.EmojiTagPerEmoji ? 0 : 1;
        PlaceholderBox.Text = settings.PlaceholderChar;
        SeekSecondsBox.Value = settings.SeekSeconds;
        McpBox.IsChecked = settings.McpEnabled;
        N3AutoImportNearbyBox.IsChecked = settings.N3AutoImportNearby;

        AutoReloadLyricsBox.IsChecked = settings.AutoReloadLyrics;
        N3AutoImportBox.IsChecked = settings.N3AutoImport;
        var items = settings.N3AutoImportItems;
        AutoCheckFontBox.IsChecked = items.CheckFont;
        AutoLineShowBox.IsChecked = items.LineShowTimes;
        AutoPageLayoutBox.IsChecked = items.PageLayouts;
        AutoLineActionsBox.IsChecked = items.LineActions;
        AutoBaseBox.IsChecked = items.ExportBase;
        AutoIconsBox.IsChecked = items.Icons;
        AutoMediaBox.IsChecked = items.Media;
        AutoTimingBox.IsChecked = items.Timing;
        AutoFontSetsBox.IsChecked = items.FontSets;
        UpdateN3AutoImportItems();

        PrimaryButtonClick += (_, _) => ApplyToSettings();
    }

    /// <summary>自動で取り込むのをやめているあいだは、項目を選べなくする（選んだものは覚えておく）。</summary>
    private void UpdateN3AutoImportItems()
    {
        bool on = N3AutoImportBox.IsChecked == true;
        foreach (var box in N3AutoImportItemsGrid.Children.OfType<CheckBox>()) box.IsEnabled = on;
    }

    private void OnN3AutoImportClick(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => UpdateN3AutoImportItems();

    /// <summary>「AI エージェントと連携...」で閉じたか（設定は保存済み。閉じたあとに MainWindow が登録の画面を開く）。</summary>
    public bool OpenAgentLinkRequested { get; private set; }

    private void OnAgentLinkClick(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        ApplyToSettings();
        OpenAgentLinkRequested = true;
        Hide();
    }

    private void ApplyToSettings()
    {
        _settings.PageMode = PageModeBox.SelectedIndex == 1 ? PageSplitMode.FixedLineCount : PageSplitMode.EmptyLine;
        _settings.FixedLineCount = ToInt(FixedLineCountBox.Value, 2);
        _settings.DisplayLeadSeconds = ToDouble(LeadBox.Value, 1.5);
        _settings.DisplayTailSeconds = ToDouble(TailBox.Value, 0.5);
        _settings.CollisionAlignFromTop = AlignBox.SelectedIndex == 0;
        _settings.CollisionErrorThresholdSeconds = ToDouble(ThresholdBox.Value, 1.0);
        _settings.ScreenWidthPx = ToInt(ScreenWidthBox.Value, 1920);
        if (!string.IsNullOrWhiteSpace(FontFamilyBox.Text)) _settings.FontFamily = FontFamilyBox.Text;
        _settings.FontSizePx = ToDouble(FontSizeBox.Value, 80);
        _settings.EdgeSizePx = ToDouble(EdgeSizeBox.Value, 0);
        _settings.FontBold = BoldBox.IsChecked == true;
        _settings.EmojiLeadSeconds = ToDouble(EmojiLeadBox.Value, 2.0);
        if (_settings.EmojiLeadSeconds > 0) _settings.EmojiLeadResumeSeconds = _settings.EmojiLeadSeconds;
        _settings.EmojiTagPerEmoji = EmojiModeBox.SelectedIndex == 0;
        _settings.PlaceholderChar = PlaceholderBox.Text.Trim();
        _settings.SeekSeconds = ToDouble(SeekSecondsBox.Value, 3.0);
        _settings.McpEnabled = McpBox.IsChecked == true;
        _settings.N3AutoImportNearby = N3AutoImportNearbyBox.IsChecked == true;
        _settings.AutoReloadLyrics = AutoReloadLyricsBox.IsChecked == true;
        _settings.N3AutoImport = N3AutoImportBox.IsChecked == true;
        _settings.N3AutoImportItems = new N3AutoImportItems
        {
            CheckFont = AutoCheckFontBox.IsChecked == true,
            LineShowTimes = AutoLineShowBox.IsChecked == true,
            PageLayouts = AutoPageLayoutBox.IsChecked == true,
            LineActions = AutoLineActionsBox.IsChecked == true,
            ExportBase = AutoBaseBox.IsChecked == true,
            Icons = AutoIconsBox.IsChecked == true,
            Media = AutoMediaBox.IsChecked == true,
            Timing = AutoTimingBox.IsChecked == true,
            FontSets = AutoFontSetsBox.IsChecked == true,
        };
        _settings.Save();
    }

    private static int ToInt(double v, int fallback) => double.IsNaN(v) ? fallback : (int)Math.Round(v);

    private static double ToDouble(double v, double fallback) => double.IsNaN(v) ? fallback : v;
}
