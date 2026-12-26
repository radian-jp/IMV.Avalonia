<!-- 画面の説明に使う番号。<UiMark n="1" /> のように書く -->
<script setup lang="ts">
defineProps<{ n: string | number }>()
</script>

<template><span class="ui-mark">{{ n }}</span></template>

<style>
.ui-mark {
  display: inline-block;
  box-sizing: border-box;
  width: 20px;
  height: 20px;
  border-radius: 50%;
  background: #d92d20;
  color: #fff;
  font-size: 12px;
  font-weight: 700;
  line-height: 20px;
  text-align: center;
}

/* 狭い画面で、見出しの「番号」が折り返されないようにする */
.vp-doc th {
  white-space: nowrap;
}
</style>
