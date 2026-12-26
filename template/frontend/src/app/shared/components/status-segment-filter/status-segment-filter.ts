import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
//#if (IncludeLocalization)
import { TranslocoDirective } from '@jsverse/transloco';
//#endif
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideChevronDown } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmToggleGroupImports } from '@spartan-ng/helm/toggle-group';

import { OverflowFit } from '../../directives/overflow-fit';
//#if (!IncludeLocalization)
import { englishText } from '../../utils/english-text';
//#endif

export interface StatusSegment {
  value: string;
  label: string;
}

/** 列表的主状态分段：首项「全部」，放不下的从后往前收进「更多」，选中的一段始终露出。 */
@Component({
  selector: 'app-status-segment-filter',
  imports: [
    NgTemplateOutlet,
    //#if (IncludeLocalization)
    TranslocoDirective,
    //#endif
    NgIcon,
    HlmButton,
    ...HlmDropdownMenuImports,
    ...HlmToggleGroupImports,
    OverflowFit,
  ],
  providers: [provideIcons({ lucideChevronDown })],
  templateUrl: './status-segment-filter.html',
  host: { class: 'block min-w-0 max-w-full max-sm:w-full' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StatusSegmentFilter {
  readonly label = input.required<string>();
  readonly options = input.required<readonly StatusSegment[]>();
  /** 选中的状态，「全部」为 null。 */
  readonly value = input<string | null>(null);
  readonly valueChange = output<string | null>();

  //#if (!IncludeLocalization)
  protected readonly t = englishText({ 'common.all': 'All', 'common.more': 'More' });
  //#endif
  protected readonly segments = computed<readonly StatusSegment[]>(() => [
    { value: 'all', label: '' },
    ...this.options(),
  ]);
  protected readonly selected = computed(() =>
    this.segments().findIndex((segment) => segment.value === (this.value() ?? 'all')),
  );

  protected hiddenSegments(fit: OverflowFit): StatusSegment[] {
    return this.segments().filter((_, index) => !fit.isVisible(index));
  }

  protected select(value: unknown): void {
    if (typeof value === 'string') this.valueChange.emit(value === 'all' ? null : value);
  }
}
