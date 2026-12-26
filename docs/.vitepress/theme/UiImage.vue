<!--
  画面の画像に、枠と番号を重ねて表示する。番号は marks の順に 1 から付く。
  <UiImage src="/main.png" alt="メインウィンドウ" :size="[984, 561]" :marks="[[36, 38, 250, 523], [40, 5, 96, 28, 'bottom']]" />
    size : 位置の基準にする画像の幅と高さ
    marks: 枠の [左, 上, 幅, 高さ, 番号の位置]。番号の位置は inside（省略時。枠の右下の内側）、top、bottom、left、right
-->
<script setup lang="ts">
import { withBase } from 'vitepress'
import UiMark from './UiMark.vue'

type Mark = [number, number, number, number, ('inside' | 'top' | 'bottom' | 'left' | 'right')?]

const props = defineProps<{ src: string; alt: string; size: [number, number]; marks: Mark[] }>()

const place = ([x, y, w, h]: Mark) => ({
  left: `${(x / props.size[0]) * 100}%`,
  top: `${(y / props.size[1]) * 100}%`,
  width: `${(w / props.size[0]) * 100}%`,
  height: `${(h / props.size[1]) * 100}%`
})
</script>

<template>
  <div class="ui-image">
    <img :src="withBase(src)" :alt="alt" :width="size[0]" :height="size[1]" />
    <div v-for="(mark, i) in marks" :key="i" class="frame" :style="place(mark)">
      <UiMark :n="i + 1" :class="mark[4] ?? 'inside'" />
    </div>
  </div>
</template>

<style scoped>
.ui-image {
  position: relative;
  margin: 24px 0;
}
.ui-image img {
  display: block;
  width: 100%;
  height: auto;
}
.frame {
  position: absolute;
  box-sizing: border-box;
  border: 2px solid #d92d20;
  border-radius: 3px;
}
.frame .ui-mark {
  position: absolute;
  box-shadow: 0 0 0 1px #fff;
}
.inside { bottom: 6px; right: 6px; }
.top { bottom: calc(100% + 3px); left: 50%; transform: translateX(-50%); }
.bottom { top: calc(100% + 3px); left: 50%; transform: translateX(-50%); }
.left { right: calc(100% + 3px); top: 50%; transform: translateY(-50%); }
.right { left: calc(100% + 3px); top: 50%; transform: translateY(-50%); }

@media (max-width: 639px) {
  .frame { border-width: 1px; }
  .frame .ui-mark {
    width: 14px;
    height: 14px;
    font-size: 9px;
    line-height: 14px;
  }
}
</style>
