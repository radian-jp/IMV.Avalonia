import { defineConfig } from 'vitepress'

const repo = 'https://github.com/radian-jp/IMV.Avalonia'

export default defineConfig({
  lang: 'ja',
  title: 'IMV',
  description: 'Windows 用の画像・動画ビューアー IMV のマニュアル',
  base: '/IMV.Avalonia/', // GitHub Pages の https://radian-jp.github.io/IMV.Avalonia/ に合わせる

  markdown: {
    anchor: {
      // 既定では「ド」などの濁点が別の文字に分かれ、見出しへのリンクが一致しないため、そのままの文字を使う
      slugify: (text) =>
        text.normalize('NFC').trim().toLowerCase().replace(/[\s!-/:-@[-`{-~（）「」、。]+/g, '-').replace(/^-+|-+$/g, '').replace(/^(\d)/, '_$1')
    }
  },

  themeConfig: {
    sidebar: [
      { text: 'はじめに', link: '/' },
      { text: '画面と基本操作', link: '/basic' },
      { text: '画像と動画の表示', link: '/viewer' },
      { text: '設定', link: '/settings' },
      { text: '更新履歴', link: '/changelog' }
    ],
    socialLinks: [{ icon: 'github', link: repo }],

    search: {
      provider: 'local',
      options: {
        miniSearch: {
          options: {
            // 日本語は空白で区切られないため、2文字ずつに分けて検索できるようにする
            tokenize: (text) =>
              (text.toLowerCase().match(/[a-z0-9_.]+|[^\x00-\x7f\s、。（）「」・：～]+/g) ?? []).flatMap((word) =>
                /^[\x00-\x7f]/.test(word) || word.length <= 2
                  ? [word]
                  : Array.from({ length: word.length - 1 }, (_, i) => word.slice(i, i + 2))
              )
          },
          searchOptions: { combineWith: 'AND', fuzzy: false, prefix: true }
        },
        translations: {
          button: { buttonText: '検索', buttonAriaLabel: '検索' },
          modal: {
            displayDetails: '詳細を表示',
            resetButtonTitle: '消去',
            backButtonTitle: '閉じる',
            noResultsText: '見つかりませんでした：',
            footer: { selectText: '開く', navigateText: '移動', closeText: '閉じる' }
          }
        }
      }
    },

    outline: { label: 'このページの内容', level: [2, 3] },
    docFooter: { prev: '前のページ', next: '次のページ' },
    darkModeSwitchLabel: '表示モード',
    lightModeSwitchTitle: 'ライトモードにする',
    darkModeSwitchTitle: 'ダークモードにする',
    sidebarMenuLabel: 'メニュー',
    returnToTopLabel: '先頭に戻る',
    skipToContentLabel: '本文へ移動',
    notFound: {
      title: 'ページが見つかりません',
      quote: 'アドレスが変わったか、削除された可能性があります。',
      linkText: '最初のページへ'
    }
  }
})
