# 使用しているサードパーティ製ソフトウェア

| 名称 | バージョン | ライセンス | 文書 |
|---|---|---|---|
| Avalonia | 12.2.2 | MIT | Avalonia_license.txt, Avalonia_NOTICE.md |
| Avalonia.Labs.Gif | 12.2.0 | MIT | Avalonia.Labs_license.txt |
| ANGLE (Avalonia.Angle.Windows.Natives) | 2.1.27548.20260419 | BSD 系 | ANGLE_license.txt |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | CommunityToolkit.Mvvm_license.txt |
| HarfBuzzSharp | 8.3.1.3 | MIT | HarfBuzzSharp_license.txt, SkiaSharp_THIRD-PARTY-NOTICES.txt |
| LibVLC (VideoLAN.LibVLC.Windows) | 3.0.24 | LGPL-2.1-or-later | LibVLC_license.txt, LibVLC_AUTHORS.txt |
| LibVLCSharp | 3.10.2 | LGPL-2.1-or-later | LibVLCSharp_license.txt |
| MicroCom.Runtime | 0.11.7 | MIT | MicroCom_license.txt |
| SkiaSharp | 3.119.4 | MIT | SkiaSharp_license.txt, SkiaSharp_THIRD-PARTY-NOTICES.txt |
| System.Management | 11.0.1 | MIT | System.Management_license.txt |
| Tmds.DBus.Protocol | 0.94.1 | MIT | Tmds.DBus.Protocol_license.txt |
| dav1d | - | BSD-2-Clause | dav1d_license.txt |
| libjpeg-turbo | - | BSD 系 | libjpeg-turbo-license.md |
| rsimage が使用する Rust クレート | - | 文書を参照 | rsimage-third-party-licenses.txt |

## LibVLC / LibVLCSharp（LGPL）について

このアプリは、LibVLC と LibVLCSharp を改変せずに、独立した DLL として動的に読み込んで使用しています。
`libvlc` フォルダーの DLL と `LibVLCSharp.dll` は、互換性のある別のビルドに差し替えられます。
再生に使わないプラグイン（書き出し、配信、視覚効果など）は同梱していません。

ソースコードの入手先:

- LibVLC: https://code.videolan.org/videolan/vlc （タグ 3.0.24）、https://get.videolan.org/vlc/
- LibVLC の NuGet パッケージ: https://code.videolan.org/videolan/libvlc-nuget
- LibVLCSharp: https://code.videolan.org/videolan/LibVLCSharp
