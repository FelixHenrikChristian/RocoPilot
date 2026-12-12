<script setup lang="ts">
import type { ThemeDocHero } from 'vuepress-theme-plume'
import VPButton from '@theme/VPButton.vue'
import VPImage from '@theme/VPImage.vue'
import { computed } from 'vue'
import GlassSurface from './GlassSurface.vue'

interface HeroAction {
  theme?: 'brand' | 'alt'
  text: string
  link?: string
  target?: string
  rel?: string
  icon?: string
  suffixIcon?: string
}

const props = defineProps<{
  full?: boolean
  index?: number
  onlyOnce?: boolean
  hero?: ThemeDocHero & { actions?: HeroAction[] }
}>()

const heroData = computed(() => props.hero ?? {})
const actions = computed(() => heroData.value.actions ?? [])

const lamps = [
  { id: 'treehouse', left: '62.7%', top: '30.8%', size: '18%', duration: '5.4s', delay: '0s', strength: 1 },
  { id: 'lantern-left', left: '56.5%', top: '34.7%', size: '13%', duration: '4.3s', delay: '-1.4s', strength: 0.95 },
  { id: 'lantern-right', left: '70.0%', top: '38.0%', size: '13%', duration: '5.9s', delay: '-2.8s', strength: 0.95 },
  { id: 'castle-mid', left: '42.0%', top: '37.5%', size: '20%', duration: '6.8s', delay: '-0.9s', strength: 0.72 },
  { id: 'castle-top', left: '41.2%', top: '29.6%', size: '11%', duration: '5.1s', delay: '-3.1s', strength: 0.65 },
]

const fireflies = [
  { id: 1, left: '51%', top: '20%', size: '3px', dx: '8px', dy: '-14px', duration: '8.4s', delay: '-1.2s' },
  { id: 2, left: '74%', top: '22%', size: '3px', dx: '-7px', dy: '-12px', duration: '9.6s', delay: '-4.1s' },
  { id: 3, left: '65%', top: '14%', size: '2.5px', dx: '6px', dy: '-10px', duration: '10.8s', delay: '-2.6s' },
  { id: 4, left: '31%', top: '26%', size: '2.5px', dx: '-8px', dy: '-11px', duration: '9.1s', delay: '-5.4s' },
  { id: 5, left: '58%', top: '43%', size: '3px', dx: '9px', dy: '-9px', duration: '7.6s', delay: '-0.8s' },
  { id: 6, left: '79%', top: '32%', size: '2.5px', dx: '7px', dy: '-13px', duration: '10.2s', delay: '-6.5s' },
  { id: 7, left: '47%', top: '25%', size: '2px', dx: '-6px', dy: '-10px', duration: '8.9s', delay: '-3.3s' },
  { id: 8, left: '24%', top: '42%', size: '2.5px', dx: '-5px', dy: '-12px', duration: '11.2s', delay: '-7.2s' },
]
</script>

<template>
  <section class="rp-island-hero" :class="{ full: props.full, once: props.onlyOnce }">
    <div class="rp-hero-inner">
      <div class="rp-hero-main">
        <h1 class="rp-hero-heading">
          <span v-if="heroData.name" class="rp-hero-name clip" v-html="heroData.name" />
          <span v-if="heroData.text" class="rp-hero-text" v-html="heroData.text" />
        </h1>
        <p v-if="heroData.tagline" class="rp-hero-tagline" v-html="heroData.tagline" />

        <div v-if="actions.length" class="rp-hero-actions">
          <div class="rp-hero-action">
            <VPButton
              v-for="action in actions"
              :key="action.link || action.text"
              tag="a"
              size="medium"
              :theme="action.theme"
              :href="action.link"
              :target="action.target"
              :rel="action.rel"
              :icon="action.icon"
              :suffix-icon="action.suffixIcon"
            >
              <GlassSurface
                :tinted="action.theme === 'brand'"
                trigger=".vp-button"
                except=".rp-hero-actions, .vp-nav"
              />
              <span>{{ action.text }}</span>
            </VPButton>
          </div>
        </div>
      </div>

      <div v-if="heroData.image" class="rp-hero-visual">
        <div class="rp-island-stage">
          <VPImage class="rp-island-img" :image="heroData.image" />

          <!-- 仅深色模式生效：锁定灯火坐标的温馨暖光呼吸 + 细腻暖金萤火微粒（零雾感、零穿底） -->
          <div class="rp-warm-lights" aria-hidden="true">
            <div class="rp-hearth-warmth" />
            <span
              v-for="lamp in lamps"
              :key="lamp.id"
              class="rp-lamp"
              :style="{
                left: lamp.left,
                top: lamp.top,
                width: lamp.size,
                height: lamp.size,
                '--lamp-duration': lamp.duration,
                '--lamp-delay': lamp.delay,
                '--lamp-strength': lamp.strength,
              }"
            />
            <span
              v-for="fly in fireflies"
              :key="fly.id"
              class="rp-firefly"
              :style="{
                left: fly.left,
                top: fly.top,
                width: fly.size,
                height: fly.size,
                '--fly-dx': fly.dx,
                '--fly-dy': fly.dy,
                '--fly-duration': fly.duration,
                '--fly-delay': fly.delay,
              }"
            />
          </div>
        </div>
      </div>
    </div>
  </section>
