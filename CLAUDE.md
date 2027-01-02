# IMV.Avalonia

Windows 用の画像・動画ビューアー。返答、コメント、コミットメッセージは日本語で書く。
ビルド、NativeAOT での発行、DLL の更新手順は README.md を参照。

## 構成

- `src/IMV.Avalonia`: アプリ本体（出力は `IMV.exe`）
  - フォルダを開く処理は、ツリー、一覧、アドレス欄、履歴のどこからでも `State/FolderNavigator.cs` を通す。`MainWindow` で直接開かない
  - 表示中のフォルダの変化は、`FolderNavigator.RefreshAsync` で反映する（更新のボタン、F5 と、開いたファイルやフォルダがなくなっていたとき。自動では反映しない）。変わった分だけを直す処理は、一覧が `ThumbnailListView.Refresh.cs`、ツリーが `FolderTreeItemViewModel.RefreshAsync`。
    `ThumbnailListView.Reload` は、選択と位置を先頭に戻す
  - 起動時に渡されたファイルは、起動中の IMV があれば `State/OpenRequestChannel.cs`（名前付きパイプ）で渡して終了する。確認用に別の IMV を起動するときは、ユーザーの IMV に渡らないよう、名前を変える
- `src/RadianTools.UI.Avalonia`: 共通ライブラリ。LibVLC には依存させない（動画の再生は、アプリが `IMediaPlaybackFactory` を実装して `MediaViewerControl` に渡す）
  - 項目の並ぶ一覧（`ListBox`）を増やすときは、`WheelScroll.Attach` を呼ぶ。Avalonia は、ホイールの行数の設定を使わないため
  - `Windows/Interop/CppTypes.cs` は Cpp2CS の出力なので、手で直さない。Win32 や COM の定義を加えるときは、
    `Windows/Interop/CppTypes.config.json` に加えて `update_cpptypes.bat --no-pause` を実行し、差分を確認する
  - 画像と動画は `ColorManagedImage`、サムネイルは `ThumbnailImage` で描き、設定が有効なら `DisplayColor` がモニターの色に合わせる。
    画像に付いているプロファイル（ICC）は、展開するときに rsimage と `AnimationPlayback` が sRGB に直すため、表示の側では sRGB とみなす。
    画像を表示する所を増やすときは、`Image` ではなくこれらを使い、ウィンドウを増やすときは `DisplayColor.Track` を呼ぶ
- `tests/RadianTools.UI.Avalonia.Tests`: 共通ライブラリの自動テスト（MSTest）。ライブラリだけで流用できるよう、アプリは参照しない。
  サンプルのファイルはコードで作る（`Samples.cs`）
- `tests/IMV.Tests`: アプリの自動テスト。`Samples.cs` と `TestBase.cs` は、共通ライブラリのテストのものをリンクで取り込む
- `tests/MANUAL_TESTS.md`: 手で操作して確認する項目と、確認の記録
- `external/rsimage`: 画像デコード用 DLL のソース（Rust、サブモジュール）。通常のビルドでは不要。配布する DLL は、ビルドした人のユーザー名が残らないよう、`cargo build` ではなく `build64.bat` で作る（`update_dll.bat` もこれを使う）
- `external/vcpkg-triplets`: `dav1d.dll` を vcpkg で作るときの設定。`rsimage.dll` と `dav1d.dll` は、`VCRUNTIME140.dll` を必要としないようにする
- `external/Cpp2CS`: `CppTypes.cs` を出力するツール（サブモジュール）。通常のビルドでは不要。直した場合は、`dotnet test external/Cpp2CS/Cpp2CS.slnx` を実行し、出力し直した `CppTypes.cs` と参照の変更を同じコミットに含める
- `DECISIONS.md`: ライブラリの選択などの判断と理由。検討し直す前に読み、新しく判断したら（採用しなかった場合も）、合う分類の一番上に追記する
- `IDEAS.md`: 作るかどうかを決めていない機能の候補。頼まれるまで実装しない
- `docs`: Web マニュアル（VitePress）。GitHub Actions の「マニュアルの公開」を手動で実行すると公開される。`npm --prefix docs run dev` で表示を確認する。
  画面の説明の枠と番号は `UiImage` で画像に重ねる（書き方は `docs/.vitepress/theme/UiImage.vue` のコメント）。
  最初のページの画像 `docs/public/overview.png` は、README でも使う

