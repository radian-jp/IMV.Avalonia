# 使用しているサードパーティ製ソフトウェア

| 名称 | バージョン | ライセンス | 文書 |
|---|---|---|---|
| Avalonia | 12.2.2 | MIT | Avalonia_license.txt, Avalonia_NOTICE.md |
| .NET ランタイム | 10.0 | MIT | dotnet_license.txt, dotnet_THIRD-PARTY-NOTICES.txt |
| ANGLE (Avalonia.Angle.Windows.Natives) | 2.1.27548.20260419 | BSD 系 | ANGLE_license.txt |
| HarfBuzzSharp | 8.3.1.3 | MIT | HarfBuzzSharp_license.txt, SkiaSharp_THIRD-PARTY-NOTICES.txt |
| LibVLC (VideoLAN.LibVLC.Windows) | 3.0.24 | LGPL-2.1-or-later | LibVLC_license.txt, LibVLC_AUTHORS.txt |
| LibVLCSharp | 3.10.2 | LGPL-2.1-or-later | LibVLCSharp_license.txt |
| MicroCom.Runtime | 0.11.7 | MIT | MicroCom_license.txt |
| Microsoft.Data.Sqlite.Core | 11.0.1 | MIT | Microsoft.Data.Sqlite_license.txt |
| SkiaSharp | 3.119.4 | MIT | SkiaSharp_license.txt, SkiaSharp_THIRD-PARTY-NOTICES.txt |
| SQLitePCLRaw | 3.0.5 | Apache-2.0 | SQLitePCLRaw_license.txt |
| Tmds.DBus.Protocol | 0.94.1 | MIT | Tmds.DBus.Protocol_license.txt |
| dav1d | 1.6.0 | BSD-2-Clause、ISC | dav1d_license.txt |
| libjpeg-turbo | - | BSD 系 | libjpeg-turbo-license.md |
| libwebp | - | BSD-3-Clause | libwebp-license.txt |
| rsimage が使用する Rust クレート | - | 文書を参照 | rsimage-third-party-licenses.txt |
| rav1e（特許のライセンス） | - | AOM Patent License 1.0 | rav1e-patents.txt |
| hayro に同梱のフォントなど（PDF の描画に使用） | - | BSD-3-Clause、CC0-1.0 | hayro-assets-licenses.txt |

## LibVLC / LibVLCSharp（LGPL）について

このアプリは、LibVLC と LibVLCSharp を改変せずに使用しています。

- LibVLC は独立した DLL として動的に読み込みます。`libvlc` フォルダーの DLL は、互換性のある別のビルドに差し替えられます。
- LibVLCSharp は、`dotnet build` の出力では独立した `LibVLCSharp.dll` で、互換性のある別のビルドに差し替えられます。
  `dotnet publish` で作る NativeAOT 版では `IMV.exe` に組み込まれます。差し替える場合は、https://github.com/radian-jp/IMV.Avalonia のソースコードで LibVLCSharp の参照を変更し、発行し直してください。

ローカルの動画の再生に使わないプラグイン（書き出し、通信、ディスクの再生、視覚効果など）は同梱していません。

ソースコードの入手先:

- LibVLC: https://code.videolan.org/videolan/vlc （タグ 3.0.24）、https://get.videolan.org/vlc/
- LibVLC の NuGet パッケージ: https://code.videolan.org/videolan/libvlc-nuget
- LibVLCSharp: https://code.videolan.org/videolan/LibVLCSharp
