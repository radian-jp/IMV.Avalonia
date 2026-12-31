# IMV.Avalonia

Windows 用の画像・動画ビューアーです。フォルダツリーとサムネイル一覧から選んで、見開きで読めます。

- **見開き表示**: 2ページを並べて表示。右開き・左開きの両方に対応し、漫画や電子書籍の画像も読みやすい
- **拡大と回転**: 見開きのまま拡大して動かしたり、ページを掴んで好きな角度に回したりできる
- **ZIP、PDF、複数ページの TIFF をそのまま閲覧**: ZIP は解凍せずに、PDF や TIFF はページを画像として、フォルダと同じように開ける
- **サムネイルが速い**: 複数の画像を同時に読み込み、一度作ったサムネイルは保存して再利用
- **スマートフォンの写真も**: USB でつないだスマートフォンの写真を、PC にコピーせずに一覧から選んで見られる
- **動画も同じ画面で**: 画像と動画を並べて一覧表示し、ホイールで続けて見られる。GIF と WebP のアニメーションにも対応
- **新しい形式にも対応**: AVIF、WebP、DDS を追加ソフトなしで表示
- **インストール不要**: ZIP を解凍して実行するだけ。.NET の導入も不要

**[ダウンロード](https://github.com/radian-jp/IMV.Avalonia/releases/latest)** ｜ **[マニュアル](https://radian-jp.github.io/IMV.Avalonia/)** ｜ [更新履歴](CHANGELOG.md)

操作や設定の説明は、マニュアルをご覧ください。

基本機能は、けんじ氏作成のフリーソフト [Leeyes](http://www3.tokai.or.jp/boxes/leeyes/) を参考にしています。フル機能のカバーは目指さず、自分の欲しい機能を中心に開発しています。

<img width="1062" height="732" alt="imv" src="docs/public/overview.png" />

<img width="1920" height="1080" alt="imv_vs_explorer" src="https://github.com/user-attachments/assets/ec1428af-40ae-4140-bba3-5bbb8c0f1af1" />

## 対応形式

| 種類 | 拡張子 |
|---|---|
| 画像 | jpg、jpeg、png、gif、bmp、tif、tiff、webp、dds、avif |
| 動画 | mp4、avi、wmv、mov、mpeg、mpg |
| 圧縮ファイル | zip |
| 文書 | pdf（パスワード付きを除く） |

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

画像デコード用の DLL（`rsimage.dll`、`dav1d.dll`）は、ビルド済みのものを `src/RadianTools.UI.Avalonia` に含めています。Win32 の定義も、出力済みのものを含めています。アプリをビルドするだけなら、サブモジュールや、以下の環境は必要ありません。

### テスト

画面を使わずに確認できる処理（アドレスの解釈、ZIP・PDF・TIFF の判定と読み込み、画像とアニメーションの展開、サムネイルのキャッシュ、フォルダの履歴、設定ファイルの形式）は、自動テストで確認できます。

```powershell
dotnet test IMV.Avalonia.slnx
```

テストは、共通ライブラリ用（`tests/RadianTools.UI.Avalonia.Tests`）とアプリ用（`tests/IMV.Tests`）に分かれています。上のコマンドで、両方を実行します。

Visual Studio では、「テスト エクスプローラー」から実行します。

画面の操作や、USB メモリなどの機器が必要な項目は、[手動テストの一覧](tests/MANUAL_TESTS.md)に、確認の記録と一緒にまとめています。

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

1. 使用しているライブラリに、既知の脆弱性がないかを確認します。

   ```powershell
   dotnet list src/IMV.Avalonia package --vulnerable --include-transitive
   cargo audit --file external/rsimage/Cargo.lock
   ```

   `cargo audit` は、`cargo install cargo-audit --locked` で入れておきます。見つかった場合は、IMV で使っている部分に影響するかを調べ、影響するものは更新してからリリースします。影響しないと判断済みのものは、[DECISIONS.md](DECISIONS.md) にあります。LibVLC と dav1d は対象に含まれないため、公式サイトで更新の情報を確認します。
2. `src/IMV.Avalonia/IMV.Avalonia.csproj` の `Version` を上げます。
3. [CHANGELOG.md](CHANGELOG.md) の「未リリース」を、`## 0.0.6 (2027-01-31)` のように、バージョンと日付に書き換えます。この部分がリリースの説明になります。
4. `docs` のマニュアルに、前のバージョンからの変更をまとめて反映します。「未リリース」だった内容と、前のタグからの差分（`git diff 0.0.5 -- src` など）を見て、説明と画面の画像を直します。
5. 自動テストを実行し、[手動テストの一覧](tests/MANUAL_TESTS.md)のうち変更に関係する項目を確認します。発行した exe の動作とマニュアルの表示を確認して、コミットします。
6. バージョンと同じ名前のタグを付け、コミットと一緒にプッシュします。TortoiseGit では、プッシュ画面で「タグを含める」にチェックを入れます。

   ```powershell
   git tag 0.0.6
   git push origin main 0.0.6
   ```

7. GitHub の [Actions](https://github.com/radian-jp/IMV.Avalonia/actions) で完了を確認します。
8. [Releases](https://github.com/radian-jp/IMV.Avalonia/releases) にできた下書きの説明と zip を確認し、公開します。
9. Actions の画面で「マニュアルの公開」を選び、「Run workflow」で実行します。`docs` の内容が [Web マニュアル](https://radian-jp.github.io/IMV.Avalonia/)に反映されます。

タグと `Version` が違う場合や、`CHANGELOG.md` にそのバージョンの内容がない場合は、途中で止まります。

Actions の画面で「リリース」を選び、「Run workflow」で手動実行すると、リリースを作らずに zip だけを作れます。できた zip は、実行結果の画面からダウンロードできます。

## 画像デコード用 DLL の更新

`rsimage.dll` は、サブモジュール `external/rsimage` の [rsimage](https://github.com/radian-jp/rsimage)（Rust 製）からビルドします。更新する場合だけ、次の環境を用意します。

### 1. Visual Studio

Visual Studio のインストーラーで、「C++ によるデスクトップ開発」ワークロードを入れます（Rust と libjpeg-turbo のビルドに使用）。

### 2. コマンドラインツール

| ツール | 用途 |
|---|---|
| Rust（1.92 以降） | rsimage のビルド |
| CMake | libjpeg-turbo のビルド |
| NASM | libjpeg-turbo と rav1e（AVIF の圧縮）のビルド |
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
C:\vcpkg\vcpkg.exe install dav1d:x64-windows-static-crt --overlay-triplets=external/vcpkg-triplets
```

Visual C++ の部品（`VCRUNTIME140.dll`）がない PC でも動くよう、部品を DLL の中に組み込む設定（`external/vcpkg-triplets`）でビルドします。今の `dav1d.dll` は 1.6.0 です。dav1d 1.5.4 以前は Visual C++ 14.52 でビルドできないため、前に入れた vcpkg を使う場合は、先に新しくします。

```powershell
git -C C:\vcpkg pull
C:\vcpkg\bootstrap-vcpkg.bat
C:\vcpkg\vcpkg.exe upgrade dav1d:x64-windows-static-crt --overlay-triplets=external/vcpkg-triplets --no-dry-run
```

RAM ディスクに置いた vcpkg では、最後のコピーで失敗することがあります（`Install data not found`）。

pkg-config が dav1d を見つけられるように、環境変数を設定します。

```powershell
[Environment]::SetEnvironmentVariable("PKG_CONFIG_PATH", "C:\vcpkg\installed\x64-windows-static-crt\lib\pkgconfig", "User")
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

`external/rsimage/third-party-licenses` のライセンス文が変わった場合は、`src/IMV.Avalonia/third-party-licenses` にも反映します（`THIRD_PARTY_LICENSES.txt` は、`rsimage-third-party-licenses.txt` という名前で置きます）。文書が増えた場合は、そのフォルダの `README.md` の表にも加えます。

更新後はアプリをビルドして動作を確認し、2つの DLL、ライセンス文、`external/rsimage` の変更をまとめてコミットします。

### うまくいかないとき

| 症状 | 対処 |
|---|---|
| `cargo was not found` | Rust をインストールし、PowerShell を開き直す |
| `pkg-config was not found` | pkg-config をインストールし、PowerShell を開き直す |
| `dav1d was not found` | `pkg-config --modversion dav1d` の結果と、環境変数 `PKG_CONFIG_PATH` を確認する |
| `needs VCRUNTIME140.dll` | 環境変数 `PKG_CONFIG_PATH` が、`x64-windows-static-crt` のフォルダを指しているか確認する |
| `turbojpeg-sys` のビルドに失敗する | NASM と CMake が入っているか確認する。それでも失敗する場合は、環境変数 `CMAKE_GENERATOR` に `NMake Makefiles` を設定する |

## Win32 の定義の更新

Win32 や COM の定義（`Windows/Interop/CppTypes.cs`）は、サブモジュール `external/Cpp2CS` の [Cpp2CS](https://github.com/radian-jp/Cpp2CS) で出力しています。Visual Studio の「C++ によるデスクトップ開発」ワークロードが必要です。

1. `src/RadianTools.UI.Avalonia/Windows/Interop/CppTypes.config.json` に、使いたい関数や定数などを加える（書き方は Cpp2CS の README を参照）
2. バッチファイルを実行する。サブモジュールが未取得の場合は、自動で取得する

```powershell
.\src\RadianTools.UI.Avalonia\update_cpptypes.bat
```

出力は、入っている Windows SDK の版によって変わることがあります。`CppTypes.cs` の差分を確認してからコミットします。

Cpp2CS を最新版にする場合は、先にサブモジュールを更新し、`external/Cpp2CS` の変更も一緒にコミットします。

```powershell
git submodule update --init --remote external/Cpp2CS
```

## ライセンス

[Unlicense](LICENSE)

使用しているサードパーティ製ソフトウェアのライセンスは、[third-party-licenses](src/IMV.Avalonia/third-party-licenses/README.md) を参照してください。
