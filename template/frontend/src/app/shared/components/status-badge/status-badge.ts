import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideInfo } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmTooltip } from '@spartan-ng/helm/tooltip';

import { StatusDot } from '../../directives/status-dot';

import type { BadgeVariants } from '@spartan-ng/helm/badge';

/** 状态只用有限的语义变体（界面规范 §2.3），不含 ghost、link。 */
export type StatusBadgeVariant = Exclude<
  BadgeVariants['variant'],
  'ghost' | 'link' | null | undefined
>;

let nextReasonId = 0;

/**
 * 状态徽章，带状态圆点。非正常状态有记录原因时传 `reason`：整枚徽章变成可聚焦按钮，尾部带 i 图标，
 * 悬停或聚焦时用 Tooltip 显示原因，读屏经 `aria-describedby` 读到同一段文字。
 *
 * Tooltip 不响应触摸，所以完整原因还要在详情正文里给出（`hlmAlert`），这里只是列表中的就近入口。
 * 按钮本身没有动作；所在行可点击时，行的点击处理要忽略来自 `button` 的点击。
 */
@Component({
  selector: 'app-status-badge',
  imports: [HlmBadge, StatusDot, HlmTooltip, NgIcon],
  providers: [provideIcons({ lucideInfo })],
  templateUrl: './status-badge.html',
  host: { class: 'inline-flex max-w-full min-w-0 align-middle' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StatusBadge {
  readonly label = input.required<string>();
  readonly variant = input<StatusBadgeVariant>('secondary');
  /** 非正常状态的原因；为空时就是普通徽章。 */
  readonly reason = input<string | null>();
  protected readonly reasonId = `status-badge-reason-${nextReasonId++}`;
}
