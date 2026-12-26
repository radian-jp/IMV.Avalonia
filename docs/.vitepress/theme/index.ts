import type { Theme } from 'vitepress'
import DefaultTheme from 'vitepress/theme'
import UiImage from './UiImage.vue'
import UiMark from './UiMark.vue'

export default {
  extends: DefaultTheme,
  enhanceApp({ app }) {
    app.component('UiImage', UiImage)
    app.component('UiMark', UiMark)
  }
} satisfies Theme