</template>

<style>
.rp-island-hero {
  position: relative;
  box-sizing: border-box;
  display: flex;
  align-items: center;
  justify-content: center;
  width: 100%;
  margin-top: calc((var(--vp-nav-height) + var(--vp-layout-top-height, 0px)) * -1);
  padding: calc(var(--vp-nav-height) + var(--vp-layout-top-height, 0px) + 28px) 24px 68px;
  overflow-x: clip;
}

.rp-island-hero.full {
  min-height: 100vh;
  min-height: 100svh;
}

.rp-island-hero.full.once {
  min-height: calc(100vh - var(--vp-footer-height, 0px));
}

.rp-hero-inner {
  display: flex;
  flex-direction: column;
  align-items: center;
  width: 100%;
  max-width: 1152px;
  margin: 0 auto;
  gap: 24px;
  text-align: center;
}

.rp-hero-main {
  position: relative;
  z-index: 2;
  order: 2;
}

.rp-hero-heading {
  display: flex;
  flex-direction: column;
  margin: 0;
}

.rp-hero-name,
.rp-hero-text {
  width: fit-content;
  max-width: 392px;
  margin: 0 auto;
  font-size: 34px;
  font-weight: 700;
  line-height: 42px;
  letter-spacing: -0.4px;
  white-space: pre-wrap;
}

.rp-hero-name {
  color: var(--vp-home-hero-name-color);
}

.rp-hero-name.clip {
  background: var(--vp-home-hero-name-background);
  -webkit-background-clip: text;
  background-clip: text;
  -webkit-text-fill-color: var(--vp-home-hero-name-color);
}

.rp-hero-text {
  color: var(--vp-home-hero-text, var(--vp-c-text-1));
}

.rp-hero-tagline {
  max-width: 392px;
  margin: 0 auto;
  padding-top: 10px;
  font-size: 17px;
  font-weight: 500;
  line-height: 28px;
  color: var(--vp-home-hero-tagline, var(--vp-c-text-2));
  white-space: pre-wrap;
}

.rp-hero-actions {
  display: flex;
  flex-wrap: wrap;
  justify-content: center;
  padding-top: 24px;
  margin: -6px;
}

.rp-hero-action {
  display: flex;
  flex-wrap: wrap;
  justify-content: center;
  gap: 12px;
  padding: 6px;
}

.rp-hero-visual {
  order: 1;
  display: flex;
  align-items: center;
  justify-content: center;
  width: 100%;
}

.rp-island-stage {
  position: relative;
  width: min(320px, 84vw);
  aspect-ratio: 1;
}

