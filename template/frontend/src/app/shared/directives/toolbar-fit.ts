import {
  afterEveryRender,
  afterNextRender,
  ChangeDetectorRef,
  DestroyRef,
  Directive,
  ElementRef,
  inject,
  signal,
} from '@angular/core';
import { buttonVariants } from '@spartan-ng/helm/button';

/**
 * 左组始终显示，按搜索框最小宽和各分面的自然宽度相加。右组常驻一把不可交互的展开态量尺，
 * 只渲染按钮标签和图标占位。收起时不读取图标按钮的宽度，临界点不会反复切换。
 */
@Directive({
  selector: '[appToolbarFit]',
  exportAs: 'appToolbarFit',
  host: {
    class: 'relative',
    '[attr.data-toolbar-fit]': "collapsed() ? 'collapsed' : 'expanded'",
  },
})
export class ToolbarFit {
  readonly collapsed = signal(false);
  private readonly host: HTMLElement = inject(ElementRef).nativeElement;
  private readonly ruler = document.createElement('div');
  private labels: string[] = [];
  private hasRange = false;

  constructor() {
    const cd = inject(ChangeDetectorRef);
    const resize = new ResizeObserver(() => cd.markForCheck());
    const changes = new MutationObserver(() => cd.markForCheck());
    afterNextRender(() => {
      const clip = document.createElement('div');
      clip.className = 'invisible absolute inset-x-0 top-0 h-0 overflow-hidden';
      clip.inert = true;
      this.ruler.className = 'flex w-max gap-2';
      clip.append(this.ruler);
      this.host.append(clip);
      resize.observe(this.host);
      resize.observe(this.ruler);
      changes.observe(this.host, { childList: true, characterData: true, subtree: true });
      changes.observe(document.documentElement, { attributeFilter: ['lang'] });
      void document.fonts.ready.then(() => cd.markForCheck());
    });
    afterEveryRender(() => this.measure());
    inject(DestroyRef).onDestroy(() => {
      resize.disconnect();
      changes.disconnect();
    });
  }

  private measure(): void {
    if (!this.ruler.isConnected || !this.host.clientWidth) return;
    const left = this.host.querySelector<HTMLElement>('[data-toolbar-left]');
    const actions = this.host.querySelectorAll<HTMLElement>('[data-toolbar-action]');
    const labels = Array.from(actions, (button) => button.ariaLabel!);
    const hasRange = !!this.host.querySelector('[data-toolbar-range]');
    if (
      hasRange !== this.hasRange ||
      labels.length !== this.labels.length ||
      labels.some((label, i) => label !== this.labels[i])
    ) {
      this.labels = labels;
      this.hasRange = hasRange;
      this.ruler.replaceChildren(
        ...labels.map((label, index) => {
          const span = document.createElement('span');
          span.className = buttonVariants();
          const icon = document.createElement('span');
          icon.dataset['icon'] = 'inline-start';
          icon.className = 'size-4';
          span.append(icon, label);
          if (actions[index].hasAttribute('data-chevron')) {
            const chevron = icon.cloneNode() as HTMLElement;
            chevron.dataset['icon'] = 'inline-end';
            span.append(chevron);
          }
          return span;
        }),
      );
      if (hasRange) {
        const range = document.createElement('span');
        range.className = 'w-[20rem] md:w-[18rem]';
        this.ruler.prepend(range);
      }
    }
    let width = this.ruler.getBoundingClientRect().width;
    if (left) {
      const controls = Array.from(left.children, (child) => child as HTMLElement);
      const gap = parseFloat(getComputedStyle(left).columnGap);
      width += parseFloat(getComputedStyle(this.host).columnGap) + gap * (controls.length - 1);
      for (const control of controls) {
        width += control.matches('hlm-input-group')
          ? parseFloat(getComputedStyle(control).minWidth)
          : control.scrollWidth;
      }
    }
    this.collapsed.set(this.host.clientWidth < 640 || width > this.host.clientWidth);
  }
}