### PDF と複数ページの TIFF の扱い

- ZIP と同じくフォルダとして開き、各ページを画像の項目（`DocumentPageEntry`）として並べる。
  ページは画像ファイルではないため、`IRenderableFileEntry` として扱う。項目から画像を作る処理では、この場合を分ける
- TIFF は中身を調べないと複数ページか分からない。一覧の表示を遅らせないよう、サムネイルの読み込み時とダブルクリック時に
  `TiffFile` で調べる。そのため、一覧では画像の並びのままにし、フォルダツリーには表示しない
- 展開は rsimage の `rsimage_document_*` で行う。rsimage は、ファイルの読み込みをせず、メモリ上のデータだけを扱う方針。
  文書を閉じるまで元のデータを参照するため、`PagedDocument` がファイル全体を読み込んで保持する
- ライセンス文書を作り直すときは、hayro（PDF の描画に使用）に同梱のフォントなど（`hayro-assets-licenses.txt`）、libwebp（`libwebp-license.txt`）、rav1e の特許（`rav1e-patents.txt`）の分も確認する
- ZIP の中のものも同じように扱う。パスは `x.zip\y.pdf` の形で、メモリに展開して開く。
  「.pdf」などで終わる名前のフォルダとは、`ZipDocumentFinder` で ZIP の中を調べて区別する
- パスワード付きの PDF は対象外

### スマートフォン（MTP）の扱い

- ドライブとして見えず、`File` や `Directory` では読めない。`PortableDevices` が「PC\機器の名前\…」の形のパスで扱い、
  `PortableShell` がシェルの機能で読む。パスを扱う処理では、`PortableDevices.IsPortablePath` の場合を分ける
- 機器とのやり取りは時間がかかる。UI スレッドで待たないよう、`PortableDevices.Open` を別スレッドで呼んでから一覧に表示する
- フォルダのサムネイルは、写真の後に1つずつ、直下で最初に見つかった画像で作る（`PortableDevices.FindFile`。途中でフォルダを開くと中止する）
- 動画、PDF、ZIP、複数ページの TIFF の2ページ目以降は対象外
- テストでは、`FakePortableShell` に置き換える

### ファイルの関連付け

- `IO/FileAssociations.cs` が、`HKEY_CURRENT_USER` に登録する。利用者が設定画面で選ぶまで、何も書かない。登録の状態は、設定ファイルではなくレジストリから読み取る
- 対象の拡張子は、`RsImageFactory` と `VideoImageFactory` の `Extensions` と PDF。形式を増やすと、設定画面の一覧にも加わる
- テストと動作確認では、別のキーを渡し、ユーザーの登録を書き換えない

### IMChg との連携

- 右クリックメニューの「IMChgに送る」は、`IO/IMChgLink.cs` が、`IMVConfig.IMChgPath` に記憶した IMChg.exe（同じ作者の画像の変換ツール。別のリポジトリ）にパスを渡して起動する
- 場所が分からない場合と、exe がなくなっている場合は、`WindowIMChg` で、起動されるのを待って記憶する
- 名前が同じだけの別のソフトは、exe の製品名で除く。0.5.0 より古い IMChg（送るたびにウィンドウが開く）は、記憶するときに 1 回だけ知らせ、そのまま送ることもできる
- 送れるのは、実際のファイルとフォルダだけ。IMChg の環境変数 `IMCHG_DATA` を指定してから IMV を起動すると、利用者の IMChg とは別に確認できる

### 実行時に作られるファイル

| 種類 | 場所 | 扱うクラス |
|---|---|---|
| 設定 | `ドキュメント\RadianTools\IMV\IMV.config.json` | `IMVConfig`、`JsonConfigSerializer` |
| サムネイルのキャッシュ | `%LOCALAPPDATA%\RadianTools\IMV\thumbnails.sqlite`（設定で変更可） | `ThumbnailFactory`、`ThumbnailCacheManager` |
| ZIP 内のファイルの一時展開 | `%TEMP%\IMV_TempFiles\<プロセス ID>` | `TempFileManager` |
| エラーの記録 | `%LOCALAPPDATA%\RadianTools\IMV\IMV.log` | `Logger`（`Program` で設定） |

