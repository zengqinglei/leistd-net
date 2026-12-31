import { Directive, input } from '@angular/core';
import { classes } from '@spartan-ng/helm/utils';

/**
 * 状态徽章前的圆点：用 `::before` 画一个小圆点，不插 DOM；`dotClass` 传 `before:bg-*` 定颜色，不传时随徽章文字色。
 * 由 `app-status-badge` 内部挂在 `hlmBadge` 上；页面的状态一律用该组件并传 `tone`（界面规范 §2.3），不直接挂本指令。
 */
@Directive({ selector: '[appStatusDot]' })
export class StatusDot {
  readonly dotClass = input('');

  constructor() {
    classes(
      () =>
        `before:size-1.5 before:shrink-0 before:rounded-full before:content-[''] ${this.dotClass() || 'before:bg-current'}`,
    );
  }
}