.rp-island-img {
  display: block;
  width: 100%;
  height: 100%;
  object-fit: contain;
  -webkit-mask-image: radial-gradient(closest-side, #000 84%, transparent 100%);
  mask-image: radial-gradient(closest-side, #000 84%, transparent 100%);
  mix-blend-mode: multiply;
}

[data-theme="dark"] .rp-island-img {
  /* 深色图本身基于 #1B1B1F 原生绘制，normal 模式避免任何光晕穿透暗部岩石导致起雾 */
  mix-blend-mode: normal;
}

/* 浅色模式保持纯净白昼画风，隐藏夜间灯火层 */
.rp-warm-lights {
  display: none;
}

[data-theme="dark"] .rp-warm-lights {
  display: block;
  position: absolute;
  inset: 0;
  pointer-events: none;
}

/* 仅围绕树屋与城堡窗火的一小片克制暖琥珀烛光溢出，closest-side 保证抵达盒边界前已彻底归零、绝不裁切 */
[data-theme="dark"] .rp-hearth-warmth {
  position: absolute;
  inset: -24%;
  mix-blend-mode: screen;
  background:
    radial-gradient(circle closest-side at 56% 40%, rgb(255 168 70 / 0.14) 0%, rgb(255 128 38 / 0.05) 45%, transparent 82%),
    radial-gradient(circle closest-side at 45% 42%, rgb(255 178 88 / 0.08) 0%, transparent 56%);
  animation: rp-hearth-breathe 7.2s ease-in-out infinite;
}

/* 精准锚定在树屋门口、悬挂提灯与城堡窗户上的独立暖烛微光 */
[data-theme="dark"] .rp-lamp {
  position: absolute;
  transform: translate(-50%, -50%);
  border-radius: 50%;
  mix-blend-mode: screen;
  background: radial-gradient(
    circle,
    rgb(255 224 150 / 0.50) 0%,
    rgb(255 168 62 / 0.24) 36%,
    rgb(255 124 34 / 0.06) 66%,
    transparent 100%
  );
  opacity: calc(var(--lamp-strength, 1) * 0.82);
  animation: rp-lamp-flicker var(--lamp-duration, 5s) ease-in-out var(--lamp-delay, 0s) infinite;
}

/* 清晰细小的暖金萤火微粒（点光源，无大片模糊雾感） */
[data-theme="dark"] .rp-firefly {
  position: absolute;
  border-radius: 50%;
  background: #fff3cf;
  box-shadow:
    0 0 4px 1px rgb(255 198 92 / 0.90),
    0 0 11px 2px rgb(255 148 42 / 0.40);
  opacity: 0;
  animation: rp-firefly-drift var(--fly-duration, 9s) ease-in-out var(--fly-delay, 0s) infinite;
}

/* 深色模式主按钮高对比度，交互克制利落 */
[data-theme="dark"] .rp-island-hero .vp-button.brand {
  color: #0b1620 !important;
  transition: transform 0.2s ease, box-shadow 0.2s ease, background-color 0.2s ease;
}

[data-theme="dark"] .rp-island-hero .vp-button.brand:hover {
  transform: translateY(-1px);
  box-shadow: 0 8px 22px var(--vp-c-brand-soft);
}

@media (min-width: 640px) {
  .rp-island-hero {
    padding: calc(var(--vp-nav-height) + var(--vp-layout-top-height, 0px) + 32px) 48px 72px;
  }

  .rp-hero-name,
  .rp-hero-text {
    max-width: 576px;
    font-size: 48px;
    line-height: 56px;
  }

  .rp-hero-tagline {
    max-width: 576px;
    padding-top: 12px;
    font-size: 20px;
    line-height: 32px;
  }

  .rp-hero-actions {
    padding-top: 32px;
  }

  .rp-island-stage {
    width: 360px;
  }
}

@media (min-width: 960px) {
  .rp-island-hero {
    padding: calc(var(--vp-nav-height) + var(--vp-layout-top-height, 0px) + 24px) 64px 76px;
  }

  .rp-hero-inner {
    flex-direction: row;
    justify-content: space-between;
    gap: 32px;
    text-align: left;
  }

  .rp-hero-main {
    order: 1;
    flex: 1 1 52%;
    max-width: 560px;
  }

  .rp-hero-name,
  .rp-hero-text {
    margin: 0;
    font-size: 56px;
    line-height: 64px;
  }

  .rp-hero-tagline {
    margin: 0;
    font-size: 22px;
    line-height: 34px;
  }

  .rp-hero-actions,
  .rp-hero-action {
    justify-content: flex-start;
  }

  .rp-hero-visual {
    order: 2;
    flex: 0 0 44%;
    width: auto;
  }

  .rp-island-stage {
    width: 400px;
  }
}

@media (min-width: 1200px) {
  .rp-island-stage {
    width: 460px;
  }
}

@keyframes rp-hearth-breathe {
  0%, 100% {
    opacity: 0.78;
    transform: scale(0.99);
  }
  50% {
    opacity: 1;
    transform: scale(1.02);
  }
}

@keyframes rp-lamp-flicker {
  0%, 100% {
    opacity: calc(var(--lamp-strength, 1) * 0.62);
    transform: translate(-50%, -50%) scale(0.94);
  }
  38% {
    opacity: calc(var(--lamp-strength, 1) * 0.96);
    transform: translate(-50%, -50%) scale(1.06);
  }
  68% {
    opacity: calc(var(--lamp-strength, 1) * 0.76);
    transform: translate(-50%, -50%) scale(0.98);
  }
}

@keyframes rp-firefly-drift {
  0% {
    opacity: 0;
    transform: translate(0, 4px) scale(0.7);
  }
  22% {
    opacity: 0.88;
    transform: translate(calc(var(--fly-dx, 6px) * 0.4), calc(var(--fly-dy, -12px) * 0.35)) scale(1);
  }
  55% {
    opacity: 0.42;
    transform: translate(calc(var(--fly-dx, 6px) * 0.85), calc(var(--fly-dy, -12px) * 0.7)) scale(0.85);
  }
  78% {
    opacity: 0.95;
    transform: translate(var(--fly-dx, 6px), var(--fly-dy, -12px)) scale(1.08);
  }
  100% {
    opacity: 0;
    transform: translate(calc(var(--fly-dx, 6px) * 1.1), calc(var(--fly-dy, -12px) * 1.25)) scale(0.65);
  }
}

@media (prefers-reduced-motion: reduce) {
  [data-theme="dark"] .rp-hearth-warmth,
  [data-theme="dark"] .rp-lamp {
    animation: none;
  }

  [data-theme="dark"] .rp-firefly {
    animation: none;
    opacity: 0.55;
  }
}
</style>