- 設定: JSON。アドレス欄の履歴も含む。フォルダ名とファイル名は、csproj の `Company` と `Product` から決まる。
  項目の説明は `IMVConfig` と `ThumbnailCacheInfo` のコメントを参照
  項目を増やすときは、`IMVConfig` と `WindowConfigs.axaml` に加える。設定画面に出さない項目は、`IMVConfig.CopyStateFrom` に加える
  読み取れない場合は `IMV.config.json.broken` に移し、初期設定で起動する。保存は、別のファイルに書いてから置き換える
- キャッシュ: 見えている範囲の後に、開いているフォルダの残りも裏で作る（`ThumbnailListView.Cache.cs`。初期設定では、`DriveSpeed` で SSD と確かめられた場合だけ）。SQLite（WAL のため、使用中は `-wal` と `-shm` もできる）。画像は WebP で保存する。
  テーブルの構造を変えるときは `ThumbnailFactory` の `SchemaVersion` を上げる。古いキャッシュは破棄され、作り直される
- 一時展開: アプリの終了時に削除する
- エラーの記録: `Info` 以上を書き込む。1MB を超えたら `IMV.old.log` に移すため、2ファイルより増えない

## 方針

- 対象は Windows x64 のみ
- 既存ユーザーの設定ファイルは、項目を変更しても読めるようにする
- NuGet パッケージの更新時は、csproj のコメントにある制約を確認する（SkiaSharp は単独で上げない）
- 共通ライブラリの機能は、未使用という理由だけで削除しない
- DI（依存性の注入）は導入しない
- 通信するのは `UpdateChecker`（新しいバージョンの確認）だけで、利用者が有効にした場合に限る
- アイコンは独自の図形で描き、既存のアイコン集の形を写さない（使う場合は `third-party-licenses` にライセンス文を加える）

## 作業のルール

- コミットは指示されたときだけ行う。プッシュはしない
- コミット時に、変更内容に合わせてこの CLAUDE.md も必要に応じて更新し、同じコミットに含める
  （構成、保存先、方針の変更、既知の問題の追加や解消など）
- 使う人に関係のある変更は、コミット時に CHANGELOG.md の「未リリース」にも書く
- `docs` のマニュアルは変更のたびには直さず、バージョンを上げるときにまとめて反映する。
  CHANGELOG.md の「未リリース」と、前のバージョンのタグからの差分を見て、画面の画像も含めて漏れを確認する
- バージョンを上げるときは、README.md の「リリースの手順」に従う。タグのプッシュとリリースの公開はしない
- 改行コードはファイルごとに異なるので、元のまま保つ

## 確認方法

- 変更したら `dotnet test IMV.Avalonia.slnx` を実行する（プロジェクトを指定して `--no-build` で実行すると、出力先が違うため、古い DLL を実行してしまう）。画面を使わずに確認できる処理を変えた場合や、不具合を直した場合は、テストも加える
  加える先は、対象のコードがあるプロジェクトに合わせる
- 画面の見た目、動画の再生、ドライブと機器の抜き差しは自動テストの対象外なので、実際に動かして確認する
- 手で確認する項目に関係する処理を変えたら、`tests/MANUAL_TESTS.md` の状態を「—」に戻す。機能を加えたら項目も加える。
  ◎ は、ユーザーから確認できたと聞いた場合だけ付ける。自分がプログラムから動かして確認したものは ○ にする
- テストでは、ファイルを `TestBase.Folder`（一時フォルダ）の中にだけ作る。`IMVConfig.Shared` の読み書きと、`Logger.Shared.FilePath` の設定はしない
- NativeAOT で発行した exe での確認は、バージョンを上げるときと、発行したときだけ問題が出やすい所を変えたときに行う（Win32 や COM の呼び出し、DLL、JSON、リフレクションやバインディング、NuGet パッケージ、発行の設定）。ほかの変更では省く
- `IMV.exe` の起動中は DLL をコピーできず、ビルドに失敗する。勝手に終了させず、終了を依頼する
- 動作確認で、ユーザーの設定ファイルやキャッシュを書き換えない

## 既知の問題

- 描画が終わらないように作られた PDF は、描画を途中で止められず、アプリの終了まで CPU を使い続ける（hayro に中断の機能がない）
- 動画の音量を IMV で変えても、Windows の「設定」の音量ミキサーの表示が変わらないことがある（ミキサーを一度操作した後。Windows 側の動作で、実際の音量は変わる）
