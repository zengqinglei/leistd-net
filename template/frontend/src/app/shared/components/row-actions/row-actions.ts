import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
//#if (IncludeLocalization)
import { TranslocoDirective } from '@jsverse/transloco';
//#endif
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideEllipsis } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmSpinner } from '@spartan-ng/helm/spinner';
import { HlmTooltipImports } from '@spartan-ng/helm/tooltip';

//#if (!IncludeLocalization)
import { englishText } from '../../utils/english-text';
//#endif
import { smViewportSignal } from '../../utils/table-viewport';

/** 列表行上的一个操作；当前状态不适用或没有权限的不要传进来。 */
export interface RowAction {
  /** 行内唯一；写进按钮与菜单项的 `data-row-action`。 */
  id: string;
  label: string;
  /** 图标名，由使用方 `provideIcons`。 */
  icon: string;
  run: () => void;
  /** 停用、删除、重置凭据等：排在最后，菜单里放分隔线之后。 */
  destructive?: boolean;
  /** 不平铺，只进「…」菜单：各行操作数不同、又要让平铺的按钮上下对齐时用。 */
  menuOnly?: boolean;
  disabled?: boolean;
  /** 暂时做不了的原因；有值即置灰并写明。 */
  disabledReason?: string | null;
  /** 正在执行：显示转圈并禁用。 */
  busy?: boolean;
}

/** 桌面端最多平铺的按钮数，含「…」；与列定义的 `slots` 上限一致。 */
const MAX_FLAT = 3;

/**
 * 表格行的操作：不超过三项全部平铺，更多时平铺前两项、其余收进「…」，`sm` 以下全部收进「…」
 * （规则见 `docs/standards/frontend-lists.md` §2）。菜单只渲染没有平铺的项，键盘焦点不会落到隐藏的副本上。
 *
 * 置灰的原因：平铺时是外层的提示并写进按钮名称，菜单里写在该项下方；同一原因涉及多项时只在菜单开头写一次。
 *
 * ```html
 * <app-row-actions [name]="row.original.name" [actions]="rowActions(row.original, t)" />
 * ```
 */
@Component({
  selector: 'app-row-actions',
  // prettier-ignore
  imports: [
    HlmButton,
    HlmSpinner,
    NgIcon,
    ...HlmDropdownMenuImports,
    ...HlmTooltipImports,
    //#if (IncludeLocalization)
    TranslocoDirective,
    //#endif
  ],
  providers: [provideIcons({ lucideEllipsis })],
  templateUrl: './row-actions.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'flex items-center justify-end gap-0.5' },
})
export class RowActions {
  private static sequence = 0;
  private readonly reasonPrefix = `row-action-reason-${++RowActions.sequence}`;

  readonly actions = input.required<readonly RowAction[]>();
  /** 行的名称，并进每个按钮的可访问名称。 */
  readonly name = input.required<string>();
  /** 这一行为什么少了某些操作、该去哪里做；写在菜单末尾。 */
  readonly note = input<string | null>(null);

  private readonly smViewport = smViewportSignal();
  //#if (!IncludeLocalization)
  protected readonly t = englishText(ENGLISH);
  //#endif

  private readonly ordered = computed(() => [
    ...this.actions().filter((action) => !action.destructive),
    ...this.actions().filter((action) => action.destructive),
  ]);
  protected readonly flat = computed(() => {
    if (!this.smViewport()) return [];
    const ordered = this.ordered();
    const candidates = ordered.filter((action) => !action.menuOnly);
    return ordered.length > MAX_FLAT || candidates.length < ordered.length
      ? candidates.slice(0, MAX_FLAT - 1)
      : ordered;
  });
  protected readonly menu = computed(() => {
    const flat = this.flat();
    return this.ordered().filter((action) => !flat.includes(action));
  });
  /** 菜单里有操作在执行：点选后菜单已收起，进度显示在「…」上。 */
  protected readonly menuBusy = computed(() => this.menu().some((action) => action.busy));
  /** 分隔线画在它上方；菜单里没有普通操作时不画。 */
  protected readonly firstDestructive = computed(() => {
    const index = this.menu().findIndex((action) => action.destructive);
    return index > 0 ? this.menu()[index].id : null;
  });
  /** 菜单里不止一项因它置灰的原因。 */
  protected readonly sharedReasons = computed(() => {
    const reasons = this.menu().flatMap((action) => action.disabledReason || []);
    return [...new Set(reasons.filter((reason, index) => reasons.indexOf(reason) !== index))];
  });

  protected blocked(action: RowAction): boolean {
    return !!(action.disabled || action.disabledReason || action.busy);
  }

  /** 该菜单项的原因说明元素：共用的指向菜单开头那句，否则指向自己下方那句。 */
  protected reasonId(action: RowAction): string | null {
    if (!action.disabledReason) return null;
    const shared = this.sharedReasons().indexOf(action.disabledReason);
    return `${this.reasonPrefix}-${shared < 0 ? action.id : shared}`;
  }

  protected sharedReasonId(index: number): string {
    return `${this.reasonPrefix}-${index}`;
  }
}
//#if (!IncludeLocalization)

/** 不含本地化时的界面文案，与 `en.json` 同步。 */
const ENGLISH: Record<string, string> = {
  'common.actions': 'Actions',
};
//#endif
