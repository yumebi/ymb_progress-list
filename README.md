# 進行状況リスト (progress-list)

案件の進行状況を管理し、メール等に貼り付けられるテキスト一覧を出力するTauriアプリ。

## 主な機能

```
■サンプルカテゴリA
※26/06/08　サンプル案件1　月次修正－確認中、発注書：有
・26/06/18　サンプル案件2－進行中（50%）
・28/02/??　サンプル案件3
```

### 案件行の項目

| 項目 | 入力方法 | 出力 |
|---|---|---|
| 済(記号) | プルダウン(マスタ設定で可変。・※✗など) | 行頭にそのまま |
| 日付 | 年・月・日それぞれ個別にプルダウン(各「未定」可)、または📅ボタンからカレンダーで一括選択 | `YY/MM/DD`(未定の項目は `??`) |
| 案件名 | テキスト | そのまま |
| ステータス | プルダウン(マスタ設定で可変) | `－確認中` など |
| 進捗率 | スライダー(ドラッグ)or数値 0-100% | 1%以上で `（50%）` をステータス直後に付与 |
| 発注書 | プルダウン(マスタ設定で可変。有/無/済。デフォルトは「（なし）」) | 「（なし）」以外を設定時のみ末尾に `発注書：有` |

- カテゴリ(`■サンプルカテゴリA` など)は「＋カテゴリ追加」で自由に追加・改名・並べ替え・削除可。
- 各カテゴリ内は日付昇順に自動ソート(日付未定は先頭。年だけ・年月だけの指定も可)。
- プルダウンの選択肢(済・ステータス・発注書)はツールバーの **マスタ設定** で追加・削除・並べ替え可。
- 画面右上で **ダーク/ライト** 切り替え(初期値はダーク)。
- 各列の幅・出力プレビューの幅は、列見出しや境界のハンドルをドラッグして変更可能(設定は自動保存)。
- **コピー** でクリップボードへ、**.txt保存** でファイル出力。
- データは `%APPDATA%\com.yumebi.progress-list\data.json` に自動保存(変更の500ms後)。
- 旧形式のデータは起動時に自動変換される([storage.ts](src/storage.ts) の `migrate`)。

## 開発環境のセットアップ

```bash
npm install
npm run tauri dev    # 開発起動
```

## 技術スタック

| 用途 | ライブラリ/ツール |
|---|---|
| フレームワーク | [Tauri v2](https://v2.tauri.app/)(2.12 系) |
| フロントエンド | React 19 + TypeScript 7 |
| ビルドツール | Vite 8 |
| 永続化 | tauri-plugin-store(ブラウザ実行時はlocalStorage) |
| その他プラグイン | tauri-plugin-clipboard-manager / tauri-plugin-dialog / tauri-plugin-fs / tauri-plugin-opener / tauri-plugin-single-instance / tauri-plugin-window-state |
| CI/CD | GitHub Actions(mainへのpushで自動ビルド・バージョン採番・Release公開) |

## プロジェクト構成

- `src/format.ts` — ソート・出力テキスト生成
- `src/storage.ts` — tauri-plugin-store による永続化+旧データ変換(ブラウザ実行時はlocalStorage)
- `src/seed.ts` — 初回起動時の初期データ
- `src/App.tsx` — UI全体(カテゴリ/案件編集・マスタ設定・プレビュー・テーマ切替)

## セキュリティと依存関係の更新

- **脆弱性の検査**: 依存ライブラリの既知の脆弱性を、[OSV-Scanner](https://google.github.io/osv-scanner/) で、push・プルリクエスト・毎週月曜(10:00 JST)に自動で検査します(`.github/workflows/osv-scanner.yml`)。見つかるとこのワークフローが失敗します(リリースのワークフローとは独立で、リリースは止めません)。
- **更新の提案**: [Dependabot](https://docs.github.com/ja/code-security/dependabot) が、毎週月曜に依存の更新をプルリクエストで提案します(`.github/dependabot.yml`)。公開から 14 日未満のバージョンは対象にしません(供給網攻撃への備え)。
- **npm の追加の備え**: `.npmrc` の `min-release-age=14` で、npm も公開から 14 日未満のバージョンを解決しません。
- **緊急の修正**: 実際に影響のある脆弱性の修正など、緊急性が高いものは、14 日未満でもすぐに取り込みます。
- **失敗が残る場合**: 修正版がない、または上流（Tauri の内部依存の glib、zbus 系など。Linux 向けで、Windows のインストーラーには入りません）の更新待ちの検出と、メンテナンス終了の通知（chrono）は、`src-tauri/osv-scanner.toml` に理由と期限つきで書いて、無視しています。

## ダウンロード

[Releases](../../releases) ページからWindows/macOS用インストーラーをダウンロードできます(タグpush時にCIが自動ビルド・公開)。

**Windows**

- `progress-list_x.y.z_x64-setup.exe` — NSIS形式のセットアップ(推奨)
- `progress-list_x.y.z_x64_en-US.msi` — MSI形式

いずれかを実行するとアプリがインストールされ、スタートメニューから起動できます。

※ Windows Defender が警告を出す場合があります。「詳細情報」→「実行」で起動してください。

**macOS**

- `progress-list_x.y.z_universal.dmg` — Intel/Apple Silicon両対応のディスクイメージ

マウントしてApplicationsフォルダにドラッグしてください。署名なしビルドのため、初回起動時はFinderで本体を右クリック→「開く」が必要な場合があります。

## ライセンス

[MIT License](LICENSE) © 2026 ymb
