# IMV.Avalonia
エクスプローラー風の2ページ見開き表示可能な画像ビューワー。まだまだ開発中。
サムネイル一覧はマルチスレッドで画像読み込みを行うので、SSDならそこそこ高速に読み込みます。

基本機能は、けんじ氏作成のフリーソフト [Leeyes](http://www3.tokai.or.jp/boxes/leeyes/) を参考にしていますが、
自分の欲しい機能のみ実装するつもりで、フル機能のカバーまでは目指しません。

<img width="1756" height="1095" alt="imv" src="https://github.com/user-attachments/assets/759fbc9f-7a33-4a79-a780-fff8460a7bb7" />

## 対応画像形式
jpeg, png, gif(アニメーション表示もOK), bmp, tif, webp, dds, avif

## 基本操作
メインウィンドウ左側にフォルダツリーが表示され、フォルダをクリックすると右側にサムネイル一覧が表示されます。

### 大きい画像ウィンドウ表示

サムネイルをダブルクリック

### 画像ウィンドウ次ページ

マウスホイール下回転 または キーボード→キー

### 画像ウィンドウ前ページ

マウスホイール上回転 または キーボード←キー

### 設定画面

#### サムネイルを同時に読み込む数（スレッド数）

推奨は `0`（自動）で、論理プロセッサ数の半分になります。設定ファイルでの項目名は `ThumbnailLoadThreads` です。

| 値 | 向いている場合 |
|---|---|
| `0`（自動） | 通常はこのまま。SSD なら、ほぼ最大の速さになります |
| 自動より大きい値 | CPU の負荷が上がっても、少しでも速くしたい場合。論理プロセッサ数まで指定できます |
| `1`～`2` | HDD やネットワーク上のフォルダで、読み込みが遅い場合 |

#### サムネイルのキャッシュ

一度表示したサムネイルをディスクに保存し、次回から再利用します。設定は、左端のツールバーの歯車から変更できます。`ドキュメント\RadianTools\IMV\IMV.config.json` には、次の形で保存されます。

```json
"ThumbnailCacheInfo": {
  "Enabled": true,
  "Folder": "",
  "RetentionDays": 30,
  "MaxSizeMB": 1024,
  "Quality": 85,
  "SkipThresholdMs": 5
},
"ThumbnailCacheOnExit": "Wait",
```

| 設定 | 内容 |
|---|---|
| `Enabled` | キャッシュを使うかどうか |
| `Folder` | 保存先のフォルダー。空の場合は `%LOCALAPPDATA%\RadianTools\IMV` |
| `RetentionDays` | 最後に使ってから保存しておく日数（`0` は無期限） |
| `MaxSizeMB` | 最大サイズ（MB）。超えると、使った日時が古いものから削除（`0` は無制限） |
| `Quality` | 画質（1～100） |
| `SkipThresholdMs` | 元の画像からこの時間（ミリ秒）未満で作成できたサムネイルは保存せず、保存が不要なことだけを記録（`0` はすべて保存） |
| `ThumbnailCacheOnExit` | 終了時に登録が終わっていない場合の動作。`"Wait"` は完了を待ち、`"Discard"` は残りを破棄 |

元の画像を削除しても、サムネイルは期限かサイズの上限に達するまで残ります。設定画面の「キャッシュ管理」で、フォルダを選んで削除できます。設定も含めてすべて消す場合は、「キャッシュ・設定ファイルを全削除して終了」を使います。


## インストール・アンインストール
インストーラーはないので、適当なフォルダにZIP解凍して実行してください。

アンインストールは、歯車アイコンから設定画面を開き、
「キャッシュ・設定ファイルを全削除して終了」を実行した後に、EXEのあるフォルダを手動で消してください。

## ビルド

Visual Studio（「.NET デスクトップ開発」ワークロード）、または .NET 10 SDK 以降が必要です。

```powershell
winget install --id Microsoft.DotNet.SDK.10 -e
winget install --id Git.Git -e
```

ソースを取得してビルドします。コマンドはすべて PowerShell で実行します。

```powershell
git clone https://github.com/radian-jp/IMV.Avalonia.git
cd IMV.Avalonia
dotnet build IMV.Avalonia.slnx -p:Platform=x64
```

Visual Studio では `IMV.Avalonia.slnx` を開き、プラットフォームを `x64` にしてビルドします。

画像デコード用の DLL（`rsimage.dll`、`dav1d.dll`）は、ビルド済みのものを `src/RadianTools.UI.Avalonia` に含めています。アプリをビルドするだけなら、以下の環境は必要ありません。

## 配布用の exe を作る（NativeAOT）

.NET のインストールが不要で、起動の速い `IMV.exe` を作れます。Visual Studio のインストーラーで、「C++ によるデスクトップ開発」ワークロードを入れておきます（リンカーを使用）。

```powershell
$env:PATH += ";${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"
dotnet publish src/IMV.Avalonia/IMV.Avalonia.csproj -c Release -r win-x64 -o publish
```

1行目は、リンカーを探すツール（`vswhere.exe`）を見つけられるようにする設定で、その PowerShell を閉じるまで有効です。設定しないと、「`vswhere.exe` は、内部コマンドまたは外部コマンド…」と表示されて失敗する場合があります。

`publish` フォルダーの中身をすべて配布します。`IMV.exe` だけでは動きません。

## リリースの手順

バージョンのタグをプッシュすると、GitHub Actions（[release.yml](.github/workflows/release.yml)）が上の手順で発行し、`IMV_バージョン.zip` を添付したリリースの下書きを作ります。

1. `src/IMV.Avalonia/IMV.Avalonia.csproj` の `Version` を上げます。
2. [CHANGELOG.md](CHANGELOG.md) の「未リリース」を、`## 0.0.6 (2027-01-31)` のように、バージョンと日付に書き換えます。この部分がリリースの説明になります。
3. `docs` のマニュアルに、前のバージョンからの変更をまとめて反映します。「未リリース」だった内容と、前のタグからの差分（`git diff 0.0.5 -- src` など）を見て、説明と画面の画像を直します。
4. 発行した exe の動作とマニュアルの表示を確認し、コミットします。
5. バージョンと同じ名前のタグを付け、コミットと一緒にプッシュします。TortoiseGit では、プッシュ画面で「タグを含める」にチェックを入れます。

   ```powershell
   git tag 0.0.6
   git push origin main 0.0.6
   ```

6. GitHub の [Actions](https://github.com/radian-jp/IMV.Avalonia/actions) で完了を確認します。
7. [Releases](https://github.com/radian-jp/IMV.Avalonia/releases) にできた下書きの説明と zip を確認し、公開します。
8. Actions の画面で「マニュアルの公開」を選び、「Run workflow」で実行します。`docs` の内容が [Web マニュアル](https://radian-jp.github.io/IMV.Avalonia/)に反映されます。

タグと `Version` が違う場合や、`CHANGELOG.md` にそのバージョンの内容がない場合は、途中で止まります。

Actions の画面で「リリース」を選び、「Run workflow」で手動実行すると、リリースを作らずに zip だけを作れます。できた zip は、実行結果の画面からダウンロードできます。

## 画像デコード用 DLL の更新

`rsimage.dll` は、サブモジュール `external/rsimage` の [rsimage](https://github.com/radian-jp/rsimage)（Rust 製）からビルドします。更新する場合だけ、次の環境を用意します。

### 1. Visual Studio

Visual Studio のインストーラーで、「C++ によるデスクトップ開発」ワークロードを入れます（Rust と libjpeg-turbo のビルドに使用）。

### 2. コマンドラインツール

| ツール | 用途 |
|---|---|
| Rust（1.88 以降） | rsimage のビルド |
| CMake、NASM | libjpeg-turbo のビルド |
| pkg-config | dav1d の検出 |

```powershell
winget install --id Rustlang.Rustup -e
winget install --id Kitware.CMake -e
winget install --id NASM.NASM -e
winget install --id bloodrock.pkg-config-lite -e
```

インストール後、PowerShell を開き直してから、Rust のビルドターゲットを追加します。

```powershell
rustup target add x86_64-pc-windows-msvc
```

### 3. dav1d（AVIF のデコードに使用）

vcpkg でインストールします。`C:\vcpkg` は任意の場所に変更できます。

```powershell
git clone https://github.com/microsoft/vcpkg.git C:\vcpkg
C:\vcpkg\bootstrap-vcpkg.bat
C:\vcpkg\vcpkg.exe install dav1d:x64-windows
```

pkg-config が dav1d を見つけられるように、環境変数を設定します。

```powershell
[Environment]::SetEnvironmentVariable("PKG_CONFIG_PATH", "C:\vcpkg\installed\x64-windows\lib\pkgconfig", "User")
```

設定後、PowerShell を開き直し、次のコマンドでバージョンが表示されることを確認します。

```powershell
pkg-config --modversion dav1d
```

### 4. DLL の更新

rsimage を最新版にする場合は、先にサブモジュールを更新します。今の版のままビルドし直す場合は不要です。

```powershell
git submodule update --init --remote external/rsimage
```

バッチファイルを実行します。エクスプローラーからダブルクリックしても実行できます。

```powershell
.\src\RadianTools.UI.Avalonia\update_dll.bat
```

rsimage をビルドし、`rsimage.dll` と、vcpkg の `dav1d.dll` を `src/RadianTools.UI.Avalonia` にコピーします。サブモジュールが未取得の場合は、自動で取得します。初回は数分かかります。

更新後はアプリをビルドして動作を確認し、2つの DLL と `external/rsimage` の変更をまとめてコミットします。

### うまくいかないとき

| 症状 | 対処 |
|---|---|
| `cargo was not found` | Rust をインストールし、PowerShell を開き直す |
| `pkg-config was not found` | pkg-config をインストールし、PowerShell を開き直す |
| `dav1d was not found` | `pkg-config --modversion dav1d` の結果と、環境変数 `PKG_CONFIG_PATH` を確認する |
| `turbojpeg-sys` のビルドに失敗する | NASM と CMake が入っているか確認する。それでも失敗する場合は、環境変数 `CMAKE_GENERATOR` に `NMake Makefiles` を設定する |

## ライセンス

[Unlicense](LICENSE)

使用しているサードパーティ製ソフトウェアのライセンスは、[third-party-licenses](src/IMV.Avalonia/third-party-licenses/README.md) を参照してください。
