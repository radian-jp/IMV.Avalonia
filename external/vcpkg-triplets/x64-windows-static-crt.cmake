# DLL にし、Visual C++ の実行用の部品（VCRUNTIME140.dll）は中に組み込む。
# 部品が入っていない PC では、必要とする DLL を読み込めず、画像がすべて表示できなくなるため。
set(VCPKG_TARGET_ARCHITECTURE x64)
set(VCPKG_CRT_LINKAGE static)
set(VCPKG_LIBRARY_LINKAGE dynamic)

# dav1d 1.5.3 は、Visual C++ 14.52 ではビルドできない（stdatomic.h の __has_include_next がエラーになる）
set(VCPKG_PLATFORM_TOOLSET_VERSION 14.44)
