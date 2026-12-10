# にこぷれっぷのサイト更新案の置き場

ykr.moe のにこぷれっぷのページ（`https://ykr.moe/apps/NicoKaraPrep/`）は、サイト側のリポジトリ **ykrmoe_web**（`html/apps/NicoKaraPrep/`）で管理しています（2026-10-26 から。ほかのアプリのページと同じく、サイト側で編集して `deploy.ps1` で反映します）。

このフォルダーは、にこぷれっぷの制作側（このリポジトリで作業するセッション）が、サイトの管理セッションへ **サイトの更新案を渡す置き場** です。

- **ここのファイルでサイトを上書きしないでください。** サイトの正は ykrmoe_web です。ここのファイルを変えても、サイトには反映されません。
- 更新案は `site-updates/` に、説明（`.md`）と、ykrmoe_web に当てる差分のパッチ（`.patch`）の組で置きます。
  - パッチは ykrmoe_web のリポジトリのルートで `git apply` して当てる形です（パスは `html/apps/NicoKaraPrep/...`）。
  - 説明には、何の変更に合わせたものか（PR・版）、いつ反映するか（ストアで配信してからなど）、パッチが当たることを確かめた ykrmoe_web のコミット、反映したあとに確かめることを書きます。
  - 反映が済んだら、下の一覧の「状態」を反映済み（日付）にします。
- 更新案は、ykrmoe_web の今のファイルを元に作ります。このフォルダーの `apps/`・`assets/`・`index.html` は、2026-10-26 にサイト側へ移したときの公開内容の記録です。そのあとサイト側で直した分は入っていません。

## 更新案の一覧

| 説明 | 内容 | 反映する時期 | 状態 |
|---|---|---|---|
| [site-updates/v0.4.0-manual-version.md](site-updates/v0.4.0-manual-version.md) | マニュアル: 冒頭の「このマニュアルは版 0.2.0 に合わせています」を 0.4.0 にする（0.3.0 のときに直していなかった分も含む）。ほかの未反映の更新案をすべて当てたあとに当てる（pr22-manual の前後はどちらでもよい） | 0.4.0 をストアで配信してから | 反映済み（2026-12-10。0.3.0 の分を当てたときに版の行を 0.3.0 にしたのでパッチは当たらず、同じ内容を手で直した） |
| [site-updates/pr22-manual.md](site-updates/pr22-manual.md) | マニュアル: 字幕全体の時刻をずらす（10 章に節、再生の操作の「時刻ずらし」）、0 秒より前（マイナス）の時刻（4 章に節、6.4・9 章・.tttproj に残すもの。PR #22）。PR のときに作っていなかった分。ほかの未反映の更新案をすべて当てたあとに当てる（v0.4.0-manual-version の前後はどちらでもよい） | 0.4.0 をストアで配信してから | 反映済み（2026-12-10） |
| [site-updates/pr35-manual.md](site-updates/pr35-manual.md) | マニュアル: 字幕のプレビュー・レイアウト設定ビューの見本で Ctrl を押しながらドラッグすると、そのレイアウト設定は変えずに新しいレイアウト設定を作ってページに指定する（10 章・12.5・17 章のショートカット一覧）、字幕のプレビューのドラッグが歌詞の編集と合わせて新しい順に戻る（PR #35）。ほかの未反映の更新案をすべて当てたあとに当てる | 0.4.0 をストアで配信してから | 反映済み（2026-12-10） |
| [site-updates/pr33-manual.md](site-updates/pr33-manual.md) | マニュアル: n3proj の読み込み確認画面の整理（「この曲に読み込む」「アプリ全体に取り込む」の 2 つの組・1 項目 1 行、取り込むものが無い項目はいちばん下にまとめる、「実際の表示区間」を「行の表示時刻」にまとめる、自動読み込みを ファイル > 設定 の「字幕の既定」へ移す。PR #33）。画面写真 `shot-n3proj-import.png` も撮り直しが要る。ほかの未反映の更新案をすべて当てたあとに当てる | 0.4.0 をストアで配信してから | 反映済み（2026-12-10。写真も撮り直したものに差し替えた） |
| [site-updates/pr31-manual.md](site-updates/pr31-manual.md) | マニュアル: ほかのアプリでの更新の自動反映（RhythmicaLyrics で保存した歌詞ファイルを、行の設定とタブ分けを引き継いで読み直す・ニコカラメーカー3 で保存した n3proj を確認画面なしで取り込む）、設定の一覧の 2 行、困ったときの「タブが復元されない」（PR #31）。ほかの未反映の更新案をすべて当てたあとに当てる | 0.4.0 をストアで配信してから | 反映済み（2026-12-10） |
| [site-updates/pr29-manual.md](site-updates/pr29-manual.md) | マニュアル: 前後のページの行の組（レイアウトが違うページの間は段に関係なく文字の枠、すぐ前のページに同じ場所の行が無ければさらに前のページの行と組）、n3proj の背景素材にメディア再生パネルのファイルを必ず入れる（PR #29）。pr20-manual のあとに当てる | 0.4.0 をストアで配信してから | 反映済み（2026-12-10） |
| [site-updates/pr27-manual.md](site-updates/pr27-manual.md) | マニュアル: 行リストの Shift+クリックでの範囲選択、字幕のプレビュー・レイアウト設定ビューの見本で行をドラッグしてレイアウトの位置を変える、右のパネルのフォント一覧の階層と畳み方、新規作成・ほかの曲を開くときに残るもの・「曲」の印・アイコンの取り込み先（PR #27） | 0.4.0 をストアで配信してから | 反映済み（2026-12-10） |
| [site-updates/pr20-manual.md](site-updates/pr20-manual.md) | マニュアル: 前後のページの行を画面で重なるかで組にする（同じ段は描画範囲、段が違えばレイアウトが違うときだけ文字の枠）、1 行だけのページの段を表示時刻の計算で決める（PR #20） | 0.4.0 をストアで配信してから | 反映済み（2026-12-10） |
| [site-updates/pr17-manual.md](site-updates/pr17-manual.md) | マニュアル: 行リストと絵文字挿入ビューのショートカットキーをそろえる（Ctrl のキーはどちらでも同じ、再生の 1 文字のキーは行リストでも。PR #17） | 0.3.0 で配信済み（2026-11-02）なので、いつでも反映できる | 反映済み（2026-12-10） |
| [site-updates/ai-agent-link.md](site-updates/ai-agent-link.md) | マニュアル・プライバシーポリシー・紹介ページ: 「AI エージェントと連携」（Codex への登録・ほかの AI エージェント向けの設定）。プライバシーポリシーは最終更新日も直す | 0.3.0 で配信済み（2026-11-02）なので、いつでも反映できる | 反映済み（2026-12-10） |
| [site-updates/pr15-manual.md](site-updates/pr15-manual.md) | マニュアル: 全行選択のチェック、分けた・結んだ行の表示時刻、実際の表示区間を当てる行（PR #15） | 0.3.0 で配信済み（2026-11-02）なので、いつでも反映できる | 反映済み（2026-12-10） |
| [site-updates/pr14-manual.md](site-updates/pr14-manual.md) | マニュアル: 組み合わせのフォント設定で、ベース色なども色が違えば帯で分ける（PR #14） | 0.3.0 で配信済み（2026-11-02）なので、いつでも反映できる | 反映済み（2026-12-10） |

