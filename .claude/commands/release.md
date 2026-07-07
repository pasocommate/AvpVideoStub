# AvpVideoStub リリースコマンド

VPM パッケージ `tokyo.chigiri.pasocommate.avpvideostub` のリリース準備を行う。

このコマンドでは、リリース用メタデータを更新してローカルのリリース準備コミットを作成する。ユーザーが明示的に依頼しない限り、push、タグ作成、GitHub Release 作成は行わない。

このリポジトリの GitHub Actions リリース workflow はタグ push 駆動。`1.1.0` のような semver タグを push すると、workflow が `package.json` の version とタグ名の一致を検証し、GitHub Release を作成する。

## 引数

`$ARGUMENTS` に対象バージョンを指定できる。例: `1.1.0`

バージョン指定がない場合:

- ローカルタグだけでなく、リモートタグと GitHub Release を必ず確認する。
- `Packages/tokyo.chigiri.pasocommate.avpvideostub/package.json` の現在 version を読む。
- 最新リリースタグから HEAD までの変更内容を見て、次の semver バージョンを提案する。
- ファイル編集前に、対象バージョンについてユーザー確認を取る。

## 手順

### 1. 事前確認

- `git status --short --branch` を実行する。
- リリース対象ファイル以外に未コミット変更がある場合は、内容を報告して中断する。
- リモート状態を確認する:
  - `git ls-remote --tags origin`
  - `gh release list --repo pasocommate/AvpVideoStub --limit 20`
- 対象バージョンのタグや Release が既に存在しないことを確認する。

### 2. リリースノートの材料を集める

- 最新リリースタグから `HEAD` までを比較する。
- ユーザーに影響する変更を含める:
  - 新機能
  - バグ修正
  - Runtime API、Prefab、Editor UI、package、workflow の変更
- 内部向けの変更は除外する:
  - マージコミット
  - フォーマットだけの変更
  - README や Website だけの変更。ただしリリース手順や listing に影響する場合は含める。

### 3. ファイル更新

更新対象は原則として以下のみ:

- `Packages/tokyo.chigiri.pasocommate.avpvideostub/package.json`
- `Packages/tokyo.chigiri.pasocommate.avpvideostub/CHANGELOG.md`
- `Packages/tokyo.chigiri.pasocommate.avpvideostub/CHANGELOG.md.meta` が Unity により生成されている場合

`CHANGELOG.md` は Keep a Changelog 風に書く:

```markdown
# Changelog

## [1.1.0] - YYYY-MM-DD
- 変更点1
- 変更点2
```

既に `CHANGELOG.md` がある場合は、`# Changelog` の直後に新しいバージョンセクションを挿入する。

### 4. 検証

- `package.json` が JSON として正しく読め、対象 version になっていることを確認する。
- 実行可能ならパッケージのビルド/チェックを行う。例:
  - `dotnet build AvpVideoStub.csproj --no-restore`

### 5. コミット

リリース対象ファイルだけをコミットする:

```text
chore(release): 1.1.0

Main changes since 1.0.0:
- 変更点1
- 変更点2
```

ユーザーが明示的に依頼しない限り、ローカルタグ作成、push、GitHub Release 作成は行わない。

### 6. 完了報告

以下を報告する:

- 更新したバージョン
- 作成したリリース準備コミット
- 検証結果
- タグ作成、push、GitHub Release 作成は未実行であること
- 次の操作:
  - `git push origin main`
  - `git tag 1.1.0`
  - `git push origin 1.1.0`

タグ push により `.github/workflows/release.yml` が起動する。workflow はタグ名と `package.json` の version 一致を検証し、Release assets を作成して、設定されていれば共有 VPM listing workflow を dispatch する。
