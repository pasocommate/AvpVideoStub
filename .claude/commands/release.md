# AvpVideoStub リリースコマンド

VPM パッケージ `tokyo.chigiri.pasocommate.avpvideostub` の新バージョンを準備する。
このコマンドでは push と GitHub Release 作成は行わない。`package.json` と `CHANGELOG.md` の更新、コミットまでを実施し、ユーザーが内容を確認してから手動で push する。

このリポジトリの `.github/workflows/release.yml` は `Packages/tokyo.chigiri.pasocommate.avpvideostub/package.json` の `version` を読み取り、GitHub Actions 上で同じバージョンのタグと Release を作成する。そのため、このコマンドではローカルタグを作成しない。

## 引数

`$ARGUMENTS` にバージョン番号が渡される（例: `1.1.0`）。
省略された場合は、現在のバージョンと直近タグまたは直近リリース相当のコミットからの変更内容を踏まえて適切なバージョンを提案し、ユーザーの承認を得る。

## 手順

### 1. 事前チェック

- `git status` で未コミットの変更を確認する。
- 未コミットの変更が `.claude/commands/release.md` 以外にある場合は、ユーザーに報告して中断する。
- 現在の `Packages/tokyo.chigiri.pasocommate.avpvideostub/package.json` の `version` を読み取る。
- `git tag --sort=-v:refname` で直近タグを特定する。タグが存在しない場合は、初回リリースとして扱う。

### 2. 更新点の収集

- 直近タグがある場合は、直近タグから HEAD までの `git log --format="%s"` を取得する。
- タグがない場合は、履歴全体またはユーザーが指定した範囲の `git log --format="%s"` を取得する。
- コミットメッセージを分析し、ユーザーにとって意味のある変更のみを抽出する:
  - 新機能（feat）
  - バグ修正（fix）
  - パフォーマンス改善（perf）
  - 破壊的変更
  - VPM パッケージの利用者に影響する設定、Prefab、Runtime API、Editor UI の変更
- 以下は除外する:
  - chore, docs, refactor, style, ci, test など内部的な変更
  - マージコミット
  - README や Website のみの変更。ただし VPM listing や導入手順に影響する場合は含める
- 抽出した変更点を箇条書きで整理し、ユーザーに提示して確認を得る。必要に応じて文言の修正や項目の追加・削除を受け付ける。

### 3. バージョン決定

`$ARGUMENTS` が指定されている場合はそれを使う。未指定の場合:

- 破壊的変更があればメジャーバージョンを上げる提案をする
- 新機能があればマイナーバージョンを上げる提案をする
- バグ修正のみならパッチバージョンを上げる提案をする
- ユーザーの承認を得る

### 4. CHANGELOG.md の更新

パッケージディレクトリ `Packages/tokyo.chigiri.pasocommate.avpvideostub/CHANGELOG.md` を更新する。

ファイルが存在しない場合は新規作成する。形式は Keep a Changelog に準拠:

```markdown
# Changelog

## [{バージョン}] - {YYYY-MM-DD}
- 変更点1
- 変更点2
```

ファイルが既に存在する場合は、先頭のヘッダ（`# Changelog` 行）の直後に新バージョンのセクションを挿入する。既存のバージョン履歴はそのまま保持する。

変更点の内容はステップ 2 で確定したものをそのまま使う。

Unity の Project ウィンドウ経由で `CHANGELOG.md` を作成していない場合、`.meta` が存在しないことがある。その場合は Unity による生成対象として扱い、手で不正な `.meta` を作らない。

### 5. package.json の更新

`Packages/tokyo.chigiri.pasocommate.avpvideostub/package.json` の `version` フィールドを新バージョンに更新する。

### 6. コミット

以下の形式でコミットする:

```text
chore(release): {バージョン}

{前バージョン} からの主な変更点:
- 変更点1
- 変更点2
- ...
```

コミット対象は以下のファイル:

- `Packages/tokyo.chigiri.pasocommate.avpvideostub/package.json`
- `Packages/tokyo.chigiri.pasocommate.avpvideostub/CHANGELOG.md`

このコマンドでは `.claude/commands/release.md` のようなリリース手順自体の変更は、リリースコミットに含めない。

### 7. 完了メッセージ

以下をユーザーに通知する:

- 更新したバージョン
- 作成したコミットの内容
- ローカルタグ、push、GitHub Release 作成は行っていないこと
- 精査後に `git push` でコミットを反映し、GitHub Actions の `Build Release` を手動実行すると、`package.json` の version と同じタグおよび Release が作成されること