---

以下は、サイト側へ移す前（〜2026-10-26）の説明です。それまでは、サーバーの公開ディレクトリからこのリポジトリの checkout へシンボリックリンクを張り、サーバー上で `git pull` して更新していました（このリンクは外してあります）。

`https://ykr.moe/apps/NicoKaraPrep/` に置くための紹介ページとマニュアルです。
既存サイト（`assets/style.css`）のデザイン・ヘッダー・フッターに合わせてあります。

## 設置するもの

サイトのルートを基準に、次のようにアップロードします。

```
apps/NicoKaraPrep/index.html      紹介ページ（https://ykr.moe/apps/NicoKaraPrep/）
apps/NicoKaraPrep/manual.html     使い方マニュアル
apps/NicoKaraPrep/privacy.html    プライバシーポリシー（既存ページをサイトのデザインに移植したもの）
apps/NicoKaraPrep/images/         画像（アプリアイコン・スクリーンショット）
index.html                        トップページ（提供アプリ一覧に「にこぷれっぷ」を追加したもの）
```

`privacy.html` は公開中のページを、サイト共通のヘッダー・フッター・スタイルへ移植したものです。上書きアップロードすると、他のページと同じ見た目になり、ヘッダーから紹介ページ・使い方へ戻れるようになります。0.2.0 に合わせて、2026-10-08 に「3. AI アシスタントとの連携（MCP）」の節と、実行エイリアスの説明（6 章）・英語の要約を足しました（「外部サービスとの連携も行いません」の一文は MCP と食い違うので外しました）。ストア版の審査でプライバシーポリシーの URL を参照されることがあるので、0.2.0 を提出する前にアップロードします。

アプリ名は対外的には「にこぷれっぷ」で統一しています。実行ファイル名・設定フォルダ名・GitHub リポジトリ名・このページの URL は `NicoKaraPrep` のままです。

- `web/assets/` の中身（`style.css`・`yukanavi-icon.png`）は**ローカル表示確認用のコピー**です。サイト側に同じものが既にあるので、アップロードは不要です。
- `images/nicokaraprep-icon.png` はアプリの `app.ico` から取り出した 256px の PNG です。

## ローカルで表示を確認する

```bash
cd web && python -m http.server 8791
```

`http://127.0.0.1:8791/apps/NicoKaraPrep/index.html` を開きます。

## トップページへの追加

`web/index.html` が、**公開中のトップページに「にこぷれっぷ」の項目を足しただけ**のファイルです（2026-08-31 時点の内容から作成。差分は下記の 1 ブロックのみ）。そのままサイトのルートへ上書きアップロードできます。

アップロード前に公開中のトップページが更新されていた場合は、上書きせず次のブロックを `#apps` セクションのゆかナビの `<article class="app-entry">` の下に挿入してください。

```html
<article class="app-entry">
  <img src="apps/NicoKaraPrep/images/nicokaraprep-icon.png" width="256" height="256" alt="にこぷれっぷのアプリアイコン">
  <div class="app-entry-content">
    <p class="app-category">ニコカラ制作支援アプリ</p>
    <h3>にこぷれっぷ</h3>
    <p>RhythmicaLyrics で作ったタイムタグ付き歌詞を、ニコカラメーカー3 向けに仕上げる Windows アプリです。</p>
    <p class="app-release-status">Windows版 配布中</p>
    <a class="primary-link" href="apps/NicoKaraPrep/index.html">にこぷれっぷを見る</a>
  </div>
</article>
```

アイコン画像は `apps/NicoKaraPrep/images/nicokaraprep-icon.png` を参照しているので、トップページ用に画像を追加する必要はありません。

## 入手先リンク

**Microsoft Store をメインの入手先**として案内しています。zip（GitHub Releases）は「インストールせずに使いたい場合」の副の導線です。

| URL | 参照している場所 |
|---|---|
| `https://apps.microsoft.com/detail/9nb4v45g33bp` | `index.html` のダウンロードボタンとアプリ情報、`manual.html` 1 章 |
| `https://github.com/bee7813993/NicoKaraPrep/releases/latest` | `index.html` のダウンロード欄とアプリ情報、`manual.html` 1 章 |
| `https://github.com/bee7813993/NicoKaraPrep` | `index.html` のアプリ情報 |

入手先を変える場合は、上記の箇所を書き換えます。「Microsoft Store で配信中」の表記はトップページの提供アプリ欄・紹介ページのステータスにも入っています。

## スクリーンショット

`Store素材\0.2.0` フォルダ（ストア提出用と同じ写真、2026-10-08 撮影）の画像を `images/` に配置済みです。使う場所の章番号は manual.html のものです。

| ファイル名 | 元ファイル（Store素材\0.2.0） | 使う場所 |
|---|---|---|
| `shot-main.png` | 行リスト＋字幕のプレビュー.png | index.html「画面」／manual.html |
| `shot-font-settings.png` | フォント設定ビュー.png | index.html「画面」／manual.html |
| `shot-n3proj-import.png` | n3proj の読み込みの確認画面.png（0.4.0 で `Store素材\0.4.0\shot-check_importn3proj.png` に差し替え、2026-12-10） | index.html「画面」／manual.html |
| `shot-show-time.png` | 表示時刻の自動調整.png | index.html「画面」／manual.html |
| `shot-insert.png` | 絵文字挿入ビュー（F2）と定型文.png | index.html「画面」／manual.html |
| `shot-check-list.png` | チェック結果の一覧.png | index.html「画面」／manual.html |
| `shot-layout.png` | レイアウト設定ビュー.png | index.html「画面」／manual.html |
| `shot-subtitle-action.png` | 字幕アクション.png | index.html「画面」／manual.html |
| `shot-emoji-list.png` | 絵文字リスト編集.png | index.html「画面」／manual.html |
| `shot-player-top.png` | メディア再生を上の列に置いた配置.png | index.html「画面」／manual.html |

0.1.0 の写真の `shot-check-insert.png` は使わなくなったので消しました（サイトに残っていれば消してかまいません）。差し替えるときは同じファイル名で上書きすれば、HTML の変更は不要です（大きさが変わるときは img の width・height も直します）。
